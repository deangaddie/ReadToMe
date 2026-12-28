namespace Read2Me.Core.Models
{
    public record BookContent(List<VolumeContent> Volumes);

    public record VolumeContent(string Title, List<PartContent> Parts);

    public record PartContent(string? Title, List<ChapterContent> Chapters);

    public record ChapterContent(string? Title, List<ParagraphContent> Paragraphs);

    public record ParagraphContent(string Text)
    {
        /// <summary>
        /// The paragraph's printed lines, when it has more than one and they are known: an EPUB paragraph
        /// broken by <c>&lt;br&gt;</c>, or lines of a text file that script detection joined.
        /// </summary>
        public IReadOnlyList<string>? Lines { get; init; }

        /// <summary>In a text file, where each line is a paragraph: no blank line stood before this one.</summary>
        public bool ContinuesPrevious { get; init; }

        /// <summary>
        /// The narrator reads all of it, quotes included. A Fountain file says so for its action and headings, where
        /// quotes are mostly signs and titles.
        /// </summary>
        public bool IsNarration { get; init; }

        /// <summary>What script detection found here, or null for a paragraph that isn't spoken under a label.</summary>
        public ScriptSpeech? Script { get; init; }

        /// <summary>A paragraph of these printed lines, joined by spaces.</summary>
        public static ParagraphContent FromLines(IReadOnlyList<string> lines) => new ParagraphContent("").WithLines(lines);

        /// <summary>This paragraph with these printed lines in place of its own.</summary>
        public ParagraphContent WithLines(IReadOnlyList<string> lines) =>
            this with { Text = string.Join(" ", lines), Lines = lines.Count > 1 ? lines : null };
    }

    /// <summary>One speech of a script section.</summary>
    /// <param name="Label">The Script label as printed: <c>ALGERNON.</c>, <c>Q.</c></param>
    /// <param name="Parts">The rest of the paragraph, in reading order.</param>
    public record ScriptSpeech(string Label, IReadOnlyList<ScriptPart> Parts);

    /// <param name="Text">As printed, a direction with its brackets.</param>
    public record ScriptPart(ScriptPartKind Kind, string Text);

    public enum ScriptPartKind
    {
        Spoken,

        /// <summary>A direction between the label and the first spoken word.</summary>
        OpeningDirection,

        /// <summary>A direction inside or after the speech.</summary>
        LaterDirection,
    }
}
