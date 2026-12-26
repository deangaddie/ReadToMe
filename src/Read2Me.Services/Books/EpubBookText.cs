using VersOne.Epub;

namespace Read2Me.Services.Books
{
    /// <summary>
    /// What of an EPUB is book text. An EPUB 3's navigation document (its own contents page) isn't: it only
    /// supplies the chapter structure. EPUB 2 has no such document, so nothing is left out.
    /// </summary>
    internal static class EpubBookText
    {
        /// <summary>
        /// The files that hold book text, in reading order. Each is there once: the EPUB standard forbids
        /// repeating one, and a tiny EPUB that did could have it parsed any number of times.
        /// </summary>
        internal static List<EpubLocalTextContentFile> TextFiles(EpubBook epub) =>
            epub.ReadingOrder.Where(f => f.FilePath != PathOf(epub)).DistinctBy(f => f.FilePath).ToList();

        /// <summary>The navigation entries, without those that only lead to the navigation document itself.</summary>
        internal static List<EpubNavigationItem> EntriesForText(EpubBook epub) =>
            PathOf(epub) is { } path ? Without(epub.Navigation ?? [], path) : epub.Navigation ?? [];

        private static string? PathOf(EpubBook epub) => epub.Content.NavigationHtmlFile?.FilePath;

        private static List<EpubNavigationItem> Without(List<EpubNavigationItem> items, string path)
        {
            var kept = new List<EpubNavigationItem>();
            foreach (var item in items)
            {
                var link = item.Link?.ContentFilePath == path ? null : item.Link;
                var nested = Without(item.NestedItems, path);

                // It led only to the navigation document, itself or through everything under it.
                var emptied = link is null && nested.Count == 0 && (item.Link is not null || item.NestedItems.Count > 0);
                if (!emptied)
                    kept.Add(new EpubNavigationItem(
                        link is null ? EpubNavigationItemType.HEADER : item.Type,
                        item.Title, link, link is null ? null : item.HtmlContentFile, nested));
            }
            return kept;
        }
    }
}
