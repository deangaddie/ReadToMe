namespace Read2Me.Data.Entities
{
    /// <summary>
    /// What an import found when it read a script (ADR 0020): fixed when the book was read in, so it does not
    /// follow later edits. Stored as JSON on <see cref="Project.ScriptFound"/>.
    /// </summary>
    /// <param name="Chapters">The chapters that hold a script, in book order. Never empty.</param>
    public sealed record ScriptFound(IReadOnlyList<ScriptChapter> Chapters);

    /// <summary>What an import found in one chapter.</summary>
    /// <param name="Id">The chapter's id when the book was read in. The chapter may be gone since.</param>
    /// <param name="PartTitle">The title of the chapter's part, or null when it has none.</param>
    /// <param name="Speeches">Paragraphs printed under a label.</param>
    /// <param name="Unattributed">Those of them whose words were left for attribution, as their label is not a name.</param>
    /// <param name="Cues">Directions that became delivery cues.</param>
    /// <param name="NarratedDirections">Directions of a speech that the narrator reads.</param>
    /// <param name="Labels">The labels, the most used first.</param>
    public sealed record ScriptChapter(
        Guid Id, string? Title, string? PartTitle, int Speeches, int Unattributed, int Cues, int NarratedDirections,
        IReadOnlyList<ScriptLabelCount> Labels);

    /// <param name="Label">The label as printed: <c>ALGERNON.</c></param>
    /// <param name="Count">Speeches under it.</param>
    /// <param name="Speaker">The name of the Character it gave them, or null when it is not a name (<c>Q.</c>).</param>
    public sealed record ScriptLabelCount(string Label, int Count, string? Speaker);
}
