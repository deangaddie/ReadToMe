using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Read2Me.Core.Models;
using VersOne.Epub;

namespace Read2Me.Services.Books
{
    public sealed record EpubReadResult(BookContent Content, byte[]? CoverImage);

    public class EpubFileReader(IOptions<EpubImportOptions> limits, ILogger<EpubFileReader> logger)
    {
        public async Task<EpubReadResult> ReadAsync(string filePath, CancellationToken cancellationToken = default)
        {
            logger.LogInformation("Reading EPUB: {Path}", filePath);

            var (epub, chapterFiles) = await GuardedEpub.LoadAsync(filePath, limits.Value);

            var readingOrder = chapterFiles.Select(f => f.File).ToList();
            var htmlByPath = chapterFiles.ToDictionary(f => f.File.FilePath, f => f.Html);

            var contentByPath = htmlByPath.ToDictionary(
                kvp => kvp.Key,
                kvp => new ChapterContent(kvp.Value.Title ?? kvp.Key, kvp.Value.Paragraphs));

            var navPoints = EpubBookText.EntriesForText(epub);
            BookContent content;

            if (navPoints.Count > 0)
            {
                var anchoredContent = BuildAnchoredContent(navPoints, contentByPath, htmlByPath);
                var chapterOf = new Dictionary<EpubNavigationItem, ChapterContent>(ReferenceEqualityComparer.Instance);
                var navContent = TryBuildFromNav(
                    navPoints, contentByPath, anchoredContent, epub.Title ?? "Volume 1", readingOrder, chapterOf);
                if (navContent is not null)
                {
                    // A nested chapter that never had text stays in the book.
                    var isFlat = navPoints.TrueForAll(p => p.NestedItems.Count == 0);
                    var droppedWhenEmpty = chapterOf.Values
                        .Where(ch => isFlat || ch.Paragraphs.Count > 0)
                        .ToHashSet<ChapterContent>(ReferenceEqualityComparer.Instance);

                    EpubSharedFiles.ShareOut(navPoints, chapterOf, htmlByPath);
                    if (HasAnchor(navPoints))
                        EpubTextRecovery.Apply(navContent, navPoints, chapterOf, chapterFiles);
                    // Only now: an entry at the end of its file may have got the text of the next.
                    DropEmpty(navContent, droppedWhenEmpty);

                    logger.LogInformation("EPUB parsed: {Volumes} volume(s)", navContent.Volumes.Count);
                    return new EpubReadResult(navContent, epub.CoverImage);
                }
            }

            // Flat chapter list — wrap in a single Volume > Part
            var chapters = readingOrder
                .Select(f => contentByPath[f.FilePath])
                .Where(ch => ch.Paragraphs.Count > 0)
                .ToList();

            content = new BookContent([new VolumeContent("Volume 1", [new PartContent(null, chapters)])]);
            logger.LogInformation("EPUB parsed (flat): {Chapters} chapter(s)", chapters.Count);
            return new EpubReadResult(content, epub.CoverImage);
        }

        /// <summary>The EPUB's text alone, without its chapter structure: the paragraphs of each file, in reading order.</summary>
        public async Task<List<List<ParagraphContent>>> ReadFilesAsync(string filePath) =>
            [.. (await GuardedEpub.LoadAsync(filePath, limits.Value)).ChapterFiles.Select(f => f.Html.Paragraphs)];

        /// <summary>Drops those of the chapters that have no text, and the parts and volumes that leaves with no chapter.</summary>
        private static void DropEmpty(BookContent book, HashSet<ChapterContent> chapters)
        {
            foreach (var volume in book.Volumes)
            {
                foreach (var part in volume.Parts)
                    part.Chapters.RemoveAll(ch => ch.Paragraphs.Count == 0 && chapters.Contains(ch));
                volume.Parts.RemoveAll(p => p.Chapters.Count == 0);
            }
            book.Volumes.RemoveAll(v => v.Parts.Count == 0);
        }

        // Builds a lookup keyed by "filePath#anchor" for TOC entries that share a file.
        // For files with no anchored entries the full ChapterContent is kept under plain "filePath".
        // Entries can still repeat each other's text here: EpubSharedFiles settles that.
        internal static Dictionary<string, ChapterContent> BuildAnchoredContent(
            IReadOnlyList<EpubNavigationItem> navPoints,
            Dictionary<string, ChapterContent> contentByPath,
            Dictionary<string, ChapterHtml> htmlByPath)
        {
            var result = new Dictionary<string, ChapterContent>(contentByPath, StringComparer.OrdinalIgnoreCase);

            var leaves = GetLeafNavItems(navPoints);

            // Group leaves by file; only process files that have at least one anchored entry
            var byFile = leaves
                .Where(n => n.Link?.ContentFilePath is not null)
                .GroupBy(n => n.Link!.ContentFilePath)
                .Where(g => g.Any(n => !string.IsNullOrEmpty(n.Link!.Anchor)));

            foreach (var group in byFile)
            {
                var path = group.Key;
                if (!htmlByPath.TryGetValue(path, out var html)) continue;

                var fullParas = html.Paragraphs;

                // Collect ordered (anchor, startPara) for this file's TOC entries
                var entries = group
                    .Select(n => (
                        anchor: n.Link!.Anchor ?? string.Empty,
                        title: n.Title ?? string.Empty,
                        start: string.IsNullOrEmpty(n.Link.Anchor) ? 0
                            : html.Anchors.TryGetValue(n.Link.Anchor, out var idx) ? idx : -1
                    ))
                    .OrderBy(e => e.start)
                    .ToList();

                for (int i = 0; i < entries.Count; i++)
                {
                    var (anchor, title, start) = entries[i];
                    if (start < 0) continue; // anchor not found — skip; full file still available

                    var end = i + 1 < entries.Count && entries[i + 1].start >= 0
                        ? entries[i + 1].start
                        : fullParas.Count;

                    var slice = fullParas.Skip(start).Take(end - start).ToList();
                    var key = string.IsNullOrEmpty(anchor) ? path : $"{path}#{anchor}";
                    result[key] = new ChapterContent(title, slice);
                }
            }

            return result;
        }

        private static bool HasAnchor(List<EpubNavigationItem> items) =>
            items.Exists(i => !string.IsNullOrEmpty(i.Link?.Anchor) || HasAnchor(i.NestedItems));

        internal static List<EpubNavigationItem> GetLeafNavItems(IReadOnlyList<EpubNavigationItem> navPoints)
        {
            var leaves = new List<EpubNavigationItem>();
            foreach (var item in navPoints)
                CollectLeaves(item, leaves);
            return leaves;
        }

        private static void CollectLeaves(EpubNavigationItem item, List<EpubNavigationItem> leaves)
        {
            if (item.NestedItems is { Count: > 0 })
            {
                foreach (var child in item.NestedItems)
                    CollectLeaves(child, leaves);
            }
            else if (item.Link is not null)
            {
                leaves.Add(item);
            }
        }

        /// <summary>The chapters the navigation gives, empty ones included, or null when a flat list of whole files will do.</summary>
        /// <param name="chapterOf">Filled with the chapter each navigation entry became.</param>
        internal static BookContent? TryBuildFromNav(
            IReadOnlyList<EpubNavigationItem> navPoints,
            Dictionary<string, ChapterContent> contentByPath,
            Dictionary<string, ChapterContent> anchoredContent,
            string bookTitle,
            IReadOnlyList<EpubLocalTextContentFile> readingOrder,
            Dictionary<EpubNavigationItem, ChapterContent> chapterOf)
        {
            var topHasChildren = navPoints.Any(p => p.NestedItems is { Count: > 0 });

            if (!topHasChildren)
            {
                // Flat nav — use anchored slices if any entry has an anchor, otherwise fall through
                var flatLeaves = navPoints.Where(p => p.Link is not null).ToList();
                var hasAnchors = flatLeaves.Any(p => !string.IsNullOrEmpty(p.Link!.Anchor));
                if (!hasAnchors) return null;

                var chapters = flatLeaves
                    .Select(p => ResolveChapter(p, anchoredContent, chapterOf))
                    .ToList();
                return new BookContent([new VolumeContent(bookTitle, [new PartContent(null, chapters)])]);
            }

            var hasNestedSections = navPoints.Any(p =>
                p.NestedItems is { Count: > 0 } &&
                p.NestedItems.Any(c => c.NestedItems is { Count: > 0 }));

            if (hasNestedSections)
            {
                // 3-level nav: top=volume, mid=part, bottom=chapter
                var navVolumes = navPoints.Select(p => BuildVolume(p, contentByPath, anchoredContent, chapterOf, true)).ToList();
                navVolumes = EpubOrphanPolicy.Apply(navVolumes, navPoints, contentByPath, readingOrder);
                return new BookContent(navVolumes);
            }

            // 2-level nav: top=part, bottom=chapter — assign all parts to single volume
            var parts = navPoints.Select(p => BuildPart(p, contentByPath, anchoredContent, chapterOf)).ToList();
            return new BookContent([new VolumeContent(bookTitle, parts)]);
        }

        private static VolumeContent BuildVolume(
            EpubNavigationItem navPoint,
            Dictionary<string, ChapterContent> contentByPath,
            Dictionary<string, ChapterContent> anchoredContent,
            Dictionary<EpubNavigationItem, ChapterContent> chapterOf,
            bool hasNestedSections)
        {
            var title = navPoint.Title ?? string.Empty;
            var nested = navPoint.NestedItems;

            if (hasNestedSections && nested is { Count: > 0 })
            {
                var parts = nested.Select(c => BuildPart(c, contentByPath, anchoredContent, chapterOf)).ToList();
                return new VolumeContent(title, parts);
            }

            // Top-level items are directly chapters — wrap in single Part
            var chapters = (nested is { Count: > 0 }
                ? nested.Select(c => ResolveChapter(c, anchoredContent, chapterOf))
                : [ResolveChapter(navPoint, anchoredContent, chapterOf)]).ToList();

            // Include section intro if nav point links to a different file than first child
            if (nested is { Count: > 0 })
            {
                var sectionLink = navPoint.Link?.ContentFilePath;
                var firstChildLink = nested[0].Link?.ContentFilePath;
                if (sectionLink is not null && sectionLink != firstChildLink &&
                    contentByPath.TryGetValue(sectionLink, out var intro) && intro.Paragraphs.Count > 0)
                    chapters.Insert(0, Record(navPoint, intro with { Title = title }, chapterOf));
            }

            return new VolumeContent(title, [new PartContent(null, chapters)]);
        }

        private static PartContent BuildPart(
            EpubNavigationItem navPoint,
            Dictionary<string, ChapterContent> contentByPath,
            Dictionary<string, ChapterContent> anchoredContent,
            Dictionary<EpubNavigationItem, ChapterContent> chapterOf)
        {
            var title = navPoint.Title;
            var nested = navPoint.NestedItems;

            List<ChapterContent> chapters;
            if (nested is { Count: > 0 })
            {
                chapters = nested.Select(c => ResolveChapter(c, anchoredContent, chapterOf)).ToList();

                var sectionLink = navPoint.Link?.ContentFilePath;
                var firstChildLink = nested[0].Link?.ContentFilePath;
                if (sectionLink is not null && sectionLink != firstChildLink &&
                    contentByPath.TryGetValue(sectionLink, out var intro) && intro.Paragraphs.Count > 0)
                    chapters.Insert(0, Record(navPoint, intro with { Title = title ?? intro.Title }, chapterOf));
            }
            else
            {
                chapters = [ResolveChapter(navPoint, anchoredContent, chapterOf)];
            }

            return new PartContent(title, chapters);
        }

        private static ChapterContent ResolveChapter(
            EpubNavigationItem navPoint,
            Dictionary<string, ChapterContent> anchoredContent,
            Dictionary<EpubNavigationItem, ChapterContent> chapterOf) =>
            Record(navPoint, ContentOf(navPoint, anchoredContent), chapterOf);

        // Gives the chapter a paragraph list of its own: recovered text is added to it.
        private static ChapterContent Record(
            EpubNavigationItem navPoint, ChapterContent chapter, Dictionary<EpubNavigationItem, ChapterContent> chapterOf) =>
            chapterOf[navPoint] = chapter with { Paragraphs = [.. chapter.Paragraphs] };

        private static ChapterContent ContentOf(EpubNavigationItem navPoint, Dictionary<string, ChapterContent> anchoredContent)
        {
            var link = navPoint.Link;
            if (link is null) return new ChapterContent(navPoint.Title ?? string.Empty, []);

            var path = link.ContentFilePath;
            var anchor = link.Anchor;

            // Prefer anchored slice; fall back to full file
            var key = !string.IsNullOrEmpty(anchor) ? $"{path}#{anchor}" : path;
            if (anchoredContent.TryGetValue(key, out var ch))
                return ch with { Title = navPoint.Title ?? ch.Title };

            if (anchoredContent.TryGetValue(path, out var fallback))
                return fallback with { Title = navPoint.Title ?? fallback.Title };

            return new ChapterContent(navPoint.Title ?? string.Empty, []);
        }
    }
}
