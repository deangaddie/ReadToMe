using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Read2Me.Core.Models;
using Read2Me.Data.Enums;
using Read2Me.Services.Books;

namespace Read2Me.Services
{
    /// <summary>What reading a project's source file produced, before anything is written.</summary>
    public sealed record BookReadResult(BookContent Content, byte[]? CoverImage);

    /// <summary>
    /// Reads a project's source file into Book content. It writes nothing: the content it returns is
    /// staged into the Book by the one import mutation that replaces it (ADR 0007), so the file read
    /// — the slow, failure-prone half — happens outside any transaction or write lock.
    /// </summary>
    public class BookReadingService(
        ProjectDbSession session,
        EpubFileReader epubReader,
        TextFileReader textReader,
        ILogger<BookReadingService> logger)
    {
        /// <param name="detectScripts">Whether to look for scripts, or null to follow the project's setting. A Fountain
        /// file needs no looking.</param>
        /// <exception cref="InvalidOperationException">A Fountain file was asked to be read as an ordinary book.</exception>
        public async Task<BookReadResult> ReadBookAsync(
            string folderName, bool? detectScripts = null, CancellationToken cancellationToken = default)
        {
            logger.LogInformation("Starting book read for project '{Folder}'", folderName);

            var (path, type, detects) = await ResolveBookFileAsync(folderName, cancellationToken);

            // Only an epub carries a cover image; a text file is text.
            var read = type switch
            {
                BookFileType.Epub => ToResult(await epubReader.ReadAsync(path, cancellationToken)),
                BookFileType.Text => new BookReadResult(await textReader.ReadAsync(path, cancellationToken), null),
                BookFileType.Fountain when detectScripts is false => throw new InvalidOperationException(
                    "A Fountain file is always read as a script. To read it as an ordinary book, make a project from a .txt copy."),
                BookFileType.Fountain => new BookReadResult(FountainReader.Read(
                    await File.ReadAllTextAsync(path, cancellationToken), Path.GetFileNameWithoutExtension(path)), null),
                _ => throw new NotSupportedException($"Unsupported file type: {type}")
            };

            logger.LogInformation("Book read complete for project '{Folder}'", folderName);
            if (type is BookFileType.Fountain || !(detectScripts ?? detects)) return read;
            return read with
            {
                // An EPUB has a contents list. A text file has only its act headings to go by.
                Content = type is BookFileType.Text
                    ? ScriptDetector.DetectInTextFile(read.Content)
                    : ScriptDetector.Detect(read.Content),
            };
        }

        /// <summary>
        /// Splits the source file by hand-chosen rules instead of its own structure. A rule is never checked
        /// against a speech: with the prefix "Part", <c>PARTRIDGE.</c> starts nothing. Scripts are looked for
        /// unless the project's setting says not to.
        /// </summary>
        public async Task<BookContent> ReadBookManuallyAsync(
            string folderName, ManualReadOptions options, CancellationToken cancellationToken = default)
        {
            logger.LogInformation("Splitting the book of '{Folder}' by rules", folderName);

            var (path, type, detects) = await ResolveBookFileAsync(folderName, cancellationToken);

            if (type is BookFileType.Fountain)
                return FountainReader.Read(await File.ReadAllTextAsync(path, cancellationToken), options);

            // Over the whole file: a rule could leave a short scene with too few speeches to be found.
            if (type != BookFileType.Epub)
            {
                var found = await textReader.ReadParagraphsAsync(path, cancellationToken);
                if (detects) found = ScriptDetector.Detect(found);
                return ManualBookReader.Read(ManualBookReader.SeparateHeadings(found, options), options);
            }

            var files = await epubReader.ReadFilesAsync(path);
            if (!detects) return ManualBookReader.Read([.. files.SelectMany(f => f)], options);

            var speeches = files.SelectMany(ScriptDetector.SpeechParagraphs)
                .ToHashSet<ParagraphContent>(ReferenceEqualityComparer.Instance);
            var split = ManualBookReader.Read([.. files.SelectMany(f => f)], options, speeches.Contains);
            return ScriptDetector.Detect(split);
        }

        private static BookReadResult ToResult(EpubReadResult epub) => new(epub.Content, epub.CoverImage);

        /// <summary>
        /// The project's source file and whether to look for scripts in it, or the expected failure that says why there is not one.
        /// </summary>
        /// <exception cref="InvalidOperationException">The folder holds no project record.</exception>
        /// <exception cref="FileNotFoundException">The project names a file that is not there.</exception>
        private async Task<(string Path, BookFileType Type, bool DetectsScripts)> ResolveBookFileAsync(
            string folderName, CancellationToken cancellationToken)
        {
            var db = await session.OpenAsync(folderName);

            var project = await db.Projects.AsNoTracking().SingleOrDefaultAsync(cancellationToken)
                ?? throw new InvalidOperationException($"No project record found in '{folderName}'.");

            var folderPath = session.FileSystem.GetProjectFolderPath(folderName);
            var bookFilePath = Path.Combine(folderPath, project.Filename);
            if (!session.FileSystem.FileExists(bookFilePath))
                throw new FileNotFoundException($"Book file not found: {bookFilePath}");

            return (bookFilePath, project.Type, !project.ScriptDetectionOff);
        }
    }
}
