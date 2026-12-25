using VersOne.Epub;

namespace Read2Me.Services.Books
{
    /// <summary>
    /// Keeps an EPUB 3's navigation document (its own contents page) out of the book text. It still
    /// supplies the chapter structure. EPUB 2 has no such document, so nothing is left out.
    /// </summary>
    internal static class EpubNavigationDocument
    {
        /// <summary>The files that hold book text, in reading order.</summary>
        internal static List<EpubLocalTextContentFile> TextFiles(EpubBook epub) =>
            epub.ReadingOrder.Where(f => f.FilePath != PathOf(epub)).ToList();

        /// <summary>The navigation entries, without those that only lead to the navigation document itself.</summary>
        internal static List<EpubNavigationItem> EntriesForText(EpubBook epub) =>
            PathOf(epub) is { } path ? Without(epub.Navigation ?? [], path) : epub.Navigation ?? [];

        private static string? PathOf(EpubBook epub) => epub.Content.NavigationHtmlFile?.FilePath;

        private static List<EpubNavigationItem> Without(List<EpubNavigationItem> items, string path)
        {
            var kept = new List<EpubNavigationItem>();
            foreach (var item in items)
            {
                if (item.Link?.ContentFilePath != path)
                {
                    kept.Add(new EpubNavigationItem(
                        item.Type, item.Title, item.Link, item.HtmlContentFile, Without(item.NestedItems, path)));
                    continue;
                }

                // A heading that links to the contents page still groups the chapters under it.
                var nested = Without(item.NestedItems, path);
                if (nested.Count > 0)
                    kept.Add(new EpubNavigationItem(EpubNavigationItemType.HEADER, item.Title, null, null, nested));
            }
            return kept;
        }
    }
}
