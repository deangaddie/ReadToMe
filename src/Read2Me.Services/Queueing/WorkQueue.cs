using System.Threading.Channels;
using Read2Me.Core.Models;
using Read2Me.Services.History;

namespace Read2Me.Services.Queueing
{
    /// <summary>One queued item's identity: its project and the id of the paragraph or item it works on.</summary>
    public readonly record struct WorkItemKey(ProjectFolderId Folder, Guid Id);

    /// <summary>
    /// A <see cref="WorkQueue{TItem}"/> payload. It names its own key and carries its own
    /// <see cref="AttemptState"/>, so the queue can deduplicate, gate and re-queue it without an adapter.
    /// </summary>
    public interface IQueuedWork<TSelf> where TSelf : IQueuedWork<TSelf>
    {
        WorkItemKey Key { get; }

        AttemptState Attempts { get; }

        /// <summary>The same payload with <paramref name="attempts"/> in place of its own.</summary>
        TSelf WithAttempts(AttemptState attempts);

        /// <summary>
        /// Whether this payload, enqueued while <paramref name="queued"/> still has the same key in
        /// the queue, takes its place. By default the one already there stays.
        /// </summary>
        bool Supersedes(TSelf queued) => false;
    }

    /// <summary>The marker a settled-but-not-completed item keeps: <b>Queue outcome</b> (CONTEXT: queueing).</summary>
    public enum QueueOutcomeKind { Failed, Unfinished }

    /// <summary>
    /// A <b>Queue outcome</b>: why an item the queue settled is not simply done. A completed item has none.
    /// </summary>
    public sealed record QueueOutcome(QueueOutcomeKind Kind, string? Reason);

    /// <summary>How a Work queue names its busy work to the Project activity gate: "Audio: 3 items left".</summary>
    public sealed record WorkQueueBusy(BusySourceKind Kind, string Label, string Noun);

    /// <summary>A Work queue's counts and timings, which each queue maps to its own wire snapshot.</summary>
    public readonly record struct WorkQueueCounts(
        int Queued,
        int Processing,
        double AverageSeconds,
        double EstimatedSecondsRemaining,
        int Completed,
        double CurrentItemElapsedSeconds);

    /// <summary>
    /// A <b>Work queue</b> (CONTEXT: queueing) — what the Character Queue and the Audio Queue each hold
    /// and plug into. It owns the channel and the state, the start through the Project activity gate,
    /// the item cancellation token, the one <see cref="Apply"/> that runs every <see cref="Disposition"/>,
    /// Cancel all, and the busy answer. The queue that holds it adds only what is its own: the work
    /// (its processor), and what it remembers about a completed item (<c>onComplete</c>).
    /// <para>
    /// The worker holds a <b>Worker turn</b> (CONTEXT: queueing) for the work it has taken, from
    /// <see cref="BeginTurn"/> until that work has let go of its project. The turn's projects stay
    /// busy until it ends, even after Cancel all. A turn Cancel all cut loose no longer changes the
    /// queue: its <see cref="MarkProcessing"/>, <see cref="Defer"/> and <see cref="Apply"/> are ignored.
    /// </para>
    /// <para>
    /// An item enqueued over one it <see cref="IQueuedWork{TSelf}.Supersedes"/> takes its place, even
    /// when the worker has already taken that one: from then on the queue ignores the old item, and
    /// the worker asks <see cref="IsSuperseded"/> before it spends work on it.
    /// </para>
    /// </summary>
    public sealed class WorkQueue<TItem> : IQueueSource<TItem>, IBusySource where TItem : IQueuedWork<TItem>
    {
        // Guards the generation, the turn, and every state change a cut-loose turn must not make.
        private readonly object _lock = new();
        private long _generation;
        private WorkerTurn? _turn;
        private Channel<TItem> _channel = NewChannel();
        private CancellationTokenSource _itemCts = new();
        private readonly QueueStateStore<WorkItemKey, QueueOutcome> _store = new();
        // The payload behind each key the store tracks.
        private readonly Dictionary<WorkItemKey, TItem> _items = [];
        private readonly ProjectActivity _activity;
        private readonly WorkQueueBusy _busy;
        private readonly Action<WorkItemKey>? _onComplete;
        private readonly Action? _onCancel;

        /// <param name="onComplete">
        /// Runs inside the <see cref="Disposition.Complete"/> arm, before <see cref="Changed"/>, so an
        /// item cannot complete without it. Runs under the queue's lock, so it must be quick and never
        /// call the Project activity gate.
        /// </param>
        /// <param name="onCancel">
        /// Runs inside <see cref="CancelAll"/>, after the state is cleared and before <see cref="Changed"/>;
        /// under the queue's lock, as <paramref name="onComplete"/> does.
        /// </param>
        public WorkQueue(ProjectActivity activity, WorkQueueBusy busy, Action<WorkItemKey>? onComplete = null, Action? onCancel = null)
        {
            _activity = activity;
            _busy = busy;
            _onComplete = onComplete;
            _onCancel = onCancel;
            activity.Register(this);
        }

        public event Action? Changed;

        /// <summary>
        /// Raised by <see cref="CancelAll"/> before it clears anything, so a listener can tell a
        /// cancelled folder from one that drained — the <see cref="Changed"/> that follows looks the same.
        /// </summary>
        public event Action? Cancelling;

        public ChannelReader<TItem> Reader => _channel.Reader;

        /// <summary>Cancelled by <see cref="CancelAll"/>, so the item in flight stops with the queue.</summary>
        public CancellationToken ItemCancellationToken => _itemCts.Token;

        /// <summary>
        /// Queues the items, or refuses them all — queuing and announcing nothing — when the gate
        /// refuses a start for any of their projects. An item already queued or processing is not
        /// queued twice, unless the new one supersedes it. Null means queued. The queuing is the gate's
        /// start, so a Restore either sees the items as busy or is seen by the enqueue.
        /// </summary>
        /// <param name="onQueued">
        /// Called for each item that really was queued, so not for one already there. Runs under the
        /// queue's lock, so it must only note the item.
        /// </param>
        public ActivityRefusal? Enqueue(IEnumerable<TItem> items, Action<TItem>? onQueued = null)
        {
            var list = items.ToList();
            // Gate lock, then this queue's: the lock order ProjectActivity's lock rules allow.
            var refusal = _activity.TryStart(list.Select(i => i.Key.Folder), () =>
            {
                lock (_lock)
                {
                    foreach (var item in list)
                    {
                        if (!_store.TryMarkQueued(item.Key))
                        {
                            if (!item.Supersedes(_items[item.Key])) continue;
                            _store.ReturnToQueued(item.Key);
                        }
                        _items[item.Key] = item;
                        _channel.Writer.TryWrite(item);
                        onQueued?.Invoke(item);
                    }
                }
            });
            if (refusal is null)
                Changed?.Invoke();
            return refusal;
        }

        /// <summary>
        /// The worker's <b>Worker turn</b> for <paramref name="item"/>, just taken off the channel. Its
        /// project stays busy until the turn is disposed, which the worker does once the item's work
        /// has let go of the project (after its DI scope). Disposing it raises <see cref="Changed"/>.
        /// Null when <see cref="CancelAll"/> cleared the item between its read and its turn, or
        /// another item superseded it: the worker drops it unworked. Only the channel's single reader may call it, and one turn at a time.
        /// </summary>
        public IDisposable? BeginTurn(TItem item)
        {
            lock (_lock)
            {
                if (!Holds(item)) return null;
                return _turn = new WorkerTurn(this, item.Key.Folder, _generation);
            }
        }

        /// <summary>The item has gone in flight. An item <see cref="CancelAll"/> cleared stays cancelled.</summary>
        public void MarkProcessing(TItem item)
        {
            lock (_lock)
            {
                if (TurnCutLoose() || Superseded(item)) return;
                _store.MarkProcessing(item.Key);
            }
            Changed?.Invoke();
        }

        /// <summary>
        /// Returns an in-flight item to Queued <i>without</i> putting it back on the channel: its
        /// processor still holds it and will run it again itself. Spends no retry budget. An item
        /// <see cref="CancelAll"/> cleared stays cancelled.
        /// </summary>
        public void Defer(TItem item)
        {
            lock (_lock)
            {
                if (TurnCutLoose() || Superseded(item)) return;
                _store.ReturnToQueued(item.Key);
            }
            Changed?.Invoke();
        }

        /// <summary>
        /// Returns <paramref name="first"/> plus every remaining queued item, drained from the head of
        /// the queue in the order it was enqueued, without those superseded since. Marks, settles and requeues nothing; the Worker
        /// turn now holds every drained item's project. Only the channel's single reader (the queue
        /// worker) may call it.
        /// </summary>
        public IReadOnlyList<TItem> DrainAll(TItem first)
        {
            var all = new List<TItem> { first };
            while (_channel.Reader.TryRead(out var item))
                all.Add(item);
            lock (_lock)
            {
                _turn?.Folders.UnionWith(all.Select(i => i.Key.Folder));
                // A superseded item's delayed retry can also land beside a later enqueue of its key.
                return [.. all.Where(Holds).DistinctBy(i => i.Key)];
            }
        }

        /// <summary>
        /// Runs the transition the decision produced. Total: every <see cref="Disposition"/> member
        /// executes and no arm throws. It performs no work — that stays with the processor.
        /// <para>
        /// Each retry arm bumps exactly the counter its own <see cref="QueueDisposition.Decide"/> arm
        /// reads: <see cref="Disposition.RetryOnce"/> spends the once-only <see cref="AttemptState.Retries"/>
        /// budget a watchdog recovery is allowed, and <see cref="Disposition.RetryAfter"/> spends an
        /// <see cref="AttemptState.Busies"/> so the next backoff grows without touching the once-only
        /// budget. An item <see cref="CancelAll"/> cleared while in flight stays cancelled: no retry arm
        /// returns it to Queued or puts it back on the channel. A Worker turn Cancel all cut loose
        /// applies nothing at all, so it cannot settle an item queued again since.
        /// </para>
        /// </summary>
        public void Apply(TItem item, Disposition disposition)
        {
            lock (_lock)
            {
                if (TurnCutLoose() || Superseded(item)) return;
                RunDisposition(item, disposition);
                if (_store.StatusOf(item.Key) is null) _items.Remove(item.Key);
            }
            Changed?.Invoke();
        }

        private void RunDisposition(TItem item, Disposition disposition)
        {
            var key = item.Key;
            switch (disposition)
            {
                case Disposition.Complete complete:
                    _store.Settle(key, elapsedSeconds: complete.Elapsed);
                    _onComplete?.Invoke(key);
                    break;

                case Disposition.Unfinished unfinished:
                    _store.Settle(key, new QueueOutcome(QueueOutcomeKind.Unfinished, unfinished.Reason), unfinished.Elapsed);
                    break;

                case Disposition.Failed failed:
                    _store.Abandon(key, new QueueOutcome(QueueOutcomeKind.Failed, failed.Reason));
                    break;

                // Back on the channel now, where it waits on the Processing gate recovery closed.
                case Disposition.RetryOnce:
                    if (_store.ReturnToQueued(key))
                        _channel.Writer.TryWrite(item.WithAttempts(item.Attempts.WithRetry()));
                    break;

                // Queued now; the write waits out the delay against the writer captured now, so a
                // CancelAll during the backoff drops the item instead of resurrecting it on the
                // replacement channel.
                case Disposition.RetryAfter retryAfter:
                    if (!_store.ReturnToQueued(key)) break;
                    _ = DelayedWrite.Schedule(
                        _channel.Writer, item.WithAttempts(item.Attempts.WithBusy()), retryAfter.Delay, _itemCts.Token);
                    break;

                // As RetryAfter, but the wait is the project's Restore, and no budget is spent.
                case Disposition.RetryAfterRestore:
                    if (!_store.ReturnToQueued(key)) break;
                    _ = DelayedWrite.ScheduleWhen(
                        _channel.Writer, item, _activity.WhenRestoreEnded(key.Folder), _itemCts.Token);
                    break;

                // As RetryOnce, but with its attempts as they were: no budget is spent.
                case Disposition.Regenerate:
                    if (_store.ReturnToQueued(key))
                        _channel.Writer.TryWrite(item);
                    break;
            }
        }

        /// <summary>
        /// <b>Cancel all</b>: stops the item in flight (its token), drops every waiting item and every
        /// pending retry (the channel they would write to is completed), and clears queued/processing
        /// state. Queue outcomes survive. The current Worker turn is cut loose: it keeps its projects
        /// busy until it ends, but changes nothing in the queue from here on.
        /// </summary>
        public void CancelAll()
        {
            Cancelling?.Invoke();

            CancellationTokenSource oldCts;
            Channel<TItem> oldChannel;
            lock (_lock)
            {
                _generation++;
                oldCts = _itemCts;
                _itemCts = new CancellationTokenSource();
                oldChannel = _channel;
                _channel = NewChannel();
                _store.ClearAll();
                _items.Clear();
                _onCancel?.Invoke();
            }

            // Outside the lock: cancelling runs the in-flight work's callbacks.
            oldCts.Cancel();
            oldCts.Dispose();
            oldChannel.Writer.TryComplete();

            Changed?.Invoke();
        }

        public QueueItemStatus? StatusOf(WorkItemKey key) => _store.StatusOf(key);

        public QueueOutcome? OutcomeOf(WorkItemKey key) => _store.OutcomeOf(key);

        /// <summary>Clears the item's Queue outcome; raises <see cref="Changed"/> only when there was one.</summary>
        public void ClearOutcome(WorkItemKey key)
        {
            if (_store.ClearOutcome(key))
                Changed?.Invoke();
        }

        /// <summary>Every item queued or processing (a moment-in-time copy).</summary>
        public IReadOnlyCollection<WorkItemKey> TrackedKeys() => _store.TrackedKeys();

        /// <summary>The payload behind each of <see cref="TrackedKeys"/> (a moment-in-time copy).</summary>
        public IReadOnlyCollection<TItem> TrackedItems()
        {
            lock (_lock)
                return [.. _items.Values];
        }

        /// <summary>Whether another item has taken this one's place since it was enqueued.</summary>
        public bool IsSuperseded(TItem item)
        {
            lock (_lock)
                return Superseded(item);
        }

        /// <summary>Whether an enqueue of the item now would queue it: its key is free, or it supersedes what is there.</summary>
        public bool WouldQueue(TItem item)
        {
            lock (_lock)
                return !_items.TryGetValue(item.Key, out var queued) || item.Supersedes(queued);
        }

        /// <summary>Every item queued, processing, or carrying a Queue outcome (a moment-in-time copy).</summary>
        public IEnumerable<WorkItemKey> KnownKeys() => _store.TrackedKeys().Concat(_store.OutcomeKeys());

        /// <summary>
        /// The folder's items still queued or processing; with none, "stopping" while the Worker turn
        /// still holds work for it; otherwise null. An item stays tracked from enqueue until its
        /// disposition, so the one in flight always counts; settled items are finished work and do
        /// not. The turn counts until its work has let go of the project, so a cancelled item still
        /// unwinding keeps it busy.
        /// </summary>
        public BusySource? BusyFor(ProjectFolderId folder)
        {
            var left = _store.TrackedKeys().Count(k => k.Folder == folder);
            if (left > 0)
                return new BusySource(_busy.Kind, $"{_busy.Label}: {BusySource.Plural(left, _busy.Noun)} left");
            lock (_lock)
                return _turn is { } turn && turn.Folders.Contains(folder)
                    ? new BusySource(_busy.Kind, $"{_busy.Label}: stopping")
                    : null;
        }

        public WorkQueueCounts Counts()
        {
            var (queued, processing) = _store.CountStatuses();
            var (completed, avg) = _store.Metrics();
            return new WorkQueueCounts(
                queued, processing, avg, avg > 0 ? queued * avg : 0, completed, _store.CurrentElapsedSeconds());
        }

        private static Channel<TItem> NewChannel() =>
            Channel.CreateUnbounded<TItem>(new UnboundedChannelOptions { SingleReader = true });

        /// <summary>Under the lock: the worker's current turn began before the last Cancel all.</summary>
        private bool TurnCutLoose() => _turn is { } turn && turn.Generation != _generation;

        /// <summary>Under the lock: the queue still tracks this item itself, not a cleared or superseded one.</summary>
        private bool Holds(TItem item) => _items.ContainsKey(item.Key) && !Superseded(item);

        /// <summary>Under the lock.</summary>
        private bool Superseded(TItem item) => _items.TryGetValue(item.Key, out var queued) && queued.Supersedes(item);

        private void EndTurn(WorkerTurn turn)
        {
            lock (_lock)
            {
                if (!ReferenceEquals(_turn, turn)) return;
                _turn = null;
            }
            Changed?.Invoke();
        }

        /// <summary>
        /// A <b>Worker turn</b>: the projects it holds work for, and the Cancel all generation it began
        /// in. Its folders change only under the queue's lock.
        /// </summary>
        private sealed class WorkerTurn(WorkQueue<TItem> queue, ProjectFolderId folder, long generation) : IDisposable
        {
            public HashSet<ProjectFolderId> Folders { get; } = [folder];

            public long Generation { get; } = generation;

            public void Dispose() => queue.EndTurn(this);
        }
    }
}
