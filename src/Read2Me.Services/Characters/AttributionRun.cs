using System.Runtime.CompilerServices;
using Read2Me.Core.Models;
using Read2Me.Services.Characters.Cues;

namespace Read2Me.Services.Characters
{
    /// <summary>
    /// One run over the drained queue: who speaks first, then how. Every line without a
    /// settled speaker goes through the <see cref="AttributionEscalationChain">walk</see> as ever. A line
    /// whose speaker is settled is asked the cue-only question instead (<see cref="CueStep"/>):
    /// <list type="bullet">
    /// <item>one whose speaker the script gave (<see cref="ContextItem.IsSettled"/>),</item>
    /// <item>one whose exchange the walk has just worked out,</item>
    /// <item>one in a paragraph taken only for its cues, by attribution or by a <b>Delivery cue run</b>
    /// (<see cref="QueuedParagraph.Ask"/>), or tried again after its speakers were saved
    /// (<see cref="QueuedParagraph.CuesLeft"/>).</item>
    /// </list>
    /// A line with a protected cue isn't asked for one.
    /// <para>
    /// The cues come last, over the whole queue, on the chain's first rung only: they need the speakers,
    /// and asking them in between would swap models back and forth. A paragraph that has both gets its
    /// speakers in a partial outcome (<see cref="AttributionOutcome.IsPartial"/>), so they are saved and
    /// shown at once and a failed cue can't lose them. From then on its outcomes carry the paragraph with
    /// <see cref="QueuedParagraph.CuesLeft"/> set, so putting that one back on the queue asks only for the cues.
    /// </para>
    /// </summary>
    internal class AttributionRun(
        AttributionEscalationChain chain, CueStep cues, IProjectReader reader, LlmSettingsService settings)
    {
        /// <summary>
        /// Streams each paragraph's outcomes as they are decided. The caller must save a yielded outcome
        /// before taking the next one: the cue questions read the speakers back.
        /// </summary>
        public virtual async IAsyncEnumerable<(QueuedParagraph Item, AttributionOutcome Outcome)> RunAsync(
            IReadOnlyList<QueuedParagraph> queued, AttributionQueueCallbacks? callbacks,
            [EnumeratorCancellation] CancellationToken ct)
        {
            var rungs = await settings.GetAttributionChainAsync();
            var paragraphs = await ReadAsync(queued);
            var walk = new List<QueuedParagraph>();
            var asks = new List<CueRequest>();
            foreach (var item in queued)
            {
                // With no LLM the walk says so for every paragraph.
                var items = paragraphs.GetValueOrDefault((item.Folder, item.ParagraphId));
                if (rungs.Count == 0 || AsksWhoSpeaks(item, items))
                    walk.Add(item);
                else
                    asks.Add(new CueRequest(item, item.CuesLeft?.Lines ?? Lines(items ?? [], i => item.Ask switch
                    {
                        ParagraphAsk.ScriptCues => i.WaitsForCue && i.ScriptLabel is not null,
                        ParagraphAsk.WaitingCues => i.WaitsForCue,
                        ParagraphAsk.EveryCue => i.HasSpeaker,
                        _ => i.IsSettled,
                    })));
            }

            await foreach (var (item, outcome) in chain.AttributeQueueAsync(walk, callbacks, ct))
            {
                var lines = outcome.Answer is { } answer
                    && paragraphs.GetValueOrDefault((item.Folder, item.ParagraphId)) is { } items
                    ? Lines(items, i => i.IsSettled || WorkedOut(answer).Contains(i.ItemId)
                        || (item.Ask == ParagraphAsk.MissingSpeakers && answer.SpeakersOnly
                            && i.WaitsForCue && i.ScriptLabel is not null))
                    : [];
                if (lines.Count == 0)
                {
                    yield return (item, outcome);
                    continue;
                }

                var saved = item with
                {
                    CuesLeft = new CuesLeft(lines, outcome.FailureReason, outcome.Status == AttributionStatus.Unknown),
                };
                asks.Add(new CueRequest(saved, lines));
                yield return (saved, outcome with { IsPartial = true });
                callbacks?.ItemDeferred?.Invoke(saved);
            }

            if (asks.Count == 0)
                yield break;

            var first = rungs[0];
            var opts = new ChainStepOptions(first.Config, IsFinal: true, SelfConsistency: false, Style: first.Style);
            await foreach (var outcome in cues.RunAsync(asks, opts, callbacks, ct))
                yield return outcome;
        }

        /// <summary>
        /// Whether some line of the paragraph has to be asked who speaks it. A cue run never asks that,
        /// not even of a paragraph that is gone from its chapter (null).
        /// </summary>
        private static bool AsksWhoSpeaks(QueuedParagraph item, IReadOnlyList<ContextItem>? items) =>
            item.CuesLeft is null && item.Ask switch
            {
                ParagraphAsk.Speakers or ParagraphAsk.MissingSpeakers => items is null
                    || items.Any(i => i.IsDialog && !i.IsSettled) || !items.Any(i => i.IsDialog),
                ParagraphAsk.ScriptCues => items is null,
                _ => false,
            };

        private static HashSet<Guid> Lines(IReadOnlyList<ContextItem> items, Func<ContextItem, bool> asked) =>
            [.. items.Where(i => i.IsDialog && !i.CueProtected && asked(i)).Select(i => i.ItemId)];

        /// <summary>
        /// The lines an exchange's answer named. Only an exchange answers speakers alone; every other
        /// answer has brought its cues with it.
        /// </summary>
        private static HashSet<Guid> WorkedOut(AttributionAnswer answer) =>
            answer.SpeakersOnly
                ? [.. answer.Items
                    .Where(a => !Llm.AttributionWire.IsUnknownSpeaker(a.Speaker))
                    .Select(a => answer.ItemIds[a.Index]).OfType<Guid>()]
                : [];

        /// <summary>The queued paragraphs' items, from one read per chapter.</summary>
        private async Task<Dictionary<(ProjectFolderId Folder, Guid ParagraphId), IReadOnlyList<ContextItem>>> ReadAsync(
            IReadOnlyList<QueuedParagraph> queued)
        {
            var paragraphs = new Dictionary<(ProjectFolderId, Guid), IReadOnlyList<ContextItem>>();
            foreach (var (folder, chapterId) in queued.Select(q => (q.Folder, q.ChapterId)).Distinct())
                foreach (var paragraph in await reader.GetChapterParagraphsForAttributionAsync(folder, chapterId))
                    paragraphs[(folder, paragraph.ParagraphId)] = paragraph.Items;
            return paragraphs;
        }
    }
}
