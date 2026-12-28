using Read2Me.Data.Enums;

namespace Read2Me.Data.Entities
{
    public class Project
    {
        public Guid Id { get; set; }
        public string Title { get; set; } = string.Empty;
        public string BookTitle { get; set; } = string.Empty;
        public string Author { get; set; } = string.Empty;

        /// <summary>
        /// The source book file on disk, in the project folder: <c>source.epub</c>, <c>source.txt</c> or
        /// <c>source.fountain</c>. A
        /// project created before <see cref="OriginalFilename"/> existed keeps the uploaded name here.
        /// </summary>
        public string Filename { get; set; } = string.Empty;

        /// <summary>
        /// The name the book was uploaded under, or null where <see cref="Filename"/> still is that name.
        /// The client chose it, so it is for display only and never part of a path.
        /// </summary>
        public string? OriginalFilename { get; set; }

        /// <summary>The source book's name to show a person.</summary>
        public string DisplayFilename => OriginalFilename ?? Filename;

        public BookFileType Type { get; set; }
        public string? CoverImage { get; set; }
        public bool NarratorOnlyMode { get; set; }

        /// <summary>
        /// The Character who narrates this book, or null for the seed Narrator voice.
        /// Deliberately no EF relationship and no FK — a dangling link self-heals.
        /// Read it only through <see cref="NarratorIdentity.LoadAsync"/> (ADR-0004).
        /// </summary>
        public Guid? NarratorCharacterId { get; set; }

        /// <summary>What the last import found when it read a script, or null for an ordinary book.</summary>
        public ScriptFound? ScriptFound { get; set; }

        /// <summary>Import reads this book without looking for scripts, because the user said it isn't one.</summary>
        public bool ScriptDetectionOff { get; set; }
    }
}
