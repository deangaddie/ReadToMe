using System.Text.RegularExpressions;
using Read2Me.Core.Models;
using VersOne.Epub;

namespace Read2Me.Services.Books
{
    /// <summary>
    /// Gives each paragraph of an EPUB to one chapter, so none is lost or repeated wherever the contents list points
    /// (#681, #682, #721, #723). Every contents entry belongs to a chapter: its own if it became one, otherwise that of
    /// the nearest entry above it that did, however deep the list goes.
    /// <list type="number">
    /// <item>Within a file, a paragraph belongs to the chapter of the last entry at or before it.</item>
    /// <item>In a three-level list, a file with no entry that isn't inside a volume is a volume of its own.</item>
    /// <item>Other text joins the chapter before it, opens the part or volume it starts, or comes before the first entry
    /// as a chapter per file. Project Gutenberg's header and END lines stay out.</item>
    /// </list>
    /// </summary>
    /// <remarks>A position counts paragraphs from the start of the book, across its files.</remarks>
    internal sealed partial class EpubTextOwners
    {
        /// <summary>A contents entry whose file is in the book, or the start of a file that is a volume of its own.</summary>
        /// <param name="Item">The contents entry. Null for a file that is a volume.</param>
        /// <param name="Top">The top-level entry it is or is under. Null for a file that is a volume.</param>
        /// <param name="File">The index of its file.</param>
        /// <param name="Position">The paragraph it points at.</param>
        /// <param name="IsPlaced">False when its anchor is missing, so its position is a guess.</param>
        /// <param name="Chapter">The chapter it belongs to. Null when there is none.</param>
        private sealed record Entry(
            EpubNavigationItem? Item, EpubNavigationItem? Top, int File, int Position, bool IsPlaced, ChapterContent? Chapter)
        {
            public ChapterContent? Chapter { get; set; } = Chapter;
        }

        // In characters. A heading with a subtitle fits; one long paragraph is an introduction.
        private const int LongestHeading = 200;

        private readonly BookContent _book;
        private readonly IReadOnlyList<EpubNavigationItem> _navPoints;
        private readonly IReadOnlyDictionary<EpubNavigationItem, ChapterContent> _chapterOf;
        private readonly IReadOnlyList<(EpubLocalTextContentFile File, ChapterHtml Html)> _files;
        private readonly List<int> _fileStart = [];
        private readonly List<(ParagraphContent Paragraph, int File)> _text = [];

        /// <summary>The chapter of the paragraph at each position, or null while it has none.</summary>
        private readonly ChapterContent?[] _owner;
        private readonly HashSet<int> _gutenbergs;

        private readonly List<Entry> _listed;

        /// <summary>
        /// The entries in reading order, and later the files that are volumes. Of two at one paragraph, the one listed
        /// later comes later.
        /// </summary>
        private List<Entry> _entries;

        /// <param name="book">The chapters the contents list gives. Their text is replaced in place, and chapters are
        /// added for text that belongs to none of them. A chapter can end up empty.</param>
        /// <param name="navPoints">The contents list.</param>
        /// <param name="chapterOf">The chapter each entry became, for those that became one.</param>
        /// <param name="files">The files that hold book text, in reading order.</param>
        internal static void Apply(
            BookContent book,
            IReadOnlyList<EpubNavigationItem> navPoints,
            IReadOnlyDictionary<EpubNavigationItem, ChapterContent> chapterOf,
            IReadOnlyList<(EpubLocalTextContentFile File, ChapterHtml Html)> files) =>
            new EpubTextOwners(book, navPoints, chapterOf, files).Run();

        private EpubTextOwners(
            BookContent book,
            IReadOnlyList<EpubNavigationItem> navPoints,
            IReadOnlyDictionary<EpubNavigationItem, ChapterContent> chapterOf,
            IReadOnlyList<(EpubLocalTextContentFile File, ChapterHtml Html)> files)
        {
            _book = book;
            _navPoints = navPoints;
            _chapterOf = chapterOf;
            _files = files;
            foreach (var (index, (_, html)) in files.Index())
            {
                _fileStart.Add(_text.Count);
                _text.AddRange(html.Paragraphs.Select(p => (p, index)));
            }
            _owner = new ChapterContent?[_text.Count];
            _listed = EntriesInListOrder();
            _entries = [.. _listed.OrderBy(e => e.Position)]; // stable
            _gutenbergs = GutenbergsLines();
        }

        private void Run()
        {
            foreach (var file in _listed.Where(e => e.Chapter is not null).GroupBy(e => e.File)) ShareOut([.. file]);
            if (EpubFileReader.HasVolumes(_navPoints)) AddVolumesForFilesWithNoEntry();
            PutBackLostText();

            foreach (var (chapter, _) in Chapters()) chapter.Paragraphs.Clear();
            foreach (var (position, owner) in _owner.Index()) owner?.Paragraphs.Add(_text[position].Paragraph);
        }

        // ── reading ──────────────────────────────────────────────────────

        private List<Entry> EntriesInListOrder()
        {
            var fileByPath = _files.Index().ToDictionary(f => f.Item.File.FilePath, f => f.Index);
            var entries = new List<Entry>();
            foreach (var top in _navPoints) Add(top, top, null);
            return entries;

            void Add(EpubNavigationItem item, EpubNavigationItem top, ChapterContent? above)
            {
                var chapter = _chapterOf.GetValueOrDefault(item) ?? above;
                if (item.Link is { } link && fileByPath.TryGetValue(link.ContentFilePath, out var file))
                {
                    var paragraph = _files[file].Html.ParagraphAt(link.Anchor);
                    // With a missing anchor it is somewhere in the file, after the one listed before it.
                    var position = paragraph is { } found ? _fileStart[file] + found
                        : entries is [.., var previous] && previous.File == file ? previous.Position
                        : _fileStart[file];
                    entries.Add(new Entry(item, top, file, position, paragraph is not null, chapter));
                }
                foreach (var nested in item.NestedItems) Add(nested, top, chapter);
            }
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

            // The licence is the next contents entry. Without one it isn't imported.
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

        private int EndOf(int file) => _fileStart[file] + _files[file].Html.Paragraphs.Count;

        private string TitleOf(int file) => _files[file].Html.Title ?? _files[file].File.FilePath;

        /// <summary>The positions of the text that belongs to no chapter yet.</summary>
        private IEnumerable<int> Lost(int start, int end) =>
            Enumerable.Range(start, end - start).Where(p => _owner[p] is null && !_gutenbergs.Contains(p));

        private bool IsBeforeItsFirstSubEntry(int entry) =>
            _entries[entry] is { Chapter: null, Item: { } item } && NextWithChapter(entry) is { Item: { } next } && IsUnder(item, next);

        private Entry? NextWithChapter(int entry) => _entries.Skip(entry + 1).FirstOrDefault(e => e.Chapter is not null);

        private static bool IsUnder(EpubNavigationItem parent, EpubNavigationItem item) =>
            parent.NestedItems.Exists(n => ReferenceEquals(n, item) || IsUnder(n, item));

        private IEnumerable<(ChapterContent Chapter, PartContent Part)> Chapters() =>
            _book.Volumes.SelectMany(v => v.Parts).SelectMany(p => p.Chapters.Select(c => (c, p)));

        private PartContent PartOf(ChapterContent chapter) => Chapters().First(c => ReferenceEquals(c.Chapter, chapter)).Part;

        // ── giving text to chapters ──────────────────────────────────────

        private void Give(IEnumerable<int> positions, ChapterContent chapter)
        {
            foreach (var position in positions) _owner[position] = chapter;
        }

        /// <summary>Gives a file's text to the chapters of its entries, from the first entry on.</summary>
        /// <param name="entries">The file's entries that belong to a chapter, in list order.</param>
        private void ShareOut(List<Entry> entries)
        {
            var (start, end) = (_fileStart[entries[0].File], EndOf(entries[0].File));

            // An entry whose anchor is missing gets nothing here, unless that is true of them all.
            var placed = entries.Where(e => e.IsPlaced).OrderBy(e => e.Position).ToList(); // stable
            if (placed.Count == 0 || IsOneParentsIntroduction(entries))
            {
                GiveRange(entries[^1], start, end);
                return;
            }

            foreach (var (i, entry) in placed.Index())
            {
                var next = i + 1 < placed.Count ? placed[i + 1].Position : end;
                GiveRange(entry, entry.Position, next);
            }

            // Gutenberg's lines in a chapter's own part of a file are imported with it. A deeper entry doesn't add them.
            void GiveRange(Entry entry, int from, int to) => Give(
                Enumerable.Range(from, to - from).Where(p => _chapterOf.ContainsKey(entry.Item!) || !_gutenbergs.Contains(p)),
                entry.Chapter!);
        }

        /// <summary>
        /// Whether a file holds only the introduction of a parent, whose sub-entries became chapters. The text before
        /// its anchor is then part of it.
        /// </summary>
        private bool IsOneParentsIntroduction(List<Entry> entries) =>
            entries.TrueForAll(e => ReferenceEquals(e.Chapter, entries[0].Chapter))
            && entries.Exists(e => _chapterOf.ContainsKey(e.Item!) && e.Item!.NestedItems.Exists(_chapterOf.ContainsKey));

        /// <summary>
        /// Makes each file with no entry a volume, in reading order, unless it is inside one: the entries before and
        /// after it are under the same top-level entry.
        /// </summary>
        private void AddVolumesForFilesWithNoEntry()
        {
            var withEntry = _entries.Select(e => e.File).ToHashSet();
            var added = new List<(VolumeContent Volume, int File)>();
            var starts = new List<Entry>();
            foreach (var file in Enumerable.Range(0, _files.Count).Where(f => !withEntry.Contains(f)))
            {
                var next = _entries.FindIndex(e => e.File > file);
                var previous = _entries.FindLastIndex(e => e.File < file);
                if (next >= 0 && previous >= 0 && ReferenceEquals(_entries[previous].Top, _entries[next].Top)) continue;

                var text = Lost(_fileStart[file], EndOf(file)).ToList();
                if (text.Count == 0) continue;
                var chapter = new ChapterContent(TitleOf(file), []);
                Give(text, chapter);
                added.Add((new VolumeContent(chapter.Title!, [new PartContent(null, [chapter])]), file));
                starts.Add(new Entry(null, null, file, _fileStart[file], true, chapter));
            }
            if (added.Count == 0) return;

            // So far the book has one volume per top-level entry.
            var volumes = _book.Volumes.Zip(_navPoints, (volume, top) => (Volume: volume, File: _entries
                .Where(e => ReferenceEquals(e.Top, top)).Select(e => e.File).DefaultIfEmpty(int.MaxValue).Min()));
            List<VolumeContent> inOrder = [.. volumes.Concat(added).OrderBy(v => v.File).Select(v => v.Volume)];
            _book.Volumes.Clear();
            _book.Volumes.AddRange(inOrder);

            // Text that follows such a file, before the next volume's first entry, joins it.
            _entries = [.. _entries.Concat(starts).OrderBy(e => e.Position)];
        }

        private void PutBackLostText()
        {
            var firstEntry = _entries.FindIndex(e => e.Item is not null);
            var leading = new List<int>();
            var openings = new List<(int Parent, List<int> Text)>();
            var endings = new List<(int Entry, List<int> Text)>();
            foreach (var group in Lost(0, _text.Count).GroupBy(p => _entries.FindLastIndex(e => e.Position <= p)))
            {
                if (group.Key < firstEntry || firstEntry < 0) leading.AddRange(group);
                else if (IsBeforeItsFirstSubEntry(group.Key)) openings.Add((group.Key, [.. group]));
                else endings.Add((group.Key, [.. group]));
            }

            // Last first: a part's opening has to be in place before its volume's opening goes ahead of it.
            foreach (var (parent, text) in Enumerable.Reverse(openings)) Open(parent, text);
            foreach (var (entry, text) in endings)
            {
                if (_entries.Take(entry + 1).LastOrDefault(e => e.Chapter is not null)?.Chapter is { } chapter) Give(text, chapter);
                else leading.AddRange(text);
            }
            AddLeading(leading);
        }

        /// <summary>
        /// Text between an entry and the first one under it. A lone heading opens that one's chapter. Longer text is a
        /// chapter of its own before it.
        /// </summary>
        private void Open(int parent, List<int> text)
        {
            var next = NextWithChapter(parent)!;
            if (text.Count == 1 && _text[text[0]].Paragraph.Text.Length <= LongestHeading)
            {
                // Of entries with the same link, the last has the text (ShareOut), so the heading goes there too.
                var withText = _entries.FindLast(e => e.Chapter is not null
                    && e.File == next.File && e.Item?.Link!.Anchor == next.Item!.Link!.Anchor)!;
                Give(text, withText.Chapter!);
                return;
            }

            var chapter = new ChapterContent(_entries[parent].Item!.Title, []);
            Give(text, chapter);
            _entries[parent].Chapter = chapter;
            InsertBefore(next.Chapter, PartOf(next.Chapter!), [chapter]);
        }

        /// <summary>Text before the first entry: a chapter per file, ahead of that entry's part when it has a title.</summary>
        private void AddLeading(List<int> text)
        {
            if (text.Count == 0) return;
            var chapters = new List<ChapterContent>();
            foreach (var file in text.GroupBy(p => _text[p].File))
            {
                chapters.Add(new ChapterContent(TitleOf(file.Key), []));
                Give(file, chapters[^1]);
            }

            var first = _entries.Find(e => e is { Item: not null, Chapter: not null })?.Chapter;
            var part = first is null ? _book.Volumes[0].Parts[0] : PartOf(first);
            if (part.Title is null)
            {
                InsertBefore(first, part, chapters);
                return;
            }
            var parts = _book.Volumes.Select(v => v.Parts).First(p => p.Exists(IsPart));
            parts.Insert(parts.FindIndex(IsPart), new PartContent(null, chapters));

            bool IsPart(PartContent p) => ReferenceEquals(p, part);
        }

        private static void InsertBefore(ChapterContent? next, PartContent part, List<ChapterContent> chapters) =>
            part.Chapters.InsertRange(Math.Max(0, part.Chapters.FindIndex(c => ReferenceEquals(c, next))), chapters);

        [GeneratedRegex(@"^(The )?Project Gutenberg", RegexOptions.IgnoreCase)]
        private static partial Regex HeaderLine();
    }
}
