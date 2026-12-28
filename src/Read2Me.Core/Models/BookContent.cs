namespace Read2Me.Core.Models
{
    public record BookContent(List<VolumeContent> Volumes);

    public record VolumeContent(string Title, List<PartContent> Parts);

    public record PartContent(string? Title, List<ChapterContent> Chapters);

    public record ChapterContent(string? Title, List<ParagraphContent> Paragraphs);

    public record ParagraphContent(string Text)
    {
        // PROTOTYPE (#674): the evidence readers must keep, and what script detection found.
        public IReadOnlyList<string>? Lines { get; init; }
        public bool BlankBefore { get; init; }
        public ScriptLine? Script { get; init; }
    }

    public record ScriptLine(string Label, string? Speaker, IReadOnlyList<ScriptPart> Parts);

    public record ScriptPart(string Text, bool IsDirection, string? Cue = null);
}
