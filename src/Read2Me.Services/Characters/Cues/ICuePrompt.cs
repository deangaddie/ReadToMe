using Read2Me.AppData.Entities;
using Read2Me.Services.Characters.ChapterPass;
using Read2Me.Services.Llm;

namespace Read2Me.Services.Characters.Cues
{
    /// <summary>
    /// How one prompt style asks for the delivery cue of a chapter's lines. <c>k</c> is a paragraph's
    /// index in the chapter snapshot and <c>ii</c> an item's index in its paragraph.
    /// </summary>
    internal interface ICuePrompt
    {
        LlmRunRequest Request(int k, int ii, QueuedParagraph item, LlmServerConfig config, double temperature);

        /// <summary>Reads the answer: the cue, or null for "plain".</summary>
        TryParse<string> Parser { get; }

        /// <summary>Whether the request about this line is over the budget.</summary>
        bool NeedsTrim(int k, int ii);

        /// <summary>Shows less text around paragraph <paramref name="k"/>. False when nothing is left to drop.</summary>
        bool Trim(int k);
    }

    /// <summary>
    /// The Chapter style: the chapter pass's own voice-only call, with every stored speaker shown and
    /// the grammar fixing the line's name.
    /// </summary>
    internal sealed class ChapterCuePrompt(ChapterPassPrompt prompt, IReadOnlyList<ChapterParagraph> chapter) : ICuePrompt
    {
        public LlmRunRequest Request(int k, int ii, QueuedParagraph item, LlmServerConfig config, double temperature) =>
            ChapterAttributionStep.VoiceOnlyRequest(prompt, k, ii, chapter[k].Items[ii].Speaker, item, config, temperature);

        public TryParse<string> Parser { get; } = (string raw, out string? cue, out string? error) =>
        {
            cue = RosterGrammar.ParseDelivery(raw);
            error = RosterGrammar.HasBar(raw) ? null : "Could not read a delivery cue in the answer.";
            return error is null;
        };

        public bool NeedsTrim(int k, int ii) => prompt.NeedsTrim(k, ii);

        public bool Trim(int k) => prompt.Trim(k);
    }
}
