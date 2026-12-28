using Microsoft.Extensions.Logging.Abstractions;
using Read2Me.AppData.Entities;
using Read2Me.Core.Models;
using Read2Me.Data;
using Read2Me.Data.Entities;
using Read2Me.Services;
using Read2Me.Services.Characters;
using Read2Me.Services.Characters.ChapterPass;
using Read2Me.Services.Characters.Cues;
using Read2Me.Services.Characters.Exchanges;
using Read2Me.Services.Events;
using Read2Me.Services.Llm;
using Read2Me.Tests.Fakes;
using Read2Me.Tests.Infrastructure;
using Xunit;

namespace Read2Me.Tests.Services.Characters.Cues
{
    /// <summary>
    /// Which question each kind of line gets in one attribution run (#693), over the production steps
    /// as DI wires them. Each outcome is saved before the next is taken, as the queue processor does.
    /// </summary>
    public class AttributionRunTests : AppDbTestBase
    {
        private const string First = "first";
        private const string Second = "second";
        private static readonly ProjectFolderId Folder = new("the-ferry-inquiry");
        private static readonly Guid ChapterId = Guid.NewGuid();

        public static TheoryData<AttributionPromptStyle> Styles =>
            [AttributionPromptStyle.Full, AttributionPromptStyle.Simple, AttributionPromptStyle.Chapter];

        private static ContextItem Narr(string text) =>
            new(Guid.NewGuid(), text, AttributionWire.Narration, AttributionWire.Narrator);

        /// <summary>A line whose speaker the script gave.</summary>
        private static ContextItem Named(string text, string speaker = "Ada Crane") =>
            new(Guid.NewGuid(), text, AttributionWire.Dialog, speaker, speaker.ToUpperInvariant() + ".", SpeakerProtected: true);

        /// <summary>A line of an ordinary book.</summary>
        private static ContextItem Ordinary(string text, string speaker = AttributionWire.Unknown) =>
            new(Guid.NewGuid(), text, AttributionWire.Dialog, speaker);

        private static ContextItem Labelled(string label, string text, string speaker = AttributionWire.Unknown) =>
            new(Guid.NewGuid(), text, AttributionWire.Dialog, speaker, label);

        private sealed class Book(params ContextItem[][] paragraphs) : ProjectReaderFakeBase
        {
            public List<ChapterParagraph> Chapter { get; } =
                [.. paragraphs.Select(items => new ChapterParagraph(Guid.NewGuid(), items))];

            /// <summary>Everything saved for an item: its speaker, and its cue once a run answered for one.</summary>
            public Dictionary<Guid, string?> Cues { get; } = [];

            public ContextItem Item(int k, int ii = 0) => Chapter[k].Items[ii];

            public string? Cue(int k, int ii = 0) => Cues.GetValueOrDefault(Item(k, ii).ItemId, "(not asked)");

            public void Save(QueuedParagraph paragraph, AttributionAnswer answer)
            {
                var k = Chapter.FindIndex(p => p.ParagraphId == paragraph.ParagraphId);
                var items = Chapter[k].Items.ToList();
                foreach (var answered in answer.Items)
                {
                    var at = items.FindIndex(i => i.ItemId == answer.ItemIds[answered.Index]);
                    if (at < 0) continue;
                    if (!AttributionWire.IsUnknownSpeaker(answered.Speaker))
                        items[at] = items[at] with { Speaker = answered.Speaker };
                    if (!answer.SpeakersOnly)
                        Cues[items[at].ItemId] = answered.VoiceInstructions;
                }
                Chapter[k] = Chapter[k] with { Items = items };
            }

            public override Task<Project?> GetProjectAsync(ProjectFolderId f) =>
                Task.FromResult<Project?>(new Project { BookTitle = "The Ferry Inquiry", Author = "Test" });

            public override Task<List<Character>> GetCharactersWithAliasesAsync(ProjectFolderId f) =>
                Task.FromResult<List<Character>>(
                    [.. new[] { "Ada Crane", "Toby Finch" }.Select(n => new Character { Id = Guid.NewGuid(), Name = n, Aliases = [] })]);

            public override Task<IReadOnlyList<ChapterParagraph>> GetChapterParagraphsForAttributionAsync(
                ProjectFolderId f, Guid chapterId) => Task.FromResult<IReadOnlyList<ChapterParagraph>>([.. Chapter]);

            public override Task<ParagraphBatchContext?> GetParagraphBatchContextAsync(
                ProjectFolderId f, Guid c, IReadOnlyList<Guid> ids, int b, int a) =>
                Task.FromResult<ParagraphBatchContext?>(new ParagraphBatchContext(
                    [.. Chapter.Select(p => new BatchContextEntry(string.Join(" ", p.Items.Select(i => i.Text)), p.Items,
                        ids.ToList().IndexOf(p.ParagraphId) is >= 0 and var at ? at : null))], ids, []));
        }

        private sealed class NoCreate() : CharacterResolver(null!, null!);

        private readonly SequenceCompletionRunner _llm = new();
        private readonly List<string> _signals = [];

        /// <summary>Runs the paragraphs (all by default) over a chain of <paramref name="rungs"/> rungs of one style.</summary>
        private async Task<List<AttributionOutcome>> RunAsync(
            Book book, AttributionPromptStyle style, IEnumerable<int>? asked = null, int rungs = 1,
            ParagraphAsk ask = ParagraphAsk.Speakers, Func<QueuedParagraph, bool>? superseded = null, params int[] cuesOnly)
        {
            var settings = new LlmSettingsService(Factory, NullLogger<LlmSettingsService>.Instance);
            var entries = new List<AttributionChainEntry>();
            foreach (var name in new[] { First, Second }.Take(rungs))
            {
                var config = await settings.CreateConfigAsync(new LlmServerConfig { Name = name, BaseUrl = "http://llm", Model = name });
                entries.Add(new AttributionChainEntry(config.Id, Thinking: true, style));
            }
            if (entries.Count > 0)
            {
                await settings.SetActiveConfigAsync(entries[0].ConfigId);
                await settings.SetAttributionChainEntriesAsync(entries);
            }

            var prompts = new LlmPromptService(Factory, NullLogger<LlmPromptService>.Instance);
            var step = new ExchangeStep(
                new StyleRoutedChainStep(
                    new CharacterAttributionService(_llm, new AttributionRequestBuilder(prompts, book), NullLogger<CharacterAttributionService>.Instance),
                    new ChapterAttributionStep(_llm, book, new NoCreate(), NullLogger<ChapterAttributionStep>.Instance)),
                _llm, book, new NoCreate(), NullLogger<ExchangeStep>.Instance);
            var run = new AttributionRun(
                new AttributionEscalationChain(step, settings, new EventBroadcaster<LlmStreamEvent>(), NullLogger<AttributionEscalationChain>.Instance),
                new CueStep(_llm, book, prompts, NullLogger<CueStep>.Instance), book, settings);

            var queued = (asked ?? Enumerable.Range(0, book.Chapter.Count)).Select(k => new QueuedParagraph(
                Folder, book.Chapter[k].ParagraphId, $"{k}", ChapterId, Guid.NewGuid(), Guid.NewGuid(),
                Ask: cuesOnly.Contains(k) ? ParagraphAsk.ScriptCues : ask)).ToList();
            var outcomes = new List<AttributionOutcome>();
            var callbacks = new AttributionQueueCallbacks(
                chunk => _signals.Add("start " + string.Join(",", chunk.Select(c => c.Preview))), item => _signals.Add("defer " + item.Preview),
                superseded);
            await foreach (var (item, outcome) in run.RunAsync(queued, callbacks, TestContext.Current.CancellationToken))
            {
                outcomes.Add(outcome);
                if (outcome.Answer is { } answer)
                    book.Save(item, answer);
            }
            return outcomes;
        }

        /// <summary>A cue-only answer as the style writes it.</summary>
        private static string CueAnswer(AttributionPromptStyle style, string cue, string speaker = "Ada Crane") =>
            style == AttributionPromptStyle.Chapter ? $"{speaker} | {cue}" : $$"""{"cue": "{{cue}}"}""";

        private static string SpeakerAnswer(AttributionPromptStyle style, string speaker, string cue) =>
            style == AttributionPromptStyle.Chapter
                ? $"{speaker} | {cue}"
                : $$"""{ "reasoning": "r", "items": [ { "index": 0, "speaker": "{{speaker}}", "voice_instructions": "{{cue}}" } ] }""";

        private static bool IsCueOnly(LlmRunRequest request, AttributionPromptStyle style) =>
            style == AttributionPromptStyle.Chapter
                ? !request.Grammar!.Contains(RosterGrammar.UnknownAnswer)
                : request.Prompt.StartsWith("Passage:") && request.Prompt.Contains('⟦');

        [Theory]
        [MemberData(nameof(Styles))]
        public async Task A_line_whose_speaker_is_protected_is_asked_only_for_its_cue(AttributionPromptStyle style)
        {
            var book = new Book([Named("Mind the rope.")]);
            _llm.ForConfig(First, CueAnswer(style, "sharp, loud"));

            var outcome = Assert.Single(await RunAsync(book, style));

            var request = Assert.Single(_llm.Requests);
            Assert.True(IsCueOnly(request, style));
            Assert.True(request.DisableThinking);
            Assert.Equal(0, request.Overrides!.Temperature);
            Assert.Equal((AttributionStatus.Resolved, false), (outcome.Status, outcome.IsPartial));
            Assert.Equal("sharp, loud", book.Cue(0));
            Assert.Equal("Ada Crane", book.Item(0).Speaker);
        }

        [Theory]
        [MemberData(nameof(Styles))]
        public async Task A_direction_the_narrator_reads_before_the_line_is_shown_with_it(AttributionPromptStyle style)
        {
            var book = new Book([Narr("[Quite politely, rising.]"), Named("Mind the rope.")]);
            _llm.ForConfig(First, CueAnswer(style, "polite"));

            await RunAsync(book, style);

            var prompt = Assert.Single(_llm.Requests).Prompt;
            Assert.Contains(style == AttributionPromptStyle.Chapter
                ? "[0] [Quite politely, rising.] {Ada Crane} ⟦0.1⟧Mind the rope."
                : "NARRATOR: [Quite politely, rising.]\nAda Crane: ⟦Mind the rope.⟧\n", prompt);
            Assert.Equal("polite", book.Cue(0, 1));
        }

        [Fact]
        public async Task Full_and_Simple_share_one_cue_prompt()
        {
            async Task<LlmRunRequest> AskedAsync(AttributionPromptStyle style)
            {
                _llm.Requests.Clear();
                await RunAsync(new Book([Narr("The jetty creaked.")], [Named("Mind the rope.")], [Labelled("Q.", "Which?")]), style, [1]);
                return Assert.Single(_llm.Requests) with { Config = new LlmServerConfig() };
            }

            _llm.ForConfig(First, CueAnswer(AttributionPromptStyle.Full, "plain"));
            var (full, simple) = (await AskedAsync(AttributionPromptStyle.Full), await AskedAsync(AttributionPromptStyle.Simple));

            Assert.Equal(full.SystemPrompt, simple.SystemPrompt);
            Assert.Equal(full.Prompt, simple.Prompt);
            Assert.Equal(
                """
                Passage:
                NARRATOR: The jetty creaked.
                Ada Crane: ⟦Mind the rope.⟧
                (unknown): Which?

                How does Ada Crane say the line marked ⟦ ⟧?
                """.ReplaceLineEndings("\n"), full.Prompt);
        }

        [Theory]
        [MemberData(nameof(Styles))]
        public async Task An_exchange_is_worked_out_first_and_then_each_line_is_asked_for_its_cue(AttributionPromptStyle style)
        {
            var book = new Book(
                [Named("Proceed.")], [Labelled("Q.", "You keep the ferry, Ada Crane?")], [Labelled("A.", "I do, Toby Finch.")]);
            _llm.ForConfig(First, "Q = Toby Finch\nA = Ada Crane",
                CueAnswer(style, "stern"), CueAnswer(style, "curious", "Toby Finch"), CueAnswer(style, "plain"));

            var outcomes = await RunAsync(book, style);

            Assert.Equal([false, true, true, true], _llm.Requests.Select(r => IsCueOnly(r, style)));
            // The speakers are saved before any cue is asked, and each paragraph ends once.
            Assert.Equal([true, true, false, false, false], outcomes.Select(o => o.IsPartial));
            Assert.Equal(["Ada Crane", "Toby Finch", "Ada Crane"], Enumerable.Range(0, 3).Select(k => book.Item(k).Speaker));
            Assert.Equal(["stern", "curious", null], Enumerable.Range(0, 3).Select(k => book.Cue(k)));
            Assert.Equal(["start 1,2", "defer 1", "defer 2", "start 0", "start 1", "start 2"], _signals);
        }

        [Theory]
        [MemberData(nameof(Styles))]
        public async Task An_ordinary_line_is_asked_for_speaker_and_cue_together(AttributionPromptStyle style)
        {
            // The second has a speaker given by hand, which protects nothing.
            var book = new Book([Ordinary("“Mind the rope.”")], [Ordinary("“Which?”", "Ada Crane")]);
            _llm.ForConfig(First, SpeakerAnswer(style, "Toby Finch", "sharp"));

            var outcomes = await RunAsync(book, style);

            Assert.All(_llm.Requests, r => Assert.False(IsCueOnly(r, style)));
            Assert.Equal(2, _llm.Requests.Count);
            Assert.All(outcomes, o => Assert.False(o.IsPartial));
            Assert.Equal(["sharp", "sharp"], new[] { book.Cue(0), book.Cue(1) });
        }

        [Theory]
        [MemberData(nameof(Styles))]
        public async Task A_protected_cue_is_not_asked_for(AttributionPromptStyle style)
        {
            // Speaker and cue both protected: only context. A cue typed on an exchange line: its speaker is asked.
            var book = new Book(
                [Named("Proceed.") with { Cue = "firm", CueProtected = true }],
                [Labelled("Q.", "You keep the ferry, Ada Crane? asked Toby Finch") with { Cue = "firm", CueProtected = true }]);
            _llm.ForConfig(First, "Q = Toby Finch");

            var outcomes = await RunAsync(book, style);

            Assert.False(IsCueOnly(Assert.Single(_llm.Requests), style));
            Assert.Contains("Proceed.", _llm.Requests[0].Prompt);
            Assert.All(outcomes, o => Assert.Equal((AttributionStatus.Resolved, false), (o.Status, o.IsPartial)));
            Assert.Equal("Toby Finch", book.Item(1).Speaker);
            Assert.DoesNotContain(book.Item(0).ItemId, book.Cues);
        }

        [Theory]
        [MemberData(nameof(Styles))]
        public async Task A_paragraph_with_both_kinds_of_line_gets_both_questions(AttributionPromptStyle style)
        {
            var book = new Book([Ordinary("Who's there?"), Named("Mind the rope.")]);
            _llm.ForConfig(First, SpeakerAnswer(style, "Toby Finch", "wary"), CueAnswer(style, "sharp"));

            var outcomes = await RunAsync(book, style, rungs: 2);

            Assert.Equal([false, true], _llm.Requests.Select(r => IsCueOnly(r, style)));
            // The protected line is shown with its speaker, and what is said about it is not used.
            Assert.Contains(style == AttributionPromptStyle.Chapter ? "{Ada Crane} ⟦0.1⟧" : "\"speaker\": \"Ada Crane\"", _llm.Requests[0].Prompt);
            Assert.Equal([true, false], outcomes.Select(o => o.IsPartial));
            Assert.Equal(("Toby Finch", "wary"), (book.Item(0).Speaker, book.Cue(0)));
            Assert.Equal(("Ada Crane", "sharp"), (book.Item(0, 1).Speaker, book.Cue(0, 1)));
        }

        [Theory]
        [MemberData(nameof(Styles))]
        public async Task Cues_come_from_the_first_rung_even_when_a_later_one_named_the_speaker(AttributionPromptStyle style)
        {
            var book = new Book([Labelled("A.", "I do, said Ada Crane.")]);
            _llm.ForConfig(First, "A = Unknown", CueAnswer(style, "firm")).ForConfig(Second, "A = Ada Crane");

            await RunAsync(book, style, rungs: 2);

            Assert.Equal([First, Second, First], _llm.Configs.Select(c => c.Name));
            Assert.Equal("firm", book.Cue(0));
        }

        [Fact]
        public async Task A_label_nobody_could_be_named_for_gets_no_cue_question()
        {
            var book = new Book([Labelled("Q.", "Ada Crane?")], [Labelled("A.", "Yes.")]);
            _llm.ForConfig(First, "Q = Unknown\nA = Ada Crane", CueAnswer(AttributionPromptStyle.Full, "firm"));

            var outcomes = await RunAsync(book, AttributionPromptStyle.Full);

            Assert.Equal(2, _llm.Requests.Count);
            Assert.Equal([(AttributionStatus.Unknown, false), (AttributionStatus.Resolved, true), (AttributionStatus.Resolved, false)],
                outcomes.Select(o => (o.Status, o.IsPartial)));
        }

        // ── unusable answers ─────────────────────────────────────────────────────

        [Theory]
        [InlineData("not json")]
        [InlineData("""{"mood": "sad"}""")]
        [InlineData("""{"cue": "a cue that goes on well past the forty characters allowed"}""")]
        public async Task An_unusable_cue_is_asked_again_once_and_then_the_paragraph_fails(string answer)
        {
            var book = new Book([Named("Mind the rope.")]);
            _llm.ForConfig(First, answer);

            var outcome = Assert.Single(await RunAsync(book, AttributionPromptStyle.Full, rungs: 2));

            Assert.Equal([First, First], _llm.Configs.Select(c => c.Name));
            Assert.Equal([0, 0.7], _llm.Overrides.Select(o => o!.Temperature!.Value));
            Assert.Equal(AttributionStatus.Failed, outcome.Status);
            Assert.Null(outcome.Answer);
            Assert.Equal(("Ada Crane", "(not asked)"), (book.Item(0).Speaker, book.Cue(0)));
        }

        [Fact]
        public async Task A_usable_second_answer_is_taken()
        {
            var book = new Book([Named("Mind the rope.")]);
            _llm.ForConfig(First, "not json", CueAnswer(AttributionPromptStyle.Simple, "sharp"));

            var outcome = Assert.Single(await RunAsync(book, AttributionPromptStyle.Simple));

            Assert.Equal(AttributionStatus.Resolved, outcome.Status);
            Assert.Equal("sharp", book.Cue(0));
        }

        [Fact]
        public async Task The_chapter_styles_unusable_answer_is_asked_again_once_too()
        {
            var book = new Book([Named("Mind the rope.")]);
            _llm.FailFor(First, LlmRunOutcome.ParseFailed, "garbled");

            var outcome = Assert.Single(await RunAsync(book, AttributionPromptStyle.Chapter, rungs: 2));

            Assert.Equal([First, First], _llm.Configs.Select(c => c.Name));
            Assert.Equal((AttributionStatus.Failed, "garbled"), (outcome.Status, outcome.FailureReason));
        }

        [Fact]
        public async Task A_failed_cue_keeps_the_exchanges_speaker_and_the_paragraphs_other_cues()
        {
            var book = new Book([Labelled("A.", "I do, said Ada Crane."), Narr("[He rises.]"), Labelled("A.", "Always.")]);
            _llm.ForConfig(First, "A = Ada Crane", CueAnswer(AttributionPromptStyle.Full, "firm"), "not json");

            var outcomes = await RunAsync(book, AttributionPromptStyle.Full);

            Assert.Equal([(AttributionStatus.Resolved, true), (AttributionStatus.Resolved, true), (AttributionStatus.Failed, false)],
                outcomes.Select(o => (o.Status, o.IsPartial)));
            Assert.Equal(["Ada Crane", "Ada Crane"], [book.Item(0).Speaker, book.Item(0, 2).Speaker]);
            Assert.Equal(["firm", "(not asked)"], [book.Cue(0), book.Cue(0, 2)]);
        }

        [Theory]
        [InlineData(LlmRunOutcome.ServiceUnavailable, AttributionStatus.ServiceUnavailable)]
        [InlineData(LlmRunOutcome.ModelLoading, AttributionStatus.ModelLoading)]
        public async Task A_service_that_is_down_or_loading_ends_the_chapter_for_the_queue_to_retry(
            LlmRunOutcome run, AttributionStatus expected)
        {
            var book = new Book([Named("Mind the rope.")], [Named("The other one.")]);
            _llm.FailFor(First, run, "later");

            var outcomes = await RunAsync(book, AttributionPromptStyle.Full, rungs: 2);

            Assert.Single(_llm.Requests);
            Assert.All(outcomes, o => Assert.Equal((expected, false), (o.Status, o.IsPartial)));
            Assert.Equal(2, outcomes.Count);
        }

        [Fact]
        public async Task With_no_llm_every_paragraph_says_so()
        {
            var outcomes = await RunAsync(new Book([Named("Mind the rope.")], [Ordinary("“Which?”")]), AttributionPromptStyle.Full, rungs: 0);

            Assert.Equal([AttributionStatus.NoLlmConfigured, AttributionStatus.NoLlmConfigured], outcomes.Select(o => o.Status));
        }

        // ── paragraphs taken only for their cues ─────────────────────────────────

        [Fact]
        public async Task A_paragraph_taken_only_for_its_cues_keeps_its_speakers_and_is_asked_about_its_waiting_lines()
        {
            // A Q. line assigned by hand, one that has its cue, and an unlabelled line of an ordinary kind.
            var book = new Book([
                Labelled("Q.", "You keep the ferry?", "Toby Finch"),
                Labelled("Q.", "Since when?", "Toby Finch") with { CueAsked = true },
                Ordinary("Always.", "Ada Crane")]);
            _llm.ForConfig(First, CueAnswer(AttributionPromptStyle.Full, "curious"));

            await RunAsync(book, AttributionPromptStyle.Full, cuesOnly: [0]);

            Assert.True(IsCueOnly(Assert.Single(_llm.Requests), AttributionPromptStyle.Full));
            Assert.Equal(["curious", "(not asked)", "(not asked)"], [book.Cue(0), book.Cue(0, 1), book.Cue(0, 2)]);
            Assert.Equal("Toby Finch", book.Item(0).Speaker);
        }

        // ── a Delivery cue run ───────────────────────────────────────────────────

        [Theory]
        [InlineData(ParagraphAsk.WaitingCues, new[] { true, false, false, false })]
        [InlineData(ParagraphAsk.EveryCue, new[] { true, true, true, false })]
        public async Task A_cue_run_asks_only_how_lines_with_a_speaker_are_spoken(ParagraphAsk ask, bool[] asked)
        {
            // Waiting, answered "plain", with a cue, with a protected one; then nobody's, and the narrator's.
            var book = new Book([
                Ordinary("“Always.”", "Ada Crane"),
                Ordinary("“Since when?”", "Toby Finch") with { CueAsked = true },
                Ordinary("“Since ever.”", "Ada Crane") with { Cue = "dry" },
                Ordinary("“Oh.”", "Ada Crane") with { Cue = "wry", CueProtected = true },
                Ordinary("“Who?”"),
                Narr("said nobody.")]);
            _llm.ForConfig(First, CueAnswer(AttributionPromptStyle.Full, "firm"));

            var outcomes = await RunAsync(book, AttributionPromptStyle.Full, rungs: 2, ask: ask);

            Assert.All(_llm.Requests, r => Assert.True(IsCueOnly(r, AttributionPromptStyle.Full)));
            Assert.Equal(asked, Enumerable.Range(0, 4).Select(ii => book.Cue(0, ii) == "firm"));
            Assert.Equal(AttributionWire.Unknown, book.Item(0, 4).Speaker);
            Assert.Equal((AttributionStatus.Resolved, false), (Assert.Single(outcomes).Status, outcomes[0].IsPartial));
            // The answer carries the lines as they were asked about.
            Assert.Equal("dry", outcomes[0].Answer!.Asked![2].Cue);
        }

        [Fact]
        public async Task A_paragraph_attribution_took_over_is_asked_nothing_more()
        {
            var book = new Book(
                [Ordinary("“Always.”", "Ada Crane")],
                [Ordinary("“Never.”", "Ada Crane"), Ordinary("“Or once.”", "Ada Crane")],
                [Ordinary("“Now.”", "Ada Crane")]);
            _llm.ForConfig(First, CueAnswer(AttributionPromptStyle.Full, "firm"));

            // Taken over: the first before its turn, the second while its first line was being asked about.
            await RunAsync(book, AttributionPromptStyle.Full, ask: ParagraphAsk.WaitingCues,
                superseded: p => p.Preview == "0" || (p.Preview == "1" && _llm.Requests.Count > 0));

            Assert.Equal(2, _llm.Requests.Count);
            Assert.Contains("⟦“Never.”⟧", _llm.Requests[0].Prompt);
            Assert.Contains("⟦“Now.”⟧", _llm.Requests[1].Prompt);
            Assert.Equal(["start 1", "start 2"], _signals);
        }

        [Fact]
        public async Task A_line_assigned_by_hand_still_names_the_rest_of_its_exchange_when_it_waits_for_a_cue()
        {
            var book = new Book([Labelled("A.", "I do.", "Ada Crane")], [Labelled("A.", "Always.")]);
            _llm.ForConfig(First, CueAnswer(AttributionPromptStyle.Full, "firm"));

            // As an attribution run over a node queues them: the first only for its cue, the second for its speaker.
            await RunAsync(book, AttributionPromptStyle.Full, cuesOnly: [0]);

            Assert.All(_llm.Requests, r => Assert.True(IsCueOnly(r, AttributionPromptStyle.Full)));
            Assert.Equal(["Ada Crane", "Ada Crane"], [book.Item(0).Speaker, book.Item(1).Speaker]);
            Assert.Equal(["firm", "firm"], [book.Cue(0), book.Cue(1)]);
        }
    }
}
