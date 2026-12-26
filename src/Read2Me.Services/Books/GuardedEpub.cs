using System.Globalization;
using System.IO.Compression;
using VersOne.Epub;

namespace Read2Me.Services.Books;

/// <summary>
/// An EPUB loaded and parsed within the <see cref="EpubImportOptions"/> limits. The only way the app
/// reads one, so no import can skip a limit.
/// </summary>
/// <param name="Book">The whole book, as the EPUB library loads it.</param>
/// <param name="ChapterFiles">The files that hold book text, in reading order.</param>
internal sealed record GuardedEpub(
    EpubBook Book, IReadOnlyList<(EpubLocalTextContentFile File, ChapterHtml Html)> ChapterFiles)
{
    /// <exception cref="InvalidDataException">The EPUB is over a limit, or corrupt.</exception>
    internal static async Task<GuardedEpub> LoadAsync(string path, EpubImportOptions limits)
    {
        await using var file = File.OpenRead(path);
        RefuseOversizedArchive(file, limits);
        file.Position = 0;
        var book = await EpubReader.ReadBookAsync(file);

        var textFiles = EpubBookText.TextFiles(book);
        if (textFiles.Find(f => f.Content.Length > limits.MaxChapterCharacters) is { } tooLong)
            throw OverLimit($"has a chapter file, {tooLong.FilePath}, of more than {Number(limits.MaxChapterCharacters)} characters",
                nameof(EpubImportOptions.MaxChapterCharacters));

        return new GuardedEpub(book, [.. textFiles.Select(f => (f, ChapterHtml.Parse(f.Content)))]);
    }

    // The declared sizes are enough: .NET never reads an entry past the size it declares.
    private static void RefuseOversizedArchive(Stream file, EpubImportOptions limits)
    {
        using var zip = new ZipArchive(file, ZipArchiveMode.Read, leaveOpen: true);

        if (zip.Entries.Count > limits.MaxEntries)
            throw OverLimit($"holds more than {Number(limits.MaxEntries)} files", nameof(EpubImportOptions.MaxEntries));

        // Counts down rather than up: a ZIP64 entry can declare a size that would overflow a sum.
        var remaining = limits.MaxUnzippedMegabytes * 1024L * 1024L;
        foreach (var entry in zip.Entries)
        {
            if (entry.Length > remaining)
                throw OverLimit($"unzips to more than {Number(limits.MaxUnzippedMegabytes)} MB",
                    nameof(EpubImportOptions.MaxUnzippedMegabytes));
            remaining -= entry.Length;
        }
    }

    private static InvalidDataException OverLimit(string problem, string setting) =>
        new($"This EPUB {problem}, the most allowed. To raise the limit, change {EpubImportOptions.SectionName}:{setting} in appsettings.Local.json and restart the app.");

    private static string Number(int value) => value.ToString("N0", CultureInfo.InvariantCulture);
}
