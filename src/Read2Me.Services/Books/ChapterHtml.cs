using System.Text;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using Read2Me.Core.Models;

namespace Read2Me.Services.Books
{
    /// <summary>
    /// One EPUB content file as book text. A single walk of the parsed document gives both the
    /// paragraphs and the anchors, so an anchor always points at the paragraph it was found in.
    /// </summary>
    /// <param name="Title">The document's title, or null when it has none.</param>
    /// <param name="Paragraphs">The text, one entry per non-empty paragraph.</param>
    /// <param name="Anchors">Element id or name → index of the paragraph it is in, or of the next one when it is between two.</param>
    internal sealed partial record ChapterHtml(
        string? Title,
        List<ParagraphContent> Paragraphs,
        IReadOnlyDictionary<string, int> Anchors)
    {
        internal static ChapterHtml Parse(string html)
        {
            var document = new HtmlParser().ParseDocument(ExpandSelfClosedElements(html));
            var walk = new Walk();
            walk.Visit(document.DocumentElement);
            walk.EndParagraph();
            return new ChapterHtml(TitleOf(document), walk.Paragraphs, walk.Anchors);
        }

        // EPUB chapters are XHTML, where <title/> or <div/> is a whole element. An HTML parser reads
        // it as a start tag and takes the text that follows as its content.
        private static string ExpandSelfClosedElements(string html) =>
            SelfClosedElementRegex().Replace(html, "<$1$2></$1>");

        private static string? TitleOf(IDocument document)
        {
            // A title's content is text to an HTML parser, so markup written inside it is still there.
            var text = document.QuerySelector("title")?.TextContent;
            return text is null || Normalise(TagRegex().Replace(text, string.Empty)) is not { Length: > 0 } title
                ? null
                : title;
        }

        private static string Normalise(string text) => WhitespaceRegex().Replace(text, " ").Trim();

        private sealed class Walk
        {
            private static readonly HashSet<string> BlockElements =
            [
                "address", "article", "aside", "blockquote", "body", "caption", "center", "dd", "details", "dialog",
                "dir", "div", "dl", "dt", "fieldset", "figcaption", "figure", "footer", "form", "h1", "h2", "h3",
                "h4", "h5", "h6", "header", "hgroup", "hr", "legend", "li", "main", "menu", "nav", "ol", "p", "pre",
                "search", "section", "summary", "table", "tbody", "tfoot", "thead", "tr", "ul",
            ];

            private readonly StringBuilder _text = new();
            private readonly Dictionary<string, int> _anchors = new(StringComparer.OrdinalIgnoreCase);

            internal List<ParagraphContent> Paragraphs { get; } = [];
            internal IReadOnlyDictionary<string, int> Anchors => _anchors;

            // Recursion is safe: the parser caps how deep the tree nests (512 levels).
            internal void Visit(IElement element)
            {
                if (IsDropped(element)) return;

                var isBlock = BlockElements.Contains(element.LocalName);
                var isCell = element.LocalName is "td" or "th";

                if (isBlock) EndParagraph();
                if (isCell || element.LocalName is "br") _text.Append(' ');

                RecordAnchor(element.Id);
                RecordAnchor(element.GetAttribute("name"));

                foreach (var child in element.ChildNodes)
                {
                    if (child is IElement childElement) Visit(childElement);
                    else if (child is IText text) _text.Append(text.Data);
                }

                if (isCell) _text.Append(' ');
                if (isBlock) EndParagraph();
            }

            internal void EndParagraph()
            {
                var text = Normalise(_text.ToString());
                _text.Clear();
                if (text.Length > 0) Paragraphs.Add(new ParagraphContent(text));
            }

            private void RecordAnchor(string? id)
            {
                if (!string.IsNullOrEmpty(id)) _anchors.TryAdd(id, Paragraphs.Count);
            }

            private static bool IsDropped(IElement element) => element.LocalName switch
            {
                "head" or "script" or "style" => true,
                "div" => string.Equals(element.GetAttribute("role"), "figure", StringComparison.OrdinalIgnoreCase),
                "span" => element.ClassName is { } classes && CaptionClassRegex().IsMatch(classes),
                _ => false,
            };
        }

        [GeneratedRegex(@"\s+")]
        private static partial Regex WhitespaceRegex();
        [GeneratedRegex(@"</?[a-zA-Z][^>]*>")]
        private static partial Regex TagRegex();
        [GeneratedRegex(@"\bcaption\b", RegexOptions.IgnoreCase)]
        private static partial Regex CaptionClassRegex();

        // Elements HTML itself defines as empty are left alone: </br> would be a second line break.
        [GeneratedRegex(
            """<(?!(?:area|base|br|col|embed|hr|img|input|link|meta|param|source|track|wbr)[\s/])([a-zA-Z][\w:.-]*)((?>(?:\s+[^\s=<>"'/]+(?:\s*=\s*(?:"[^"]*"|'[^']*'))?)*))\s*/>""",
            RegexOptions.IgnoreCase)]
        private static partial Regex SelfClosedElementRegex();
    }
}
