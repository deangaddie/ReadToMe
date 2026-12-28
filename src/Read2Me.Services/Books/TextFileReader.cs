using Microsoft.Extensions.Logging;
using Read2Me.Core.Models;

namespace Read2Me.Services.Books
{
    public class TextFileReader(ILogger<TextFileReader> logger)
    {
        public async Task<BookContent> ReadAsync(string filePath, CancellationToken cancellationToken = default)
        {
            logger.LogInformation("Reading text file: {Path}", filePath);

            var paragraphs = await ReadParagraphsAsync(filePath, cancellationToken);

            var chapterTitle = Path.GetFileNameWithoutExtension(filePath);
            logger.LogInformation("Text file parsed: {Count} paragraph(s)", paragraphs.Count);

            return new BookContent([
                new VolumeContent("Volume 1", [
                    new PartContent(null, [
                        new ChapterContent(chapterTitle, paragraphs)
                    ])
                ])
            ]);
        }

        /// <summary>One paragraph per line that isn't blank. Each remembers whether a blank line stood before it.</summary>
        public async Task<List<ParagraphContent>> ReadParagraphsAsync(string filePath, CancellationToken cancellationToken = default)
        {
            var text = await File.ReadAllTextAsync(filePath, cancellationToken);
            var paragraphs = new List<ParagraphContent>();
            var afterBlank = true;
            foreach (var line in text.Split('\n', StringSplitOptions.TrimEntries))
            {
                if (line.Length > 0)
                    paragraphs.Add(new ParagraphContent(line) { ContinuesPrevious = !afterBlank });
                afterBlank = line.Length == 0;
            }
            return paragraphs;
        }
    }
}
