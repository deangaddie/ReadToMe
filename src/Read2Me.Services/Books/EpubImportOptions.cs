namespace Read2Me.Services.Books;

/// <summary>
/// The most an EPUB may hold to be read, bound from the <c>EpubImport</c> config section. A small
/// file can unzip to far more memory than its own size, so <see cref="GuardedEpub"/> refuses one
/// over a limit. Defaults apply when the section or a key is absent.
/// </summary>
public sealed class EpubImportOptions
{
    public const string SectionName = "EpubImport";

    /// <summary>Total unzipped size of every file in the EPUB, in MB of 1024 × 1024 bytes.</summary>
    public int MaxUnzippedMegabytes { get; set; } = 250;

    /// <summary>Number of files in the EPUB (ZIP entries).</summary>
    public int MaxEntries { get; set; } = 10_000;

    /// <summary>
    /// Characters of HTML in one chapter file. Separate from the total size because parsing
    /// tag-heavy HTML takes about 60 times its size in memory.
    /// </summary>
    public int MaxChapterCharacters { get; set; } = 10_000_000;
}
