using System.Text.RegularExpressions;
using Read2Me.Core.Models;

namespace Read2Me.Services.Books
{
    public static partial class ManualBookReader
    {
        /// <param name="isSpeech">Paragraphs besides those with a <see cref="ParagraphContent.Script"/> that no rule is checked against.</param>
        public static BookContent Read(
            List<ParagraphContent> paragraphs, ManualReadOptions options, Func<ParagraphContent, bool>? isSpeech = null) =>
            Split(
                [.. paragraphs.Where(p => !string.IsNullOrWhiteSpace(p.Text))
                    .Select(p => new Line(p, p.Script is not null || isSpeech?.Invoke(p) == true))],
                options);

        /// <summary>
        /// Script detection joins the lines of a text file's unlabelled paragraphs. Each line that matches a rule
        /// becomes a paragraph of its own again, so a heading needs no blank line around it to start a section.
        /// </summary>
        public static List<ParagraphContent> SeparateHeadings(List<ParagraphContent> paragraphs, ManualReadOptions options)
        {
            var result = new List<ParagraphContent>();
            foreach (var p in paragraphs)
            {
                if (p is not { Script: null, Lines: { } lines } || !lines.Any(l => StartsSection(l, options)))
                {
                    result.Add(p);
                    continue;
                }
                var text = new List<string>();
                foreach (var line in lines)
                {
                    if (!StartsSection(line, options))
                    {
                        text.Add(line);
                        continue;
                    }
                    EndText();
                    result.Add(p with { Text = line, Lines = null });
                }
                EndText();

                void EndText()
                {
                    if (text.Count > 0)
                        result.Add(p with { Text = string.Join(" ", text), Lines = text.Count > 1 ? [.. text] : null });
                    text.Clear();
                }
            }
            return result;
        }

        /// <summary>Whether a line starts a volume, part or chapter, so it becomes a title and leaves the text.</summary>
        internal static bool StartsSection(string line, ManualReadOptions options) =>
            IsMatch(line, options.ChapterRule)
            || (options.HasVolumes && IsMatch(line, options.VolumeRule!))
            || (options.HasParts && IsMatch(line, options.PartRule!));

        private readonly record struct Line(ParagraphContent Paragraph, bool IsSpeech)
        {
            public string Text => Paragraph.Text;
        }

        private static BookContent Split(List<Line> lines, ManualReadOptions options)
        {
            if (options.HasVolumes)
                return SplitByVolumes(lines, options);
            if (options.HasParts)
                return SplitByParts(lines, options, "Volume 1");
            return SplitByChapters(lines, options, "Volume 1", null);
        }

        private static BookContent SplitByVolumes(List<Line> lines, ManualReadOptions options)
        {
            var volumes = new List<VolumeContent>();
            var currentTitle = "Volume 1";
            var currentLines = new List<Line>();

            void FlushVolume()
            {
                var inner = options.HasParts
                    ? SplitByParts(currentLines, options, currentTitle)
                    : SplitByChapters(currentLines, options, currentTitle, null);

                // inner always has exactly one volume (the title is ignored here)
                if (inner.Volumes.Count > 0)
                    volumes.Add(new VolumeContent(currentTitle, inner.Volumes[0].Parts));
                else
                    volumes.Add(new VolumeContent(currentTitle, []));
            }

            foreach (var line in lines)
            {
                if (IsMatch(line, options.VolumeRule!))
                {
                    if (currentLines.Count > 0 || volumes.Count > 0)
                        FlushVolume();
                    currentTitle = line.Text;
                    currentLines = [];
                }
                else
                {
                    currentLines.Add(line);
                }
            }
            FlushVolume();

            if (volumes.Count == 0)
                volumes.Add(new VolumeContent("Volume 1", [new PartContent(null, [new ChapterContent("Chapter 1", [])])]));

            return new BookContent(volumes);
        }

        private static BookContent SplitByParts(List<Line> lines, ManualReadOptions options, string volumeTitle)
        {
            var parts = new List<PartContent>();
            string? currentTitle = null;
            var currentLines = new List<Line>();

            void FlushPart()
            {
                var inner = SplitByChapters(currentLines, options, volumeTitle, currentTitle);
                var chapters = inner.Volumes.Count > 0 && inner.Volumes[0].Parts.Count > 0
                    ? inner.Volumes[0].Parts[0].Chapters
                    : new List<ChapterContent>();
                parts.Add(new PartContent(currentTitle, chapters));
            }

            foreach (var line in lines)
            {
                if (IsMatch(line, options.PartRule!))
                {
                    if (currentLines.Count > 0 || parts.Count > 0)
                        FlushPart();
                    currentTitle = line.Text;
                    currentLines = [];
                }
                else
                {
                    currentLines.Add(line);
                }
            }
            FlushPart();

            if (parts.Count == 0)
                parts.Add(new PartContent(null, [new ChapterContent("Chapter 1", [])]));

            return new BookContent([new VolumeContent(volumeTitle, parts)]);
        }

        private static BookContent SplitByChapters(List<Line> lines, ManualReadOptions options, string volumeTitle, string? partTitle)
        {
            var chapters = new List<ChapterContent>();
            string? currentTitle = null;
            var currentParas = new List<ParagraphContent>();

            void FlushChapter()
            {
                chapters.Add(new ChapterContent(currentTitle, currentParas));
            }

            foreach (var line in lines)
            {
                if (IsMatch(line, options.ChapterRule))
                {
                    if (currentParas.Count > 0 || chapters.Count > 0)
                        FlushChapter();
                    currentTitle = line.Text;
                    currentParas = [];
                }
                else
                {
                    currentParas.Add(line.Paragraph);
                }
            }
            FlushChapter();

            if (chapters.Count == 0)
                chapters.Add(new ChapterContent("Chapter 1", []));

            return new BookContent([new VolumeContent(volumeTitle, [new PartContent(partTitle, chapters)])]);
        }

        private static bool IsMatch(Line line, SectionSplitRule rule) => !line.IsSpeech && IsMatch(line.Text, rule);

        private static bool IsMatch(string line, SectionSplitRule rule)
        {
            return rule.Mode switch
            {
                SplitDetectionMode.Prefix => rule.Prefix is not null &&
                    line.StartsWith(rule.Prefix, System.StringComparison.OrdinalIgnoreCase),
                SplitDetectionMode.Number => NumberRegex().IsMatch(line.TrimStart()),
                SplitDetectionMode.RomanNumeral => !string.IsNullOrWhiteSpace(line) &&
                    RomanNumeralRegex().IsMatch(line.Trim()),
                _ => false
            };
        }

        [GeneratedRegex(@"^\d+$")]
        private static partial Regex NumberRegex();

        [GeneratedRegex(@"^(?:M{0,4})(?:CM|CD|D?C{0,3})(?:XC|XL|L?X{0,3})(?:IX|IV|V?I{0,3})$",
            RegexOptions.IgnoreCase)]
        private static partial Regex RomanNumeralRegex();
    }
}
