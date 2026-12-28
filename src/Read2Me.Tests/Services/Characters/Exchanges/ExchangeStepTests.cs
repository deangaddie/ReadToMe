using Microsoft.Extensions.Logging.Abstractions;
using Read2Me.AppData.Entities;
using Read2Me.Core.Models;
using Read2Me.Data;
using Read2Me.Data.Entities;
using Read2Me.Services;
using Read2Me.Services.Characters;
using Read2Me.Services.Characters.ChapterPass;
using Read2Me.Services.Characters.Exchanges;
using Read2Me.Services.Llm;
using Read2Me.Tests.Fakes;
using Xunit;

namespace Read2Me.Tests.Services.Characters.Exchanges
{
    /// <summary>
    /// The exchange step in front of a rung's own step: one question per exchange, the name check, new
    /// Characters, speakers already known, and what is left to the step behind it.
    /// </summary>
    public class ExchangeStepTests
    {
        private static readonly ProjectFolderId Folder = new("the-ferry-inquiry");
        private static readonly Guid ChapterId = Guid.NewGuid();
        private static readonly LlmServerConfig Config = new() { Name = "gemma", Model = "gemma-12b", MaxTokens = 8192 };

        private static readonly ChapterParagraph Opening =
            Narration("Ada Crane, who kept the ferry, was called. Mr. Pell put the questions.");

        private static ChapterParagraph Narration(string text) =>
            new(Guid.NewGuid(), [new(Guid.NewGuid(), text, AttributionWire.Narration, AttributionWire.Narrator)]);

        private static ChapterParagraph Line(string label, string text, string speaker = AttributionWire.Unknown) =>
            new(Guid.NewGuid(), [new(Guid.NewGuid(), text, AttributionWire.Dialog, speaker, label)]);

        /// <summary>A line under a label that is a name, as import will store it: assigned and protected.</summary>
        private static ChapterParagraph Named(string label, string speaker, string text) =>
            new(Guid.NewGuid(), [new(Guid.NewGuid(), text, AttributionWire.Dialog, speaker, label, SpeakerProtected: true)]);

        private sealed class Reader(IReadOnlyList<ChapterParagraph> chapter, string[] cast) : ProjectReaderFakeBase
        {
            public List<Character> Characters { get; } =
            [
                new() { Id = ProjectDbContext.NarratorId, Name = ProjectDbContext.NarratorName, IsNarrator = true },
                .. cast.Select(n => new Character { Id = Guid.NewGuid(), Name = n }),
            ];

            public override Task<Project?> GetProjectAsync(ProjectFolderId f) =>
                Task.FromResult<Project?>(new Project { BookTitle = "The Ferry Inquiry", Author = "Test" });

            public override Task<List<Character>> GetCharactersWithAliasesAsync(ProjectFolderId f) =>
                Task.FromResult(Characters.ToList());

            public override Task<IReadOnlyList<ChapterParagraph>> GetChapterParagraphsForAttributionAsync(
                ProjectFolderId f, Guid chapterId) => Task.FromResult(chapter);
        }

        private sealed class Resolver(List<string> created) : CharacterResolver(null!, null!)
        {
            public override Task<Guid> ResolveOrCreateAsync(ProjectFolderId folder, string name, CancellationToken ct)
            {
                created.Add(name);
                return Task.FromResult(Guid.NewGuid());
            }
        }

        /// <summary>The step behind: records what it is given and answers nothing useful.</summary>
        private sealed class Behind : IChainStep
        {
            public List<Guid> Given { get; } = [];

            public async IAsyncEnumerable<(QueuedParagraph Item, StepOutcome Step)> RunAsync(
                IReadOnlyList<QueuedParagraph> items, ChainStepOptions opts, AttributionQueueCallbacks? callbacks,
                [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
            {
                await Task.CompletedTask;
                Given.AddRange(items.Select(i => i.ParagraphId));
                foreach (var item in items)
                    yield return (item, new StepOutcome(
                        new AttributionOutcome(AttributionStatus.Unknown, null, "behind"), EscalationTrigger.Unknown));
            }
        }

        /// <summary>One run over a chapter: what was asked, created and passed on, and each line's answer.</summary>
        private sealed class Run
        {
            public required IReadOnlyList<ChapterParagraph> Chapter { get; init; }
            public SequenceCompletionRunner Llm { get; } = new();
            public List<string> Created { get; } = [];
            public Behind Behind { get; } = new();
            public List<IReadOnlyList<QueuedParagraph>> Chunks { get; } = [];
            public Dictionary<Guid, StepOutcome> Outcomes { get; } = [];

            /// <summary>Speaker per paragraph number, for the paragraphs that came back with an answer.</summary>
            public Dictionary<int, string> Speakers => Outcomes
                .Where(o => o.Value.Outcome.Answer is not null)
                .ToDictionary(
                    o => Chapter.Select(p => p.ParagraphId).ToList().IndexOf(o.Key),
                    o => string.Join(",", o.Value.Outcome.Answer!.Items.Select(i => i.Speaker)));
        }

        private static async Task<Run> RunAsync(
            IReadOnlyList<ChapterParagraph> chapter, IEnumerable<int> asked, Action<SequenceCompletionRunner> llm,
            string[]? cast = null, ChainStepOptions? opts = null)
        {
            var run = new Run { Chapter = chapter };
            llm(run.Llm);
            IChainStep step = new ExchangeStep(
                run.Behind, run.Llm, new Reader(chapter, cast ?? ["Mr. Pell", "Ada Crane"]), new Resolver(run.Created),
                NullLogger<ExchangeStep>.Instance);
            var items = asked.Select(k => new QueuedParagraph(
                Folder, chapter[k].ParagraphId, "", ChapterId, Guid.NewGuid(), Guid.NewGuid())).ToList();
            await foreach (var (item, outcome) in step.RunAsync(
                items, opts ?? new ChainStepOptions(Config, IsFinal: false, SelfConsistency: false),
                new AttributionQueueCallbacks(ChunkStarted: run.Chunks.Add), CancellationToken.None))
                run.Outcomes.Add(item.ParagraphId, outcome);
            return run;
        }

        private static Task<Run> RunAsync(
            IReadOnlyList<ChapterParagraph> chapter, IEnumerable<int> asked, params string[] answers) =>
            RunAsync(chapter, asked, llm => llm.ForConfig("gemma", answers));

        [Fact]
        public async Task One_question_names_every_line_of_an_exchange()
        {
            var run = await RunAsync(
                [Opening, Line("Q.", "You keep the ferry?"), Line("A.", "I do."), Line("Q.", "Since when?"), Line("A.", "Always.")],
                [1, 2, 3, 4], "Q = Mr. Pell\nA = Ada Crane");

            var request = Assert.Single(run.Llm.Requests);
            Assert.Equal(
                """
                Passage:
                [0] Ada Crane, who kept the ferry, was called. Mr. Pell put the questions.
                [1] Q. You keep the ferry?
                [2] A. I do.
                [3] Q. Since when?
                [4] A. Always.

                In the run of lines from [1] to [4], who is "Q." and who is "A."? Answer one line per label, as Label = Name.
                """.ReplaceLineEndings("\n"), request.Prompt);
            Assert.StartsWith("You identify who speaks in a transcript or script inside the book \"The Ferry Inquiry\"", request.SystemPrompt);
            Assert.Contains("- Mr. Pell\n- Ada Crane\nUnknown: not identified", request.SystemPrompt);
            Assert.StartsWith("root ::= \"Q = \" name \"\\n\" \"A = \" name\n", request.Grammar);
            Assert.True(request.DisableThinking);
            Assert.Equal(0, request.Overrides!.Temperature);

            Assert.Equal(new() { [1] = "Mr. Pell", [2] = "Ada Crane", [3] = "Mr. Pell", [4] = "Ada Crane" }, run.Speakers);
            Assert.All(run.Outcomes.Values, o =>
            {
                Assert.Equal((AttributionStatus.Resolved, EscalationTrigger.None), (o.Outcome.Status, o.Trigger));
                Assert.True(o.Outcome.Answer!.SpeakersOnly);
            });
            Assert.Equal(4, Assert.Single(run.Chunks).Count);
            Assert.Empty(run.Behind.Given);
            Assert.Empty(run.Created);
        }

        [Fact]
        public async Task The_same_label_is_another_person_in_the_next_exchange_which_sees_the_first_ones_speakers()
        {
            var run = await RunAsync(
                [Opening, Line("Q.", "You keep the ferry?"), Line("A.", "I do."),
                    Narration("Toby Finch took the stand."), Line("Q.", "Your name?"), Line("A.", "Toby, sir.")],
                [1, 2, 4, 5], "Q = Mr. Pell\nA = Ada Crane", "Q = Mr. Pell\nA = Toby Finch");

            Assert.Equal(2, run.Llm.Requests.Count);
            Assert.Contains("[1] {Mr. Pell} Q. You keep the ferry?\n[2] {Ada Crane} A. I do.\n", run.Llm.Requests[1].Prompt);
            Assert.Equal("Ada Crane", run.Speakers[2]);
            Assert.Equal("Toby Finch", run.Speakers[5]);
            Assert.Equal(["Toby Finch"], run.Created);
        }

        [Fact]
        public async Task Only_the_first_twelve_lines_of_an_exchange_are_shown()
        {
            var chapter = new List<ChapterParagraph> { Opening };
            for (var i = 1; i <= 20; i++)
                chapter.Add(Line(i % 2 == 1 ? "Q." : "A.", $"Line {i}."));

            var run = await RunAsync(chapter, Enumerable.Range(1, 20), "Q = Mr. Pell\nA = Ada Crane");

            var prompt = Assert.Single(run.Llm.Requests).Prompt;
            Assert.Contains("[12] A. Line 12.\n\nIn the run of lines from [1] to [20]", prompt);
            Assert.Equal(20, run.Speakers.Count);
        }

        [Fact]
        public async Task A_script_line_reads_as_printed_with_its_label_before_the_directions()
        {
            var question = new ChapterParagraph(Guid.NewGuid(),
            [
                new(Guid.NewGuid(), "(Holding up a collar.)", AttributionWire.Narration, AttributionWire.Narrator),
                new(Guid.NewGuid(), "Was the goat", AttributionWire.Dialog, AttributionWire.Unknown, "Q."),
                new(Guid.NewGuid(), "[pointing]", AttributionWire.Narration, AttributionWire.Narrator),
                new(Guid.NewGuid(), "wearing this?", AttributionWire.Dialog, AttributionWire.Unknown, "Q."),
            ]);
            var run = await RunAsync(
                [Opening, Named("THE COURT.", "The Court", "Silence."), question], [2], "Q = Mr. Pell");

            Assert.Contains(
                "[1] {The Court} Silence.\n[2] Q. (Holding up a collar.) Was the goat [pointing] wearing this?\n",
                Assert.Single(run.Llm.Requests).Prompt);
            Assert.Equal("Mr. Pell,Mr. Pell", run.Speakers[2]);
        }

        // ── the name check, and new people ───────────────────────────────────────

        [Fact]
        public async Task A_name_whose_last_word_the_text_does_not_show_is_unknown()
        {
            var run = await RunAsync(
                [Opening, Line("Q.", "You keep the ferry?"), Line("A.", "I do.")], [1, 2],
                llm => llm.ForConfig("gemma", "Q = Mr. Pell\nA = Toby Finch"), cast: ["Mr. Pell", "Toby Finch"]);

            Assert.Equal(new() { [1] = "Mr. Pell", [2] = AttributionWire.Unknown }, run.Speakers);
            var unknown = run.Outcomes[run.Chapter[2].ParagraphId];
            Assert.Equal((AttributionStatus.Unknown, EscalationTrigger.Unknown), (unknown.Outcome.Status, unknown.Trigger));
        }

        [Theory]
        [InlineData("Mrs. Crane", "Mrs. Crane")]    // the first name may be missing from the text
        [InlineData("Mrs. Cran", null)]             // part of a word is not the word
        [InlineData("A", null)]                     // the label itself
        [InlineData("Narrator", null)]
        [InlineData("Unknown", null)]
        [InlineData("ADA CRANE", "Ada Crane")]      // the Character's own spelling
        public async Task An_answer_counts_only_as_a_name_the_text_shows(string answer, string? speaker)
        {
            var run = await RunAsync(
                [Opening, Line("A.", "I keep the ferry.")], [1], $"A = {answer}");

            Assert.Equal(speaker ?? AttributionWire.Unknown, run.Speakers[1]);
        }

        [Fact]
        public async Task The_name_check_looks_only_at_what_was_shown()
        {
            var chapter = new List<ChapterParagraph> { Opening };
            for (var i = 1; i <= 13; i++)
                chapter.Add(Line("A.", i == 13 ? "Ask Toby Finch." : "Yes."));

            var run = await RunAsync(chapter, Enumerable.Range(1, 13), "A = Toby Finch");

            Assert.All(run.Speakers.Values, s => Assert.Equal(AttributionWire.Unknown, s));
        }

        [Fact]
        public async Task A_new_name_printed_in_capitals_becomes_a_Character_with_normal_case()
        {
            var run = await RunAsync(
                [Narration("PATRICK O'BRIEN, sworn. By Mr. Pell:"), Line("Q.", "Your trade?"), Line("A.", "Cooper.")],
                [1, 2], "Q = Mr. Pell\nA = PATRICK O'BRIEN");

            Assert.Equal(["Patrick O'Brien"], run.Created);
            Assert.Equal("Patrick O'Brien", run.Speakers[2]);
        }

        // ── speakers already known ───────────────────────────────────────────────

        [Fact]
        public async Task One_line_assigned_by_hand_fills_the_others_without_a_question()
        {
            var run = await RunAsync(
                [Opening, Line("Q.", "One?", "Mr. Pell"), Line("A.", "Two.", "Ada Crane"), Line("Q.", "Three?"), Line("A.", "Four.")],
                [3, 4]);

            Assert.Empty(run.Llm.Requests);
            // Only the run's lines are answered for, so nothing else can be written.
            Assert.Equal(new() { [3] = "Mr. Pell", [4] = "Ada Crane" }, run.Speakers);
        }

        [Fact]
        public async Task Two_speakers_for_one_label_make_the_model_decide_that_label()
        {
            var run = await RunAsync(
                [Opening, Line("Q.", "One?", "Mr. Pell"), Line("A.", "Two.", "Ada Crane"), Line("A.", "Three.", "Mr. Pell"),
                    Line("Q.", "Four?"), Line("A.", "Five.")],
                [4, 5], "A = Ada Crane");

            var prompt = Assert.Single(run.Llm.Requests).Prompt;
            Assert.Contains("[4] {Mr. Pell} Q. Four?\n[5] A. Five.", prompt);
            Assert.Contains("who is \"A.\"? Answer", prompt);
            Assert.Equal(new() { [4] = "Mr. Pell", [5] = "Ada Crane" }, run.Speakers);
        }

        [Fact]
        public async Task A_rerun_hides_the_selected_lines_old_speakers_and_replaces_them()
        {
            var run = await RunAsync(
                [Opening, Named("THE COURT.", "The Court", "Proceed."), Line("Q.", "One?", "Ada Crane"), Line("A.", "Two.", "Mr. Pell")],
                [1, 2, 3], "Q = Mr. Pell\nA = Ada Crane");

            var prompt = Assert.Single(run.Llm.Requests).Prompt;
            Assert.Contains("[1] {The Court} Proceed.\n[2] Q. One?\n[3] A. Two.", prompt);
            Assert.Equal(new() { [2] = "Mr. Pell", [3] = "Ada Crane" }, run.Speakers);
            Assert.Equal([run.Chapter[1].ParagraphId], run.Behind.Given);
        }

        // ── the rest of the chapter, and failures ────────────────────────────────

        [Fact]
        public async Task A_chapter_without_such_lines_goes_on_as_it_is()
        {
            var run = await RunAsync(
                [Opening, Line("PELL.", "Well?"), new ChapterParagraph(Guid.NewGuid(),
                    [new(Guid.NewGuid(), "“Quite.”", AttributionWire.Dialog, AttributionWire.Unknown)])],
                [1, 2]);

            Assert.Empty(run.Llm.Requests);
            Assert.Equal([run.Chapter[1].ParagraphId, run.Chapter[2].ParagraphId], run.Behind.Given);
        }

        [Fact]
        public async Task An_exchange_outside_the_run_is_not_asked_about()
        {
            var run = await RunAsync(
                [Line("Q.", "One?"), new ChapterParagraph(Guid.NewGuid(),
                    [new(Guid.NewGuid(), "“Quite.”", AttributionWire.Dialog, AttributionWire.Unknown)])],
                [1]);

            Assert.Empty(run.Llm.Requests);
            Assert.Equal([run.Chapter[1].ParagraphId], run.Behind.Given);
        }

        [Fact]
        public async Task An_unreadable_answer_fails_its_own_exchange_only()
        {
            var run = await RunAsync(
                [Opening, Line("Q.", "One?"), Narration("A pause."), Line("Q.", "Two?")],
                [1, 3], "I cannot say.", "Q = Mr. Pell");

            Assert.Equal(EscalationTrigger.ParseFailure, run.Outcomes[run.Chapter[1].ParagraphId].Trigger);
            Assert.Equal("Mr. Pell", run.Speakers[3]);
        }

        [Fact]
        public async Task The_retry_of_an_unreadable_answer_is_off_greedy()
        {
            var opts = new ChainStepOptions(Config, IsFinal: false, SelfConsistency: false).Resampled();
            var run = await RunAsync(
                [Opening, Line("Q.", "One?")], [1], llm => llm.ForConfig("gemma", "Q = Mr. Pell"), opts: opts);

            Assert.Equal(0.7, Assert.Single(run.Llm.Requests).Overrides!.Temperature);
        }

        [Theory]
        [InlineData(LlmRunOutcome.ModelLoading, AttributionStatus.ModelLoading)]
        [InlineData(LlmRunOutcome.ServiceUnavailable, AttributionStatus.ServiceUnavailable)]
        [InlineData(LlmRunOutcome.Failed, AttributionStatus.Failed)]
        public async Task A_service_that_does_not_answer_stops_the_chapter(LlmRunOutcome outcome, AttributionStatus status)
        {
            var run = await RunAsync(
                [Opening, Line("Q.", "One?", "Mr. Pell"), Line("Q.", "Two?"), Line("A.", "Three."),
                    Narration("A pause."), Line("Q.", "Four?"), Named("THE COURT.", "The Court", "Enough.")],
                [2, 3, 5, 6], llm => llm.FailFor("gemma", outcome, "down"));

            Assert.Single(run.Llm.Requests);
            Assert.Equal("Mr. Pell", run.Speakers[2]); // known without the service
            Assert.All(new[] { 3, 5, 6 }, k => Assert.Equal(
                (status, "down"),
                (run.Outcomes[run.Chapter[k].ParagraphId].Outcome.Status, run.Outcomes[run.Chapter[k].ParagraphId].Outcome.FailureReason)));
            Assert.Empty(run.Behind.Given);
        }

        // ── the prompt budget ────────────────────────────────────────────────────

        [Fact]
        public async Task A_long_chapter_is_trimmed_from_the_front()
        {
            var chapter = Enumerable.Range(0, 100).Select(i => Narration($"N{i} {new string('x', 600)}"))
                .Append(Opening).Append(Line("A.", "I do.")).ToList();

            var run = await RunAsync(chapter, [101], "A = Ada Crane");

            var request = Assert.Single(run.Llm.Requests);
            Assert.InRange(request.SystemPrompt!.Length + request.Prompt.Length, 1, ChapterPassBudget.MaxPromptChars);
            Assert.StartsWith("Passage:\n[51] N51 ", request.Prompt);
            Assert.Equal("Ada Crane", run.Speakers[101]);
        }

        [Fact]
        public async Task A_context_overflow_trims_once_more_and_asks_again()
        {
            var run = await RunAsync(
                [Narration("Before."), Opening, Line("A.", "I do.")], [2],
                llm => llm.FailFor("gemma", LlmRunOutcome.Failed, "the request exceeds the available context size")
                    .ForConfig("gemma", "A = Ada Crane"));

            Assert.Equal(2, run.Llm.Requests.Count);
            Assert.StartsWith("Passage:\n[1] ", run.Llm.Requests[1].Prompt);
            Assert.Equal("Ada Crane", run.Speakers[2]);
        }
    }
}
