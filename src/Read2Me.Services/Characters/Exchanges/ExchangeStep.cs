using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;
using Read2Me.Core.Models;
using Read2Me.Data.Entities;
using Read2Me.Services.Characters.ChapterPass;
using Read2Me.Services.Llm;

namespace Read2Me.Services.Characters.Exchanges
{
    /// <summary>
    /// Works out the script lines whose labels are not names (<c>Q.</c>, <c>A.</c>, <c>HE:</c>) before
    /// the rung's own step sees the chapter, in every prompt style: one question per exchange, asking
    /// who each label is. The rest of the chapter goes to <paramref name="inner"/> untouched, and so
    /// does a whole chapter without such lines.
    /// <para>
    /// Only the run's paragraphs are answered for. Speakers on the exchange's other lines are taken as
    /// known, and in a run over a node (<see cref="ParagraphAsk.MissingSpeakers"/>) so is every line of
    /// its own that has one. When they agree on one person for a label, the run's lines take that speaker
    /// without a question, which is how one line assigned by hand fills in the rest.
    /// </para>
    /// <para>
    /// Requests are short, greedy and thinking-off whatever the rung says, except that the walk's
    /// retry of an unreadable answer keeps its temperature, so it is not the same answer again.
    /// </para>
    /// </summary>
    internal sealed class ExchangeStep(
        IChainStep inner,
        ILlmCompletionRunner runner,
        IProjectReader reader,
        CharacterResolver resolver,
        ILogger<ExchangeStep> logger)
        : IChainStep
    {
        /// <summary>Room for one label and its name; the grammar ends the answer well before it.</summary>
        private const int MaxTokensPerLabel = 32;

        /// <inheritdoc/>
        async IAsyncEnumerable<(QueuedParagraph Item, StepOutcome Step)> IChainStep.RunAsync(
            IReadOnlyList<QueuedParagraph> items,
            ChainStepOptions opts,
            AttributionQueueCallbacks? callbacks,
            [EnumeratorCancellation] CancellationToken ct)
        {
            foreach (var group in items.GroupBy(i => (i.Folder, i.ChapterId)))
                await foreach (var outcome in RunChapterAsync([.. group], opts, callbacks, ct))
                    yield return outcome;
        }

        private async IAsyncEnumerable<(QueuedParagraph Item, StepOutcome Step)> RunChapterAsync(
            List<QueuedParagraph> group, ChainStepOptions opts,
            AttributionQueueCallbacks? callbacks, [EnumeratorCancellation] CancellationToken ct)
        {
            var pending = group.ToDictionary(i => i.ParagraphId);
            var snapshot = await reader.GetChapterParagraphsForAttributionAsync(group[0].Folder, group[0].ChapterId);
            var exchanges = ExchangeFinder.Find(snapshot)
                .Where(e => e.Paragraphs.Any(k => pending.ContainsKey(snapshot[k].ParagraphId)))
                .ToList();

            if (exchanges.Count > 0)
            {
                var chapter = await OpenAsync(group, snapshot);
                foreach (var exchange in exchanges)
                {
                    var run = exchange.Paragraphs.Where(k => pending.ContainsKey(snapshot[k].ParagraphId)).ToList();
                    callbacks?.ChunkStarted?.Invoke([.. run.Select(k => pending[snapshot[k].ParagraphId])]);

                    var (speakers, failure) = await WorkOutAsync(chapter, exchange, run, opts, ct);
                    foreach (var k in run)
                    {
                        pending.Remove(snapshot[k].ParagraphId, out var item);
                        yield return (item, Outcome(chapter, k, speakers, failure));
                    }

                    // A service that is down or loading answers nothing else either, so the rest of the
                    // chapter gets the same outcome, as in the chapter pass.
                    if (failure is not null && failure.Trigger != EscalationTrigger.ParseFailure)
                    {
                        foreach (var item in group.Where(i => pending.ContainsKey(i.ParagraphId)))
                            yield return (item, failure);
                        yield break;
                    }
                }
            }

            var rest = group.Where(i => pending.ContainsKey(i.ParagraphId)).ToList();
            if (rest.Count > 0)
                await foreach (var outcome in inner.RunAsync(rest, opts, callbacks, ct))
                    yield return outcome;
        }

        /// <summary>
        /// A chapter whose exchanges are being worked out. <c>Characters</c> is the cast, read once and
        /// extended by each Character an exchange creates.
        /// </summary>
        private sealed record Chapter(
            ProjectFolderId Folder, IReadOnlyList<ChapterParagraph> Snapshot, ExchangePrompt Prompt,
            List<Character> Characters);

        private async Task<Chapter> OpenAsync(List<QueuedParagraph> group, IReadOnlyList<ChapterParagraph> snapshot)
        {
            var folder = group[0].Folder;
            var project = await reader.GetProjectAsync(folder);
            var characters = await reader.GetCharactersWithAliasesAsync(folder);
            var prompt = new ExchangePrompt(
                project?.BookTitle ?? string.Empty, project?.Author ?? string.Empty, characters, snapshot,
                group.Where(i => i.Ask != ParagraphAsk.MissingSpeakers).Select(i => i.ParagraphId).ToHashSet());
            return new Chapter(folder, snapshot, prompt, characters);
        }

        /// <summary>
        /// Who each label of the exchange is, by label key, for the labels of the run's lines not known yet:
        /// first from the lines already known, then by asking for the others. A label nobody could be
        /// named for is <see cref="AttributionWire.Unknown"/>; one missing altogether was asked about
        /// and got no answer, which <c>Failure</c> explains.
        /// </summary>
        private async Task<(Dictionary<string, string> Speakers, StepOutcome? Failure)> WorkOutAsync(
            Chapter chapter, Exchange exchange, IReadOnlyList<int> run, ChainStepOptions opts, CancellationToken ct)
        {
            var lines = exchange.Paragraphs
                .SelectMany(k => chapter.Snapshot[k].Items.Select((item, ii) => (K: k, Ii: ii, Item: item)))
                .Where(l => l.Item.IsDialog)
                .ToLookup(l => ScriptLabels.Key(l.Item.ScriptLabel!));

            var inRun = run.ToHashSet();
            bool IsKnown((int K, int Ii, ContextItem Item) line) => chapter.Prompt.IsKnown(line.K, line.Item);
            bool IsOpen((int K, int Ii, ContextItem Item) line) => inRun.Contains(line.K) && !IsKnown(line);
            var speakers = new Dictionary<string, string>();
            var asked = new Dictionary<string, string>();
            foreach (var label in lines.Where(l => l.Any(IsOpen)))
            {
                var known = label
                    .Where(IsKnown)
                    .Select(l => l.Item.Speaker)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                if (known.Count == 1)
                    Name(label.Key, known[0]);
                else
                    asked[label.Key] = label.First().Item.ScriptLabel!;
            }

            if (asked.Count == 0)
                return (speakers, null);

            var answer = await AskAsync(chapter.Prompt, exchange, asked, opts, ct);
            if (answer.Outcome == LlmRunOutcome.ParseFailed)
            {
                logger.LogWarning("Failed to parse the exchange answer at [{K}] on config {ConfigName}: {Raw}",
                    exchange.Paragraphs[0], opts.Config.Name, answer.Raw);
                return (speakers, new StepOutcome(
                    new AttributionOutcome(AttributionStatus.Failed, null, answer.Error), EscalationTrigger.ParseFailure));
            }
            if (answer.Outcome != LlmRunOutcome.Completed)
            {
                logger.LogWarning("No answer for the exchange at [{K}] on config {ConfigName}: {Outcome} {Reason}",
                    exchange.Paragraphs[0], opts.Config.Name, answer.Outcome, answer.Error);
                return (speakers, StepOutcome.Infra(answer.Outcome, answer.Error));
            }

            foreach (var key in asked.Keys)
            {
                if (await AcceptAsync(chapter, exchange, answer.Value![key], ct) is { } name)
                    Name(key, name);
                else
                    speakers[key] = AttributionWire.Unknown;
            }

            logger.LogInformation(
                "Exchange [{From}]–[{To}], {Count} paragraph(s) in the run, config {ConfigName}: {Speakers} (answered {Answer})",
                exchange.Paragraphs[0], exchange.Paragraphs[^1], run.Count, opts.Config.Name,
                string.Join(", ", speakers.Select(s => $"{s.Key}={s.Value}")), answer.Raw.ReplaceLineEndings("; "));
            return (speakers, null);

            // The run's lines show the name from here on: to this exchange's question, and to later ones.
            void Name(string key, string name)
            {
                speakers[key] = name;
                foreach (var line in lines[key].Where(IsOpen))
                    chapter.Prompt.SetSpeaker(line.K, line.Ii, name);
            }
        }

        private async Task<LlmRunResult<IReadOnlyDictionary<string, string>>> AskAsync(
            ExchangePrompt prompt, Exchange exchange, Dictionary<string, string> labels,
            ChainStepOptions opts, CancellationToken ct)
        {
            prompt.Fit(exchange, labels);
            var answer = await RunAsync();
            // The character budget is an estimate of tokens; llama's 400 is the truth. One more trim.
            if (answer.Outcome == LlmRunOutcome.Failed && ChapterPassBudget.IsContextOverflow(answer.Error)
                && prompt.Trim(exchange))
                answer = await RunAsync();
            return answer;

            Task<LlmRunResult<IReadOnlyDictionary<string, string>>> RunAsync() => runner.RunAsync(
                new LlmRunRequest(
                    opts.Config, prompt.UserMessage(exchange, labels),
                    $"{exchange.Paragraphs.Count} script lines: who is {string.Join(" and ", labels.Values)}",
                    Shape: CompletionShape.None, DisableThinking: true,
                    Overrides: new LlmRunOverrides(
                        MaxTokens: MaxTokensPerLabel * labels.Count, Temperature: opts.TemperatureOverride ?? 0),
                    SystemPrompt: prompt.SystemText, Grammar: prompt.Grammar(labels.Keys),
                    DisplayPrompt: prompt.DisplayTail(exchange, labels)),
                ExchangePrompt.Parser(labels.Keys), ct);
        }

        /// <summary>
        /// The Character's name for an answer, or null when it is unknown or fails the name check. A
        /// name nobody answers to becomes a new Character.
        /// </summary>
        private async Task<string?> AcceptAsync(Chapter chapter, Exchange exchange, string answer, CancellationToken ct)
        {
            if (AttributionWire.IsUnknownSpeaker(answer) || AttributionWire.IsNarrator(answer)
                || ScriptLabels.IsNotAName(answer) || !chapter.Prompt.Shows(exchange, answer))
                return null;

            if (chapter.Characters.FirstOrDefault(c => CharacterResolver.Matches(c, answer)) is { } listed)
                return listed.Name;

            var name = CharacterNames.NormalCase(answer);
            var id = await resolver.ResolveOrCreateAsync(chapter.Folder, name, ct);
            chapter.Characters.Add(new Character { Id = id, Name = name });
            logger.LogInformation("Exchange created '{Name}'", name);
            return name;
        }

        /// <summary>
        /// One paragraph's outcome: the speakers of its lines that weren't known, or the failure when one
        /// of them has no answer.
        /// </summary>
        private static StepOutcome Outcome(
            Chapter chapter, int k, Dictionary<string, string> speakers, StepOutcome? failure)
        {
            var items = chapter.Snapshot[k].Items;
            var answered = new List<AttributedItem>();
            for (var ii = 0; ii < items.Count; ii++)
            {
                if (!items[ii].IsDialog || chapter.Prompt.IsKnown(k, items[ii]))
                    continue;
                if (!speakers.TryGetValue(ScriptLabels.Key(items[ii].ScriptLabel!), out var speaker))
                    return failure!;
                answered.Add(new AttributedItem(ii, speaker, null));
            }

            var unknown = answered.Any(a => AttributionWire.IsUnknownSpeaker(a.Speaker));
            return new StepOutcome(
                new AttributionOutcome(
                    unknown ? AttributionStatus.Unknown : AttributionStatus.Resolved,
                    AttributionAnswer.For(answered, items) with { SpeakersOnly = true }, null),
                unknown ? EscalationTrigger.Unknown : EscalationTrigger.None);
        }
    }
}
