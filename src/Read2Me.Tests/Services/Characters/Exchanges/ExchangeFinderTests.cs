using Read2Me.Services;
using Read2Me.Services.Characters.Exchanges;
using Read2Me.Services.Llm;
using Xunit;

namespace Read2Me.Tests.Services.Characters.Exchanges
{
    /// <summary>Finding exchanges: which paragraphs of a chapter one question about <c>Q.</c> and <c>A.</c> covers.</summary>
    public class ExchangeFinderTests
    {
        private static ChapterParagraph Line(string label, string text, string speaker = AttributionWire.Unknown) =>
            new(Guid.NewGuid(), [Item(text, speaker, label)]);

        private static ContextItem Item(string text, string speaker, string? label) =>
            new(Guid.NewGuid(), text, AttributionWire.Dialog, speaker, label);

        private static ContextItem NarrationItem(string text) =>
            new(Guid.NewGuid(), text, AttributionWire.Narration, AttributionWire.Narrator);

        private static ChapterParagraph Narration(string text) => new(Guid.NewGuid(), [NarrationItem(text)]);

        /// <summary>The exchanges as paragraph numbers.</summary>
        private static int[][] Find(params ChapterParagraph[] chapter) =>
            [.. ExchangeFinder.Find(chapter).Select(e => e.Paragraphs.ToArray())];

        [Fact]
        public void Narration_ends_an_exchange_and_the_same_labels_start_another() =>
            Assert.Equal([[1, 2], [4, 5]], Find(
                Narration("Ada Crane, sworn."), Line("Q.", "You keep the ferry?"), Line("A.", "I do."),
                Narration("Toby Finch, sworn."), Line("Q.", "Your name?"), Line("A.", "Toby, sir.")));

        [Fact]
        public void A_line_with_a_named_label_ends_an_exchange() =>
            Assert.Equal([[0], [2]], Find(
                Line("Q.", "You keep the ferry?"), Line("THE COURT.", "Speak up.", "The Court"), Line("A.", "I do.")));

        [Fact]
        public void Ordinary_dialog_ends_an_exchange() =>
            Assert.Equal([[0], [2]], Find(
                Line("Q.", "You keep the ferry?"),
                new ChapterParagraph(Guid.NewGuid(), [Item("“Hush!”", "Ada Crane", null)]),
                Line("A.", "I do.")));

        [Fact]
        public void A_pause_does_not_end_an_exchange() =>
            Assert.Equal([[0, 2]], Find(
                Line("Q.", "You keep the ferry?"), new ChapterParagraph(Guid.NewGuid(), []), Line("A.", "I do.")));

        [Theory]
        [InlineData("(By Mr. Smith) Were you there?")]
        [InlineData("[By Mr. Smith.] Were you there?")]
        [InlineData("(BY MR. SMITH) Were you there?")]
        [InlineData("(By the Court) Were you there?")]
        public void A_question_that_names_a_new_questioner_starts_a_new_exchange(string question) =>
            Assert.Equal([[0, 1], [2, 3]], Find(
                Line("Q.", "You keep the ferry?"), Line("A.", "I do."), Line("Q.", question), Line("A.", "I was.")));

        [Fact]
        public void The_new_questioner_may_stand_in_a_direction_of_its_own() =>
            Assert.Equal([[0, 1], [2]], Find(
                Line("Q.", "You keep the ferry?"), Line("A.", "I do."),
                new ChapterParagraph(Guid.NewGuid(),
                    [NarrationItem("(By Mr. Smith.)"), Item("Were you there?", AttributionWire.Unknown, "Q.")])));

        [Theory]
        [InlineData("Q.", "(By then it was dark?)")]
        [InlineData("Q.", "By Mr. Smith's boat?")]
        [InlineData("A.", "(By Mr. Smith's order.) I was.")]
        public void Other_openings_do_not_end_an_exchange(string label, string text) =>
            Assert.Equal([[0, 1, 2]], Find(
                Line("Q.", "You keep the ferry?"), Line("A.", "I do."), Line(label, text)));

        [Theory]
        [InlineData("Q.")]
        [InlineData("A:")]
        [InlineData("HE:")]
        [InlineData("She:")]
        [InlineData("_THEY._")]
        [InlineData("IT:")]
        [InlineData("HE (V.O.)")]
        public void Q_A_and_pronouns_are_not_names(string label) =>
            Assert.Equal([[0]], Find(Line(label, "Yes.")));

        [Theory]
        [InlineData("ALL.")]
        [InlineData("ALGERNON.")]
        [InlineData("B.")]
        public void Any_other_label_is_a_name(string label) => Assert.Empty(Find(Line(label, "Yes.")));

        [Fact]
        public void A_paragraph_merged_from_a_question_and_its_answer_stays_in_the_exchange() =>
            Assert.Equal([[0, 1]], Find(
                new ChapterParagraph(Guid.NewGuid(),
                    [Item("Where?", AttributionWire.Unknown, "Q."), Item("Here.", AttributionWire.Unknown, "A.")]),
                Line("Q.", "When?")));

        [Fact]
        public void A_paragraph_with_an_unlabelled_line_is_not_part_of_an_exchange() =>
            Assert.Empty(Find(new ChapterParagraph(Guid.NewGuid(),
                [Item("Where?", AttributionWire.Unknown, "Q."), Item("“Here.”", AttributionWire.Unknown, null)])));

        [Fact]
        public void A_line_the_user_gave_to_the_narrator_does_not_end_an_exchange() =>
            Assert.Equal([[0, 1, 2]], Find(
                Line("Q.", "You keep the ferry?"),
                new ChapterParagraph(Guid.NewGuid(), [NarrationItem("(No answer.)") with { ScriptLabel = "A." }]),
                Line("Q.", "Well?")));
    }
}
