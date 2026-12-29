using System.Text.RegularExpressions;
using Read2Me.Core.Models;
using VersOne.Epub;

namespace Read2Me.Services.Books
{
    /// <summary>
    /// Puts back the text a contents list doesn't point at (#681). The chapters are cut from the contents entries,
    /// each within its own file, so they miss text before a file's first entry and files with no entry.
    /// Text that is already in a chapter never moves. Project Gutenberg's header and END lines stay out.
    /// </summary>
    /// <remarks>A position counts paragraphs from the start of the book, across its files.</remarks>
    internal sealed partial class EpubTextRecovery
    {
        /// <summary>A contents entry whose file is in the book.</summary>
        /// <param name="Position">The paragraph it points at.</param>
        /// <param name="Chapter">The chapter its text is in: its own, or that of an entry above it. Null when there is none.</param>
        private sealed record Entry(EpubNavigationItem Item, int Position, ChapterContent? Chapter)
        {
            public ChapterContent? Chapter { get; set; } = Chapter;
        }

        // In characters. A heading with a subtitle fits; one long paragraph is an introduction.
        private const int LongestHeading = 200;

        private readonly BookContent _book;
        private readonly IReadOnlyList<(EpubLocalTextContentFile File, ChapterHtml Html)> _files;
        private readonly Dictionary<string, (int Start, ChapterHtml Html)> _fileByPath = [];
        private readonly List<(ParagraphContent Paragraph, int File)> _text = [];
        private readonly List<Entry> _entries = [];

        /// <param name="book">The chapters cut from the contents list. Changed in place, so no two may share a list.</param>
        /// <param name="navPoints">The contents list.</param>
        /// <param name="chapterOf">The chapter each entry became, for those that became one.</param>
        /// <param name="files">The files that hold book text, in reading order.</param>
        internal static void Apply(
            BookContent book,
            IReadOnlyList<EpubNavigationItem> navPoints,
            IReadOnlyDictionary<EpubNavigationItem, ChapterContent> chapterOf,
            IReadOnlyList<(EpubLocalTextContentFile File, ChapterHtml Html)> files) =>
            new EpubTextRecovery(book, navPoints, chapterOf, files).Run();

        private EpubTextRecovery(
            BookContent book,
            IReadOnlyList<EpubNavigationItem> navPoints,
            IReadOnlyDictionary<EpubNavigationItem, ChapterContent> chapterOf,
            IReadOnlyList<(EpubLocalTextContentFile File, ChapterHtml Html)> files)
        {
            _book = book;
            _files = files;
            foreach (var (index, (file, html)) in files.Index())
            {
                _fileByPath[file.FilePath] = (_text.Count, html);
                _text.AddRange(html.Paragraphs.Select(p => (p, index)));
            }

            AddEntries(navPoints, null, chapterOf);
            // Stable: of two entries at one paragraph, the one listed later comes later.
            _entries = [.. _entries.OrderBy(e => e.Position)];
        }

        private void Run()
        {
            var leading = new List<int>();
            var openings = new List<(int Parent, List<int> Text)>();
            var endings = new List<(Entry Entry, List<int> Text)>();
            foreach (var group in LostText().GroupBy(position => _entries.FindLastIndex(e => e.Position <= position)))
            {
                if (group.Key < 0) leading.AddRange(group);
                else if (IsBeforeItsFirstSubEntry(group.Key)) openings.Add((group.Key, [.. group]));
                else endings.Add((_entries[group.Key], [.. group]));
            }

            // Last first: a part's opening has to be in place before its volume's opening goes ahead of it.
            foreach (var (parent, text) in Enumerable.Reverse(openings)) Open(parent, text);
            foreach (var (entry, text) in endings)
            {
                if (ChapterToContinue(entry, text[0]) is { } chapter) chapter.Paragraphs.AddRange(ParagraphsAt(text));
                else leading.AddRange(text);
            }
            AddLeading(leading);
        }

        // ── reading ──────────────────────────────────────────────────────

        private void AddEntries(
            IEnumerable<EpubNavigationItem> items, ChapterContent? above,
            IReadOnlyDictionary<EpubNavigationItem, ChapterContent> chapterOf)
        {
            foreach (var item in items)
            {
                var chapter = chapterOf.GetValueOrDefault(item) ?? above;
                if (item.Link is { } link && _fileByPath.TryGetValue(link.ContentFilePath, out var file))
                    _entries.Add(new Entry(item, PositionOf(link, file.Start, file.Html), chapter));
                AddEntries(item.NestedItems, chapter, chapterOf);
            }
        }

        private int PositionOf(EpubNavigationItemLink link, int start, ChapterHtml html)
        {
            if (html.ParagraphAt(link.Anchor) is { } paragraph) return start + paragraph;

            // The anchor is missing. The entry is somewhere in the file, after the one listed before it.
            return _entries is [.., var previous] && previous.Item.Link?.ContentFilePath == link.ContentFilePath
                ? previous.Position
                : start;
        }

        /// <summary>The positions of the book text that is in no chapter.</summary>
        private List<int> LostText()
        {
            var imported = Chapters().SelectMany(c => c.Chapter.Paragraphs)
                .ToHashSet<ParagraphContent>(ReferenceEqualityComparer.Instance);

            var gutenbergs = GutenbergsLines();
            return [.. Enumerable.Range(0, _text.Count)
                .Where(p => !imported.Contains(_text[p].Paragraph) && !gutenbergs.Contains(p))];
        }

        /// <summary>The positions of Project Gutenberg's header, and of its END lines up to the licence.</summary>
        private HashSet<int> GutenbergsLines()
        {
            var lines = new HashSet<int>();
            var start = FindMark("START");
            if (start >= 0)
            {
                var header = _text.FindIndex(0, start, t => HeaderLine().IsMatch(t.Paragraph.Text));
                if (header < 0) header = start;
                lines.UnionWith(Enumerable.Range(header, start + 1 - header));
            }

            // The licence is the next contents entry. Without one it isn't imported, as before.
            var end = FindMark("END");
            if (end >= 0)
            {
                var licence = _entries.Find(e => e.Position > end)?.Position ?? _text.Count;
                lines.UnionWith(Enumerable.Range(end, licence - end));
            }
            return lines;

            int FindMark(string mark) => _text.FindIndex(t =>
                ScriptDetector.GutenbergMark().Match(t.Paragraph.Text) is { Success: true } m && m.Groups["mark"].Value == mark);
        }

        private bool IsBeforeItsFirstSubEntry(int entry) =>
            _entries[entry].Chapter is null && NextWithChapter(entry) is { } next && IsUnder(_entries[entry].Item, next.Item);

        private Entry? NextWithChapter(int entry) => _entries.Skip(entry + 1).FirstOrDefault(e => e.Chapter is not null);

        private static bool IsUnder(EpubNavigationItem parent, EpubNavigationItem item) =>
            parent.NestedItems.Exists(n => ReferenceEquals(n, item) || IsUnder(n, item));

        private IEnumerable<ParagraphContent> ParagraphsAt(IEnumerable<int> positions) => positions.Select(p => _text[p].Paragraph);

        private IEnumerable<(ChapterContent Chapter, PartContent Part, int Volume)> Chapters() =>
            _book.Volumes.SelectMany((v, volume) => v.Parts.SelectMany(p => p.Chapters.Select(c => (c, p, volume))));

        private (ChapterContent Chapter, PartContent Part, int Volume) Find(ChapterContent chapter) =>
            Chapters().First(c => ReferenceEquals(c.Chapter, chapter));

        // ── putting text back ────────────────────────────────────────────

        /// <summary>
        /// Text between an entry and the first one under it. A lone heading opens that one's chapter. Longer text is a
        /// chapter of its own before it.
        /// </summary>
        private void Open(int parent, List<int> text)
        {
            var nextEntry = NextWithChapter(parent)!;
            var next = nextEntry.Chapter!;
            if (text.Count == 1 && _text[text[0]].Paragraph.Text.Length <= LongestHeading)
            {
                // Of entries with the same link, the last has the text (EpubSharedFiles), so the heading goes there too.
                var withText = _entries.FindLast(e => e.Chapter is not null
                    && e.Item.Link!.ContentFilePath == nextEntry.Item.Link!.ContentFilePath
                    && e.Item.Link.Anchor == nextEntry.Item.Link.Anchor)!;
                withText.Chapter!.Paragraphs.InsertRange(0, ParagraphsAt(text));
                return;
            }

            var chapter = new ChapterContent(_entries[parent].Item.Title, [.. ParagraphsAt(text)]);
            _entries[parent].Chapter = chapter;
            InsertBefore(next, Find(next).Part, [chapter]);
        }

        /// <summary>The chapter that text after an entry joins, or null when there is none so far.</summary>
        private ChapterContent? ChapterToContinue(Entry entry, int position)
        {
            var chapter = _entries.FindLast(e => e.Position <= entry.Position && e.Chapter is not null)?.Chapter;
            if (position == entry.Position) return chapter;

            // In a three-level list a file with no entry is a volume of its own (EpubOrphanPolicy). When that volume
            // stands between the entry and the next one, the text that follows it joins it, to stay in reading order.
            var next = _entries.Find(e => e.Position > position && e.Chapter is not null)?.Chapter;
            var before = Chapters().FirstOrDefault(c =>
                c.Chapter.Paragraphs is [.., var last] && ReferenceEquals(last, _text[position - 1].Paragraph));
            return before.Chapter is not null && next is not null && before.Volume < Find(next).Volume
                && !_entries.Exists(e => ReferenceEquals(e.Chapter, before.Chapter))
                    ? before.Chapter
                    : chapter;
        }

        /// <summary>Text before the first entry: a chapter per file, ahead of that entry's part when it has a title.</summary>
        private void AddLeading(List<int> text)
        {
            if (text.Count == 0) return;
            List<ChapterContent> chapters = [.. text.GroupBy(p => _text[p].File).Select(g => new ChapterContent(
                _files[g.Key].Html.Title ?? _files[g.Key].File.FilePath, [.. ParagraphsAt(g)]))];

            var first = _entries.Find(e => e.Chapter is not null)?.Chapter;
            var (_, part, volume) = first is null ? (null, _book.Volumes[0].Parts[0], 0) : Find(first);
            if (part.Title is null)
            {
                InsertBefore(first, part, chapters);
                return;
            }
            var parts = _book.Volumes[volume].Parts;
            parts.Insert(parts.FindIndex(p => ReferenceEquals(p, part)), new PartContent(null, chapters));
        }

        private static void InsertBefore(ChapterContent? next, PartContent part, List<ChapterContent> chapters) =>
            part.Chapters.InsertRange(Math.Max(0, part.Chapters.FindIndex(c => ReferenceEquals(c, next))), chapters);

        [GeneratedRegex(@"^(The )?Project Gutenberg", RegexOptions.IgnoreCase)]
        private static partial Regex HeaderLine();
    }
}
