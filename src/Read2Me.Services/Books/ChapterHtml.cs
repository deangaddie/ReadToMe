using System.Text;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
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
        /// <summary>The paragraph a link to this file points at, the first without an anchor, or null when the anchor is missing.</summary>
        internal int? ParagraphAt(string? anchor)
        {
            if (string.IsNullOrEmpty(anchor)) return 0;
            return Anchors.TryGetValue(anchor, out var paragraph) ? paragraph : null;
        }

        internal static ChapterHtml Parse(string html)
        {
            var document = new HtmlParser().ParseDocument(ToHtml(html));
            var walk = new Walk();
            walk.Visit(document.DocumentElement);
            walk.EndParagraph();
            return new ChapterHtml(TitleOf(document), walk.Paragraphs, walk.Anchors);
        }

        // EPUB chapters are XHTML. Rewrites the three things an HTML parser reads differently:
        // - A doctype's own declarations, which it would take as text.
        // - A self-closed <title/> or <div/>, which it takes as a start tag, so the text after becomes its content.
        // - Markup inside a title, which it takes as text. Removed here, while escaped brackets are still escaped.
        private static string ToHtml(string xhtml)
        {
            var html = DoctypeDeclarationsRegex().Replace(xhtml, string.Empty);
            html = SelfClosedElementRegex().Replace(html, "<$1$2></$1>");
            return TitleContentRegex().Replace(html, m => TagRegex().Replace(m.Value, string.Empty));
        }

        private static string? TitleOf(IDocument document) =>
            document.QuerySelector("title") is { } title && Normalise(title.TextContent) is { Length: > 0 } text
                ? text
                : null;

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

            private const char LineBreak = '\u0001'; // a control character no book prints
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
                if (isCell) _text.Append(' ');
                if (element.LocalName is "br") _text.Append(LineBreak);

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
                var printed = _text.ToString();
                _text.Clear();
                var lines = printed.Split(LineBreak).Select(Normalise).Where(l => l.Length > 0).ToList();
                if (lines.Count > 0) Paragraphs.Add(ParagraphContent.FromLines(lines));
            }

            private void RecordAnchor(string? id)
            {
                if (!string.IsNullOrEmpty(id)) _anchors.TryAdd(id, Paragraphs.Count);
            }

            private static bool IsDropped(IElement element) => element.LocalName switch
            {
                "head" or "script" or "style" => true,
                "title" => element is IHtmlTitleElement, // an SVG's title is not the head's
                "div" => string.Equals(element.GetAttribute("role"), "figure", StringComparison.OrdinalIgnoreCase),
                "span" => element.ClassName is { } classes && CaptionClassRegex().IsMatch(classes),
                _ => false,
            };
        }

        [GeneratedRegex(@"\s+")]
        private static partial Regex WhitespaceRegex();
        [GeneratedRegex(@"(?<=<!DOCTYPE[^>\[]*)\[.*?\](?=\s*>)", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
        private static partial Regex DoctypeDeclarationsRegex();
        [GeneratedRegex(@"(?<=<title(?:\s[^>]*)?>).*?(?=</title)", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
        private static partial Regex TitleContentRegex();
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
