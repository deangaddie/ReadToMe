using Read2Me.Core.Models;
using Read2Me.Services.Audio;
using Read2Me.Services.Characters;
using Read2Me.Services.History;

namespace Read2Me.Services.UseCases
{
    /// <summary>How many an enqueue queued; with a <paramref name="Refusal"/>, none were.</summary>
    public readonly record struct EnqueueOutcome(int Enqueued, ActivityRefusal? Refusal = null);

    /// <summary>
    /// How many lines a <b>Delivery cue run</b> queued, and how many it skipped for having no speaker;
    /// with a <paramref name="Refusal"/>, both are 0.
    /// </summary>
    public readonly record struct CueEnqueueOutcome(int Lines, int SkippedNoSpeaker, ActivityRefusal? Refusal = null);

    /// <summary>
    /// What a <b>Delivery cue run</b> from a scope would do if it were enqueued now.
    /// </summary>
    /// <param name="Unattributed">Every line of the scope with no speaker.</param>
    /// <param name="Lines">The lines it would queue.</param>
    /// <param name="SkippedNoSpeaker">
    /// The lines it would skip for having no speaker. Fewer than <paramref name="Unattributed"/> only
    /// while some of them are in paragraphs already queued, which it doesn't look at.
    /// </param>
    /// <param name="LinesWithAudio">How many of <paramref name="Lines"/> have audio, discarded where the cue changes.</param>
    public sealed record CueRunPreview(int Unattributed, int Lines, int SkippedNoSpeaker, int LinesWithAudio);

    /// <summary>
    /// Node-scoped enqueue recipes shared by the UI and the agent API: resolve the
    /// paragraphs/items under a node, order them by book position, hand them to the
    /// singleton queues. The queues dedupe (TryMarkQueued), so re-enqueueing is safe.
    /// Each answers how many it queued, or the <see cref="ProjectActivity"/> gate's refusal when
    /// the queue refused them.
    /// </summary>
    public class EnqueueUseCases(
        ICharacterReader characterReader,
        IBookContentReader bookReader,
        IAudioItemReader audioReader,
        CharacterQueueService characterQueue,
        AudioQueueService audioQueue)
    {
        public virtual async Task<EnqueueOutcome> EnqueueAttributionAsync(
            ProjectFolderId folder, BookNodeLevel level, Guid nodeId, bool unprocessedOnly = true)
        {
            var refs = unprocessedOnly
                ? await characterReader.GetUnprocessedParagraphsAsync(folder, level, nodeId)
                : await characterReader.GetCharacterParagraphsAsync(folder, level, nodeId);
            return await EnqueueAttributionAsync(folder, refs, unprocessedOnly ? ParagraphAsk.MissingSpeakers : ParagraphAsk.Speakers);
        }

        /// <summary>
        /// The web reader's selection: an explicit id list rather than a node. Ids that are not
        /// Character paragraphs are dropped by the read, so the answer counts what was queued.
        /// </summary>
        public virtual async Task<EnqueueOutcome> EnqueueAttributionAsync(ProjectFolderId folder, IReadOnlyList<Guid> paragraphIds)
        {
            var refs = await characterReader.GetCharacterParagraphRefsAsync(folder, paragraphIds);
            return await EnqueueAttributionAsync(folder, refs, ParagraphAsk.Speakers);
        }

        private async Task<EnqueueOutcome> EnqueueAttributionAsync(
            ProjectFolderId folder, List<CharacterParagraphRef> refs, ParagraphAsk ask)
        {
            if (refs.Count == 0)
                return new(0);

            var ancestry = refs.ToDictionary(r => r.ParagraphId);
            var ordered = await bookReader.GetOrderedParagraphsAsync(folder, ancestry.Keys);
            var items = ordered.Select(p =>
            {
                var anc = ancestry[p.ParagraphId];
                return new QueuedParagraph(folder, p.ParagraphId, p.Preview, anc.ChapterId, anc.PartId, anc.VolumeId,
                    Ask: anc.CuesOnly ? ParagraphAsk.ScriptCues : ask);
            }).ToList();

            return characterQueue.Enqueue(items) is { } refusal ? new(0, refusal) : new(items.Count);
        }

        /// <summary>
        /// Queues a <b>Delivery cue run</b>. A paragraph already queued, for attribution or for the same
        /// lines, is left as it is, so its lines count neither as queued nor as skipped.
        /// </summary>
        public virtual async Task<CueEnqueueOutcome> EnqueueCuesAsync(ProjectFolderId folder, CueRunScope scope)
        {
            var found = await FindCueParagraphsAsync(folder, scope);
            var skipped = found.Where(p => p.Free).Sum(p => p.Ref.NoSpeaker);
            var taken = found.Where(p => p.Free && p.Ref.Lines > 0).ToDictionary(p => p.Ref.ParagraphId);
            if (taken.Count == 0)
                return new(0, skipped);

            var ordered = await bookReader.GetOrderedParagraphsAsync(folder, taken.Keys);
            var lines = 0;
            var refusal = characterQueue.Enqueue(
                ordered.Select(p => taken[p.ParagraphId].Item with { Preview = p.Preview }),
                queued => lines += taken[queued.ParagraphId].Ref.Lines);
            return refusal is null ? new(lines, skipped) : new(0, 0, refusal);
        }

        /// <summary>What <see cref="EnqueueCuesAsync"/> would answer now, and what the run would touch.</summary>
        public virtual async Task<CueRunPreview> PreviewCuesAsync(
            ProjectFolderId folder, CueRunScope scope, CancellationToken ct = default)
        {
            var found = await FindCueParagraphsAsync(folder, scope, ct);
            var free = found.Where(p => p.Free).Select(p => p.Ref).ToList();
            return new CueRunPreview(
                Unattributed: found.Sum(p => p.Ref.NoSpeaker),
                Lines: free.Sum(p => p.Lines),
                SkippedNoSpeaker: free.Sum(p => p.NoSpeaker),
                LinesWithAudio: free.Sum(p => p.LinesWithAudio));
        }

        /// <summary>The scope's paragraphs, each with its request and whether the queue would take that now.</summary>
        private async Task<List<(CueParagraphRef Ref, QueuedParagraph Item, bool Free)>> FindCueParagraphsAsync(
            ProjectFolderId folder, CueRunScope scope, CancellationToken ct = default)
        {
            var ask = scope is CueRunScope.Paragraphs ? ParagraphAsk.EveryCue : ParagraphAsk.WaitingCues;
            return [.. (await characterReader.GetCueParagraphsAsync(folder, scope, ct)).Select(p =>
            {
                var item = new QueuedParagraph(
                    folder, p.ParagraphId, Preview: "", p.ChapterId, p.PartId, p.VolumeId, Ask: ask);
                return (p, item, characterQueue.WouldQueue(item));
            })];
        }

        public virtual async Task<EnqueueOutcome> EnqueueAudioAsync(
            ProjectFolderId folder, BookNodeLevel level, Guid nodeId,
            bool needsAudioOnly = true, bool narratorOnlyMode = false)
        {
            var refs = await audioReader.GetAudioItemRefsAsync(folder, level, nodeId, needsAudioOnly, narratorOnlyMode);
            if (refs.Count == 0)
                return new(0);

            return await EnqueueAudioAsync(folder, refs.Select(r => r.ParagraphItemId).ToList());
        }

        /// <summary>
        /// The web reader's audio selection or a single retry: an explicit item id list rather than a
        /// node. Ids that name nothing drop out of the ordering read, so the answer counts what was queued.
        /// </summary>
        public virtual async Task<EnqueueOutcome> EnqueueAudioAsync(ProjectFolderId folder, IReadOnlyList<Guid> itemIds)
        {
            if (itemIds.Count == 0)
                return new(0);

            var ordered = await audioReader.GetOrderedAudioItemRefsAsync(folder, itemIds);
            return audioQueue.Enqueue(ordered.Select(r => new QueuedAudioItem(folder, r))) is { } refusal
                ? new(0, refusal)
                : new(ordered.Count);
        }
    }
}
