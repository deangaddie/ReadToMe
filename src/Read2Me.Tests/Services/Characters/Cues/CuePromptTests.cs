using Read2Me.AppData.Entities;
using Read2Me.Core.Models;
using Read2Me.Services;
using Read2Me.Services.Characters;
using Read2Me.Services.Characters.Cues;
using Read2Me.Services.Llm;
using Xunit;

namespace Read2Me.Tests.Services.Characters.Cues
{
    /// <summary>
    /// How the cue-only question of the Full and Simple styles writes the lines around the one it asks
    /// about (#718).
    /// </summary>
    public class CuePromptTests
    {
        private static ContextItem Narr(string text) =>
            new(Guid.NewGuid(), text, AttributionWire.Narration, AttributionWire.Narrator);

        private static ContextItem Line(string text, string speaker, string? label = null) =>
            new(Guid.NewGuid(), text, AttributionWire.Dialog, speaker, label);

        private static string UserMessage(params ContextItem[] paragraphs)
        {
            IReadOnlyList<ChapterParagraph> chapter = [.. paragraphs.Select(i => new ChapterParagraph(Guid.NewGuid(), [i]))];
            var prompt = new CuePrompt("The Inquiry", "Test", chapter, before: 6, after: 4);
            var queued = new QueuedParagraph(
                new ProjectFolderId("the-inquiry"), chapter[1].ParagraphId, "", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
            return prompt.Request(1, 0, queued, new LlmServerConfig(), 0).Prompt;
        }

        [Fact]
        public void A_nearby_line_nobody_speaks_shows_its_Script_label()
        {
            var prompt = UserMessage(
                Line("Where were you when it sank?", AttributionWire.Unknown, "Q."),
                Line("Proceed.", "The Coroner", "THE CORONER."),
                Line("I was asleep.", AttributionWire.Unknown, "A."));

            Assert.Equal(
                """
                Passage:
                (unknown): Q. Where were you when it sank?
                The Coroner: ⟦Proceed.⟧
                (unknown): A. I was asleep.

                How does The Coroner say the line marked ⟦ ⟧?
                """.ReplaceLineEndings("\n"), prompt);
        }

        [Fact]
        public void Lines_with_a_speaker_or_without_a_label_that_is_not_a_name_show_just_their_text()
        {
            var prompt = UserMessage(
                Line("Where were you when it sank?", "Toby Finch", "Q."),
                Line("Proceed.", "The Coroner"),
                Line("I was asleep.", AttributionWire.Unknown),
                Line("Ask her again.", AttributionWire.Unknown, "TOBY."),
                Narr("She looked away."));

            Assert.Equal(
                """
                Passage:
                Toby Finch: Where were you when it sank?
                The Coroner: ⟦Proceed.⟧
                (unknown): I was asleep.
                (unknown): Ask her again.
                NARRATOR: She looked away.

                How does The Coroner say the line marked ⟦ ⟧?
                """.ReplaceLineEndings("\n"), prompt);
        }
    }
}
