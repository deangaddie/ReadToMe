using Read2Me.Core.Models;
using Read2Me.Services.History;
using Read2Me.Services.Queueing;
using Xunit;

namespace Read2Me.Tests.Services.Queueing
{
    /// <summary>
    /// The Work queue both queues are built on, tested once: one entry per item, the start through the
    /// Project activity gate, the executor every <see cref="Disposition"/> runs through, and Cancel all.
    /// Which Disposition an outcome earns is policy, tabled in <c>QueueDispositionTests</c> and each
    /// queue's <c>…DispositionTests</c>; what each queue adds is in its own service tests.
    /// </summary>
    public class WorkQueueTests
    {
        private static readonly ProjectFolderId Folder = new("test-book");

        private readonly record struct Work(WorkItemKey Key, AttemptState Attempts = default, int Rank = 0) : IQueuedWork<Work>
        {
            public Work WithAttempts(AttemptState attempts) => this with { Attempts = attempts };

            public bool Supersedes(Work queued) => Rank > queued.Rank;
        }

        private static Work MakeItem(Guid? id = null, ProjectFolderId? folder = null) =>
            new(new WorkItemKey(folder ?? Folder, id ?? Guid.NewGuid()));

        private static WorkQueue<Work> Sut(
            ProjectActivity? activity = null, Action<WorkItemKey>? onComplete = null, Action? onCancel = null) =>
            new(activity ?? new ProjectActivity(), new WorkQueueBusy(BusySourceKind.AudioQueue, "Audio", "item"), onComplete, onCancel);

        /// <summary>Puts the item through the queue as the worker does, taking it off the channel, so a retry's write is the only thing left to read.</summary>
        private static void EnqueueAndProcess(WorkQueue<Work> sut, Work item)
        {
            sut.Enqueue([item]);
            Assert.True(sut.Reader.TryRead(out _));
            sut.MarkProcessing(item);
        }

        // ── Apply is total ────────────────────────────────────────────────────

        public static TheoryData<Disposition> EveryDisposition() =>
        [
            new Disposition.Complete(1.0),
            new Disposition.Unfinished("left", 1.0),
            new Disposition.Failed("broke"),
            new Disposition.RetryOnce(),
            new Disposition.RetryAfter(TimeSpan.Zero),
            new Disposition.RetryAfterRestore(),
            new Disposition.Regenerate(),
        ];

        [Fact]
        public void EveryDisposition_NamesEveryMember()
        {
            var members = typeof(Disposition).GetNestedTypes().Where(t => t.IsSubclassOf(typeof(Disposition)));
            var tabled = EveryDisposition().Select(row => row.Data.GetType());

            Assert.Equal(members.OrderBy(t => t.Name), tabled.OrderBy(t => t.Name));
        }

        [Theory]
        [MemberData(nameof(EveryDisposition))]
        public void Apply_EveryDisposition_Executes_AndAnnouncesOnce(Disposition disposition)
        {
            var sut = Sut();
            var item = MakeItem();
            EnqueueAndProcess(sut, item);
            var changed = 0;
            sut.Changed += () => changed++;

            sut.Apply(item, disposition);

            Assert.Equal(1, changed);
            Assert.NotEqual(QueueItemStatus.Processing, sut.StatusOf(item.Key));
        }

        // ── Apply's arms ──────────────────────────────────────────────────────

        [Fact]
        public void Apply_Complete_Settles_ClearsAPriorOutcome_AndRunsTheCompletionHook()
        {
            var completed = new List<WorkItemKey>();
            var sut = Sut(onComplete: completed.Add);
            var item = MakeItem();
            EnqueueAndProcess(sut, item);
            sut.Apply(item, new Disposition.Failed("first try"));
            EnqueueAndProcess(sut, item);

            sut.Apply(item, new Disposition.Complete(2.0));

            Assert.Null(sut.StatusOf(item.Key));
            Assert.Null(sut.OutcomeOf(item.Key));
            Assert.Equal([item.Key], completed);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Apply_SettlingWithoutCompleting_RecordsItsQueueOutcome_AndNoCompletion(bool unfinished)
        {
            var completed = new List<WorkItemKey>();
            var sut = Sut(onComplete: completed.Add);
            var item = MakeItem();
            EnqueueAndProcess(sut, item);

            sut.Apply(item, unfinished ? new Disposition.Unfinished("still unknown", 3.0) : new Disposition.Failed("some error"));

            var expected = unfinished
                ? new QueueOutcome(QueueOutcomeKind.Unfinished, "still unknown")
                : new QueueOutcome(QueueOutcomeKind.Failed, "some error");
            Assert.Equal(expected, sut.OutcomeOf(item.Key));
            Assert.Null(sut.StatusOf(item.Key));
            Assert.Empty(completed);
        }

        [Fact]
        public void Apply_Failed_DoesNotChangeTheAverage()
        {
            var sut = Sut();
            var done = MakeItem();
            EnqueueAndProcess(sut, done);
            sut.Apply(done, new Disposition.Complete(10.0));

            var failed = MakeItem();
            EnqueueAndProcess(sut, failed);
            sut.Apply(failed, new Disposition.Failed("error"));

            Assert.Equal(10.0, sut.Counts().AverageSeconds);
            Assert.Equal(1, sut.Counts().Completed);
        }

        [Fact]
        public void Apply_RetryOnce_ReturnsToQueue_SpendingARetry()
        {
            var sut = Sut();
            var item = MakeItem();
            EnqueueAndProcess(sut, item);

            sut.Apply(item, new Disposition.RetryOnce());

            Assert.Equal(QueueItemStatus.Queued, sut.StatusOf(item.Key));
            Assert.True(sut.Reader.TryRead(out var requeued));
            // The once-only watchdog budget its own Decide arm reads — the model-load budget untouched.
            Assert.Equal(new AttemptState(Retries: 1, Busies: 0), requeued.Attempts);
        }

        [Fact]
        public async Task Apply_RetryAfter_ReturnsToQueueAfterTheDelay_SpendingABusy()
        {
            var sut = Sut();
            var item = MakeItem();
            EnqueueAndProcess(sut, item);

            sut.Apply(item, new Disposition.RetryAfter(TimeSpan.FromMilliseconds(50)));

            // Queued immediately; the channel write is what waits.
            Assert.Equal(QueueItemStatus.Queued, sut.StatusOf(item.Key));
            Assert.False(sut.Reader.TryPeek(out _));
            var requeued = await sut.Reader.ReadAsync(TestContext.Current.CancellationToken);
            Assert.Equal(new AttemptState(Retries: 0, Busies: 1), requeued.Attempts);
        }

        /// <summary>
        /// The gate never lets a Restore begin while the item is tracked, so by the time the arm runs
        /// the Restore has ended and the item goes straight back. The wait itself, for a Restore still
        /// running, is <c>DelayedWriteTests</c>'.
        /// </summary>
        [Fact]
        public void Apply_RetryAfterRestore_ReturnsToQueue_SpendingNoBudget()
        {
            var sut = Sut();
            var item = MakeItem();
            EnqueueAndProcess(sut, item);

            sut.Apply(item, new Disposition.RetryAfterRestore());

            Assert.Equal(QueueItemStatus.Queued, sut.StatusOf(item.Key));
            Assert.True(sut.Reader.TryRead(out var requeued));
            Assert.Equal(item.Key, requeued.Key);
            // Waiting out a Restore spends neither budget.
            Assert.Equal(default, requeued.Attempts);
        }

        /// <summary>
        /// A Stale take goes straight back, its attempts as they were: the item changed under it, and
        /// that is no fault of the provider's, so neither budget is spent.
        /// </summary>
        [Fact]
        public void Apply_Regenerate_ReturnsToQueueAtOnce_SpendingNoBudget()
        {
            var sut = Sut();
            var item = MakeItem().WithAttempts(new AttemptState(Retries: 1, Busies: 2));
            EnqueueAndProcess(sut, item);

            sut.Apply(item, new Disposition.Regenerate());

            Assert.Equal(QueueItemStatus.Queued, sut.StatusOf(item.Key));
            Assert.True(sut.Reader.TryRead(out var requeued));
            Assert.Equal(item.Key, requeued.Key);
            Assert.Equal(new AttemptState(Retries: 1, Busies: 2), requeued.Attempts);
        }

        // ── Enqueue ───────────────────────────────────────────────────────────

        [Fact]
        public void Enqueue_SameItemTwice_QueuesItOnce()
        {
            var sut = Sut();
            var item = MakeItem();

            sut.Enqueue([item]);
            sut.Enqueue([item]);

            Assert.True(sut.Reader.TryRead(out _));
            Assert.False(sut.Reader.TryRead(out _));
            Assert.Equal(1, sut.Counts().Queued);
        }

        [Fact]
        public void Enqueue_ClearsAPriorQueueOutcome()
        {
            var sut = Sut();
            var item = MakeItem();
            EnqueueAndProcess(sut, item);
            sut.Apply(item, new Disposition.Failed("error"));

            sut.Enqueue([item]);

            Assert.Null(sut.OutcomeOf(item.Key));
            Assert.Equal(QueueItemStatus.Queued, sut.StatusOf(item.Key));
        }

        [Fact]
        public void Enqueue_WhileTheProjectIsRestoring_IsRefused_AndQueuesAndAnnouncesNothing()
        {
            var activity = new ProjectActivity();
            var sut = Sut(activity);
            var changed = 0;
            sut.Changed += () => changed++;
            Assert.Null(activity.TryBeginRestore(Folder));

            var item = MakeItem();
            // One refused project refuses the whole enqueue.
            Assert.Equal(ActivityRefusalKind.Restoring, sut.Enqueue([MakeItem(folder: new("another-book")), item])?.Kind);

            Assert.Empty(sut.TrackedKeys());
            Assert.Null(sut.BusyFor(Folder));
            Assert.False(sut.Reader.TryPeek(out _));
            Assert.Equal(0, changed);
        }

        [Fact]
        public void Enqueue_AnotherProjectRestoring_IsAccepted()
        {
            var activity = new ProjectActivity();
            var sut = Sut(activity);
            Assert.Null(activity.TryBeginRestore(new ProjectFolderId("another-book")));

            Assert.Null(sut.Enqueue([MakeItem()]));
        }

        // ── Drain and defer ───────────────────────────────────────────────────

        [Fact]
        public async Task DrainAll_ReturnsTheFirstPlusEveryRemainingItem_InOrder_AndMarksNothing()
        {
            var sut = Sut();
            Work[] items = [MakeItem(), MakeItem(folder: new("book-b")), MakeItem()];
            sut.Enqueue(items);

            var first = await sut.Reader.ReadAsync(TestContext.Current.CancellationToken);
            var all = sut.DrainAll(first);

            Assert.Equal(items, all);
            Assert.False(sut.Reader.TryPeek(out _));
            Assert.All(items, i => Assert.Equal(QueueItemStatus.Queued, sut.StatusOf(i.Key)));
        }

        [Fact]
        public void Defer_ReturnsToQueued_WithoutGoingBackOnTheChannel()
        {
            var sut = Sut();
            var item = MakeItem();
            EnqueueAndProcess(sut, item);

            sut.Defer(item);

            Assert.Equal(QueueItemStatus.Queued, sut.StatusOf(item.Key));
            Assert.False(sut.Reader.TryPeek(out _));
        }

        // ── Cancel all ────────────────────────────────────────────────────────

        [Fact]
        public void CancelAll_CancelsTheItemInFlight_AndRaisesCancellingBeforeAnythingClears()
        {
            var sut = Sut();
            var item = MakeItem();
            EnqueueAndProcess(sut, item);
            var token = sut.ItemCancellationToken;
            var events = new List<string>();
            sut.Cancelling += () => events.Add($"cancelling, tracked {sut.TrackedKeys().Count}");
            sut.Changed += () => events.Add($"changed, tracked {sut.TrackedKeys().Count}");

            sut.CancelAll();

            Assert.True(token.IsCancellationRequested);
            Assert.False(sut.ItemCancellationToken.IsCancellationRequested);
            Assert.Equal(["cancelling, tracked 1", "changed, tracked 0"], events);
        }

        [Fact]
        public void CancelAll_DropsWaitingItems_KeepsQueueOutcomes_AndRunsTheCancelHook()
        {
            var cancelled = 0;
            var sut = Sut(onCancel: () => cancelled++);
            var failed = MakeItem();
            EnqueueAndProcess(sut, failed);
            sut.Apply(failed, new Disposition.Failed("error"));
            var waiting = MakeItem();
            sut.Enqueue([waiting]);

            sut.CancelAll();

            Assert.Null(sut.StatusOf(waiting.Key));
            Assert.False(sut.Reader.TryPeek(out _));
            Assert.Equal(new QueueOutcome(QueueOutcomeKind.Failed, "error"), sut.OutcomeOf(failed.Key));
            Assert.Equal(1, cancelled);
        }

        /// <summary>
        /// The worker can still hold an item when the queue is cleared; its later retry or deferral
        /// must not bring it back as Queued, or the project reads busy with nothing left to drain it.
        /// </summary>
        [Theory]
        [InlineData("RetryOnce")]
        [InlineData("RetryAfter")]
        [InlineData("RetryAfterRestore")]
        [InlineData("Regenerate")]
        [InlineData("Defer")]
        public async Task AfterCancelAll_TheItemInFlightStaysCancelled(string then)
        {
            var sut = Sut();
            var item = MakeItem();
            EnqueueAndProcess(sut, item);

            sut.CancelAll();
            switch (then)
            {
                case "RetryOnce": sut.Apply(item, new Disposition.RetryOnce()); break;
                case "RetryAfter": sut.Apply(item, new Disposition.RetryAfter(TimeSpan.FromMilliseconds(10))); break;
                case "RetryAfterRestore": sut.Apply(item, new Disposition.RetryAfterRestore()); break;
                case "Regenerate": sut.Apply(item, new Disposition.Regenerate()); break;
                default: sut.Defer(item); break;
            }

            Assert.Null(sut.StatusOf(item.Key));
            Assert.Null(sut.BusyFor(Folder));
            await Task.Delay(100, TestContext.Current.CancellationToken);
            Assert.False(sut.Reader.TryRead(out _));
        }

        /// <summary>
        /// The reason a delayed write captures its writer: a Cancel all while it waits drops the item
        /// rather than resurrecting it on the replacement channel.
        /// </summary>
        [Fact]
        public async Task CancelAll_DuringABackoff_DoesNotResurrectTheItemOnTheNewChannel()
        {
            var sut = Sut();
            var stale = MakeItem();
            EnqueueAndProcess(sut, stale);
            sut.Apply(stale, new Disposition.RetryAfter(TimeSpan.FromMilliseconds(50)));

            sut.CancelAll();
            // A fresh item on the new channel, so "nothing arrived" differs from "nothing to read yet".
            var fresh = MakeItem();
            sut.Enqueue([fresh]);
            await Task.Delay(300, TestContext.Current.CancellationToken);

            Assert.True(sut.Reader.TryRead(out var read));
            Assert.Equal(fresh.Key, read.Key);
            Assert.False(sut.Reader.TryPeek(out _));
            Assert.Null(sut.StatusOf(stale.Key));
        }

        [Fact]
        public void CancelAll_ThenMarkProcessing_LeavesTheItemUntracked()
        {
            var sut = Sut();
            var item = MakeItem();
            sut.Enqueue([item]);
            Assert.True(sut.Reader.TryRead(out _));

            sut.CancelAll();
            sut.MarkProcessing(item);

            Assert.Null(sut.StatusOf(item.Key));
            Assert.Null(sut.BusyFor(Folder));
        }

        // ── Superseding ───────────────────────────────────────────────────────

        [Fact]
        public void AnItemThatSupersedesTheOneWaiting_TakesItsPlace()
        {
            var sut = Sut();
            var item = MakeItem();
            var better = item with { Rank = 1 };
            sut.Enqueue([item]);

            var queued = new List<Work>();
            sut.Enqueue([better], queued.Add);

            Assert.Equal([better], queued);
            Assert.Equal([better], sut.TrackedItems());
            Assert.True(sut.IsSuperseded(item));
            Assert.False(sut.IsSuperseded(better));
            // The one it replaced gets no turn, and is not drained with others either.
            Assert.True(sut.Reader.TryRead(out var stale));
            Assert.Null(sut.BeginTurn(stale));
            Assert.Equal([better], sut.DrainAll(stale));
        }

        [Fact]
        public void AnItemThatDoesNotSupersedeTheOneQueued_IsNotQueued()
        {
            var sut = Sut();
            var item = MakeItem() with { Rank = 1 };
            sut.Enqueue([item]);

            var queued = new List<Work>();
            foreach (var again in new[] { item, item with { Rank = 0 } })
            {
                Assert.False(sut.WouldQueue(again));
                sut.Enqueue([again], queued.Add);
            }

            Assert.Empty(queued);
            Assert.Equal([item], sut.TrackedItems());
            Assert.True(sut.WouldQueue(item with { Rank = 2 }));
            Assert.True(sut.WouldQueue(MakeItem()));
        }

        /// <summary>The worker holds everything it drained, so a waiting item can be superseded after it was taken.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void WhatTheWorkerDoesWithASupersededItem_LeavesItsReplacementAlone(bool inFlight)
        {
            var sut = Sut();
            var item = MakeItem();
            sut.Enqueue([item]);
            using var turn = TakeTurn(sut);
            if (inFlight) sut.MarkProcessing(item);
            var better = item with { Rank = 1 };
            sut.Enqueue([better]);

            sut.MarkProcessing(item);
            sut.Defer(item);
            foreach (var disposition in EveryDisposition())
                sut.Apply(item, disposition.Data);

            Assert.Equal(QueueItemStatus.Queued, sut.StatusOf(item.Key));
            Assert.Null(sut.OutcomeOf(item.Key));
            Assert.Equal(0, sut.Counts().Completed);
            Assert.True(sut.Reader.TryRead(out var next));
            Assert.Equal(better, next);
            Assert.False(sut.Reader.TryRead(out _));
        }

        [Fact]
        public void ASettledItem_IsNoLongerSuperseded_ByAnything()
        {
            var sut = Sut();
            var item = MakeItem() with { Rank = 1 };
            EnqueueAndProcess(sut, item);
            sut.Apply(item, new Disposition.Complete(1.0));

            Assert.Empty(sut.TrackedItems());
            Assert.True(sut.WouldQueue(item with { Rank = 0 }));
        }

        // ── Worker turn ───────────────────────────────────────────────────────

        /// <summary>Takes the item off the channel and begins its turn, as the worker does.</summary>
        private static IDisposable TakeTurn(WorkQueue<Work> sut)
        {
            Assert.True(sut.Reader.TryRead(out var taken));
            return sut.BeginTurn(taken)!;
        }

        [Fact]
        public void AfterCancelAll_TheTurnKeepsItsProjectBusy_Stopping()
        {
            var sut = Sut();
            var item = MakeItem();
            sut.Enqueue([item]);
            using var turn = TakeTurn(sut);
            sut.MarkProcessing(item);

            sut.CancelAll();

            Assert.Null(sut.StatusOf(item.Key));
            Assert.Equal(new BusySource(BusySourceKind.AudioQueue, "Audio: stopping"), sut.BusyFor(Folder));
            Assert.Null(sut.BusyFor(new ProjectFolderId("another-book")));
        }

        [Fact]
        public void EndingTheTurn_ClearsBusy_AndAnnounces()
        {
            var sut = Sut();
            sut.Enqueue([MakeItem()]);
            var turn = TakeTurn(sut);
            sut.CancelAll();
            var changed = 0;
            sut.Changed += () => changed++;

            turn.Dispose();

            Assert.Null(sut.BusyFor(Folder));
            Assert.Equal(1, changed);
        }

        [Fact]
        public void ADrainedTurn_KeepsEveryProjectInTheBatchBusy()
        {
            var sut = Sut();
            var other = new ProjectFolderId("another-book");
            sut.Enqueue([MakeItem(), MakeItem(folder: other)]);
            Assert.True(sut.Reader.TryRead(out var first));
            using var turn = sut.BeginTurn(first);
            sut.DrainAll(first);

            sut.CancelAll();

            Assert.Equal("Audio: stopping", sut.BusyFor(Folder)?.Reason);
            Assert.Equal("Audio: stopping", sut.BusyFor(other)?.Reason);
        }

        [Fact]
        public void BusyFor_WhileATurnHoldsAProjectWithItemsLeft_CountsTheItems()
        {
            var sut = Sut();
            var item = MakeItem();
            sut.Enqueue([item, MakeItem()]);
            using var turn = TakeTurn(sut);
            sut.MarkProcessing(item);

            Assert.Equal("Audio: 2 items left", sut.BusyFor(Folder)?.Reason);
        }

        /// <summary>
        /// A turn Cancel all cut loose is still unwinding; nothing it marks or settles may reach the
        /// queue, not even for the same item queued again since.
        /// </summary>
        [Theory]
        [InlineData("MarkProcessing")]
        [InlineData("Defer")]
        [InlineData("Complete")]
        [InlineData("Failed")]
        [InlineData("RetryOnce")]
        public void ACutLooseTurn_LeavesTheItemQueuedAgainAlone(string then)
        {
            var completed = new List<WorkItemKey>();
            var sut = Sut(onComplete: completed.Add);
            var item = MakeItem();
            sut.Enqueue([item]);
            using var turn = TakeTurn(sut);
            sut.MarkProcessing(item);
            sut.CancelAll();
            sut.Enqueue([item]);
            var changed = 0;
            sut.Changed += () => changed++;

            switch (then)
            {
                case "MarkProcessing": sut.MarkProcessing(item); break;
                case "Defer": sut.Defer(item); break;
                case "Complete": sut.Apply(item, new Disposition.Complete(1.0)); break;
                case "Failed": sut.Apply(item, new Disposition.Failed("late")); break;
                default: sut.Apply(item, new Disposition.RetryOnce()); break;
            }

            Assert.Equal(QueueItemStatus.Queued, sut.StatusOf(item.Key));
            Assert.Null(sut.OutcomeOf(item.Key));
            Assert.Empty(completed);
            Assert.Equal(0, sut.Counts().Completed);
            Assert.Equal(0, changed);
            // Only the re-queue's own write is on the channel.
            Assert.True(sut.Reader.TryRead(out _));
            Assert.False(sut.Reader.TryRead(out _));
        }

        /// <summary>
        /// Cancel all can land between the worker's read and its turn; the item it read is cancelled
        /// and gets no turn, so it is never worked under the fresh token.
        /// </summary>
        [Fact]
        public void BeginTurn_ForAnItemCancelAllClearedSinceItsRead_IsNull()
        {
            var sut = Sut();
            sut.Enqueue([MakeItem()]);
            Assert.True(sut.Reader.TryRead(out var taken));

            sut.CancelAll();

            Assert.Null(sut.BeginTurn(taken));
            Assert.Null(sut.BusyFor(Folder));
        }

        [Fact]
        public void ATurnBegunAfterCancelAll_IsNotCutLoose()
        {
            var sut = Sut();
            sut.CancelAll();
            var item = MakeItem();
            sut.Enqueue([item]);
            using var turn = TakeTurn(sut);

            sut.MarkProcessing(item);

            Assert.Equal(QueueItemStatus.Processing, sut.StatusOf(item.Key));
        }

        // ── Reads ─────────────────────────────────────────────────────────────

        [Fact]
        public void ClearOutcome_AnnouncesOnlyWhenThereWasOne()
        {
            var sut = Sut();
            var item = MakeItem();
            EnqueueAndProcess(sut, item);
            sut.Apply(item, new Disposition.Failed("error"));
            var changed = 0;
            sut.Changed += () => changed++;

            sut.ClearOutcome(item.Key);
            sut.ClearOutcome(item.Key);

            Assert.Null(sut.OutcomeOf(item.Key));
            Assert.Equal(1, changed);
        }

        [Fact]
        public void BusyFor_CountsTheFoldersQueuedAndProcessingItems_InTheQueuesOwnWords()
        {
            var sut = Sut();
            var settled = MakeItem();
            EnqueueAndProcess(sut, settled);
            sut.Apply(settled, new Disposition.Failed("error"));
            sut.Enqueue([MakeItem(), MakeItem(), MakeItem(folder: new("another-book"))]);

            Assert.Equal(new BusySource(BusySourceKind.AudioQueue, "Audio: 2 items left"), sut.BusyFor(Folder));
        }

        [Fact]
        public void KnownKeys_AreTheTrackedItemsAndThoseWithAQueueOutcome()
        {
            var sut = Sut();
            var completed = MakeItem();
            EnqueueAndProcess(sut, completed);
            sut.Apply(completed, new Disposition.Complete(1.0));
            var failed = MakeItem();
            EnqueueAndProcess(sut, failed);
            sut.Apply(failed, new Disposition.Failed("error"));
            var queued = MakeItem();
            sut.Enqueue([queued]);

            Assert.Equal(new[] { failed.Key, queued.Key }.OrderBy(k => k.Id), sut.KnownKeys().OrderBy(k => k.Id));
        }

        [Fact]
        public void Counts_ReadQueuedAndProcessing()
        {
            var sut = Sut();
            var first = MakeItem();
            sut.Enqueue([first, MakeItem()]);
            sut.MarkProcessing(first);

            var counts = sut.Counts();

            Assert.Equal((1, 1), (counts.Queued, counts.Processing));
        }
    }
}
