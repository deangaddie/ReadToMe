using Read2Me.Core.Models;
using VersOne.Epub;

namespace Read2Me.Services.Books
{
    /// <summary>
    /// Shares out a file that several chapters came from, so each paragraph is in one of them only (#682). It belongs
    /// to the last entry at or before it that became a chapter, a parent with an introduction included. Of two entries
    /// at one paragraph, the one listed later has it.
    /// </summary>
    internal static class EpubSharedFiles
    {
        /// <param name="navPoints">The contents list.</param>
        /// <param name="chapterOf">The chapter each entry became, for those that became one. Their text is changed in place.</param>
        /// <param name="htmlByPath">The files that hold book text.</param>
        internal static void ShareOut(
            IReadOnlyList<EpubNavigationItem> navPoints,
            IReadOnlyDictionary<EpubNavigationItem, ChapterContent> chapterOf,
            IReadOnlyDictionary<string, ChapterHtml> htmlByPath)
        {
            var files = InListOrder(navPoints)
                .Where(item => item.Link is not null && chapterOf.ContainsKey(item))
                .GroupBy(item => item.Link!.ContentFilePath);

            foreach (var file in files)
            {
                // A chapter alone in its file has nothing to share, so it keeps the text before its anchor if it has it.
                if (file.Count() > 1 && htmlByPath.TryGetValue(file.Key, out var html))
                    ShareOut([.. file.Select(item => (chapterOf[item], StartOf(item.Link!, html)))], html.Paragraphs);
            }
        }

        private static void ShareOut(List<(ChapterContent Chapter, int? Start)> chapters, List<ParagraphContent> text)
        {
            foreach (var (chapter, _) in chapters) chapter.Paragraphs.Clear();

            // An entry whose anchor is missing gets nothing here, unless that is true of them all.
            var placed = chapters.FindAll(c => c.Start is not null);
            if (placed.Count == 0) placed = [(chapters[^1].Chapter, 0)];

            // Stable: of two entries at one paragraph, the one listed later comes later.
            placed = [.. placed.OrderBy(c => c.Start)];
            foreach (var (i, (chapter, start)) in placed.Index())
            {
                var end = i + 1 < placed.Count ? placed[i + 1].Start!.Value : text.Count;
                chapter.Paragraphs.AddRange(text[start!.Value..end]);
            }
        }

        /// <summary>The paragraph an entry points at, or null when its anchor is missing from the file.</summary>
        private static int? StartOf(EpubNavigationItemLink link, ChapterHtml html)
        {
            if (string.IsNullOrEmpty(link.Anchor)) return 0;
            return html.Anchors.TryGetValue(link.Anchor, out var paragraph) ? paragraph : null;
        }

        private static IEnumerable<EpubNavigationItem> InListOrder(IEnumerable<EpubNavigationItem> items) =>
            items.SelectMany(item => InListOrder(item.NestedItems).Prepend(item));
    }
}
