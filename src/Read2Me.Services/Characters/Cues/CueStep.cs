using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;
using Read2Me.AppData.Entities;
using Read2Me.Services.Characters.ChapterPass;
using Read2Me.Services.Llm;

namespace Read2Me.Services.Characters.Cues
{
    /// <summary>A paragraph with lines to ask the cue-only question about.</summary>
    /// <param name="Lines">The items to ask about.</param>
    /// <param name="Reason">Why its speakers fell short, when they did; carried onto its last outcome.</param>
    internal sealed record CueRequest(QueuedParagraph Item, IReadOnlySet<Guid> Lines, string? Reason = null);

    /// <summary>
    /// Asks how lines are spoken whose speaker is already settled: one short, thinking-off question per
    /// line, worded by the rung's prompt style (<see cref="ICuePrompt"/>). It never changes a speaker.
    /// <para>
    /// The chapter is read when its turn comes, so speakers saved a moment ago are shown. A line that
    /// has lost its speaker since, or whose cue has become protected, is not asked.
    /// </para>
    /// <para>
    /// An unusable answer is asked again once, off greedy. After that the paragraph fails, but the cues
    /// its other lines got are saved first, in a partial outcome.
    /// </para>
    /// </summary>
    internal sealed class CueStep(
        ILlmCompletionRunner runner, IProjectReader reader, LlmPromptService prompts, ILogger<CueStep> logger)
    {
        /// <summary>Streams each paragraph's outcomes: at most one partial, then its last.</summary>
        public async IAsyncEnumerable<(QueuedParagraph Item, AttributionOutcome Outcome)> RunAsync(
            IReadOnlyList<CueRequest> requests, ChainStepOptions opts, AttributionQueueCallbacks? callbacks,
            [EnumeratorCancellation] CancellationToken ct)
        {
            foreach (var group in requests.GroupBy(r => (r.Item.Folder, r.Item.ChapterId)))
                await foreach (var outcome in RunChapterAsync([.. group], opts, callbacks, ct))
                    yield return outcome;
        }

        private async IAsyncEnumerable<(QueuedParagraph Item, AttributionOutcome Outcome)> RunChapterAsync(
            List<CueRequest> requests, ChainStepOptions opts, AttributionQueueCallbacks? callbacks,
            [EnumeratorCancellation] CancellationToken ct)
        {
            var first = requests[0].Item;
            var chapter = await reader.GetChapterParagraphsForAttributionAsync(first.Folder, first.ChapterId);
            var prompt = await OpenAsync(first, chapter, opts.EffectiveStyle);
            var index = chapter.Select((p, k) => (p.ParagraphId, k)).ToDictionary(x => x.ParagraphId, x => x.k);

            AttributionOutcome? down = null;
            foreach (var request in requests.OrderBy(r => index.GetValueOrDefault(r.Item.ParagraphId, -1)))
            {
                // A service that is down or loading answers nothing else either: the rest of the chapter
                // gets the same outcome, as in the chapter pass.
                if (down is not null)
                {
                    yield return (request.Item, down);
                    continue;
                }

                // Attribution was asked for it since: that run decides the paragraph.
                if (Superseded(request))
                    continue;

                callbacks?.ChunkStarted?.Invoke([request.Item]);

                var k = index.GetValueOrDefault(request.Item.ParagraphId, -1);
                IReadOnlyList<ContextItem> items = k < 0 ? [] : chapter[k].Items;
                var cues = new Dictionary<int, string?>();
                AttributionOutcome? failure = null;
                for (var ii = 0; ii < items.Count && down is null && !Superseded(request); ii++)
                {
                    if (!request.Lines.Contains(items[ii].ItemId) || !items[ii].HasSpeaker || items[ii].CueProtected)
                        continue;

                    var run = await AskAsync(prompt, k, ii, request.Item, opts, ct);
                    if (run.Outcome == LlmRunOutcome.Completed)
                        cues[ii] = run.Value;
                    else if (run.Outcome == LlmRunOutcome.ParseFailed)
                        failure = new AttributionOutcome(AttributionStatus.Failed, null, run.Error);
                    else
                        failure = down = StepOutcome.Infra(run.Outcome, run.Error).Outcome;
                }

                var answered = new AttributionOutcome(
                    request.Reason is null ? AttributionStatus.Resolved : AttributionStatus.Unknown,
                    AttributionAnswer.ForCues(cues, items), request.Reason);
                if (failure is null)
                {
                    yield return (request.Item, answered);
                    continue;
                }
                if (cues.Count > 0)
                    yield return (request.Item, answered with { IsPartial = true });
                yield return (request.Item, failure);
            }

            bool Superseded(CueRequest request) => callbacks?.IsSuperseded?.Invoke(request.Item) ?? false;
        }

        private async Task<ICuePrompt> OpenAsync(
            QueuedParagraph first, IReadOnlyList<ChapterParagraph> chapter, AttributionPromptStyle style)
        {
            var project = await reader.GetProjectAsync(first.Folder);
            var (title, author) = (project?.BookTitle ?? string.Empty, project?.Author ?? string.Empty);
            if (style != AttributionPromptStyle.Chapter)
            {
                var (before, after) = await prompts.GetContextWindowAsync();
                return new CuePrompt(title, author, chapter, before, after);
            }

            var characters = await reader.GetCharactersWithAliasesAsync(first.Folder);
            return new ChapterCuePrompt(
                new ChapterPassPrompt(title, author, characters, chapter, queued: new HashSet<Guid>()), chapter);
        }

        /// <summary>One line's cue: asked, and asked once more when the answer can't be used.</summary>
        private async Task<LlmRunResult<string>> AskAsync(
            ICuePrompt prompt, int k, int ii, QueuedParagraph item, ChainStepOptions opts, CancellationToken ct)
        {
            while (prompt.NeedsTrim(k, ii) && prompt.Trim(k))
            {
            }

            var run = await RunAsync(temperature: 0);
            // The character budget is an estimate of tokens; llama's 400 is the truth. One more trim.
            if (run.Outcome == LlmRunOutcome.Failed && ChapterPassBudget.IsContextOverflow(run.Error) && prompt.Trim(k))
                run = await RunAsync(temperature: 0);
            if (run.Outcome != LlmRunOutcome.ParseFailed)
                return run;

            logger.LogWarning("Unusable delivery cue for [{K}.{Ii}] on config {ConfigName}, asking once more: {Raw}",
                k, ii, opts.Config.Name, run.Raw);
            run = await RunAsync(opts.Resampled().TemperatureOverride!.Value);
            if (run.Outcome == LlmRunOutcome.ParseFailed)
                logger.LogWarning("Unusable delivery cue for [{K}.{Ii}] again: {Raw}", k, ii, run.Raw);
            return run;

            Task<LlmRunResult<string>> RunAsync(double temperature) =>
                runner.RunAsync(prompt.Request(k, ii, item, opts.Config, temperature), prompt.Parser, ct);
        }
    }
}
