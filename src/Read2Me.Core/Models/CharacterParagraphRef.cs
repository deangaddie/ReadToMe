namespace Read2Me.Core.Models;

/// <param name="CuesOnly">
/// Every line has a speaker already, and the paragraph was taken only because one waits for a delivery cue.
/// </param>
public readonly record struct CharacterParagraphRef(
    Guid ParagraphId, Guid ChapterId, Guid PartId, Guid VolumeId, bool CuesOnly = false);
