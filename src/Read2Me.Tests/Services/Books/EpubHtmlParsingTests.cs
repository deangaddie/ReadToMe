using Read2Me.Core.Models;
using Read2Me.Services.Books;
using VersOne.Epub;
using Xunit;

namespace Read2Me.Tests.Services.Books;

/// <summary>Which paragraphs chapter HTML becomes, and where anchors land in them (#650).</summary>
public class EpubHtmlParsingTests
{
    private static void AssertParagraphs(string html, params string[] expected) =>
        Assert.Equal(expected, ChapterHtml.Parse(html).Paragraphs.Select(p => p.Text));

    [Fact]
    public void EntitiesAndListItems_ImportAsCharactersAndSeparateParagraphs() =>
        AssertParagraphs(
            "<p>Don&#8217;t stop, &#x201C;caf&#xE9;&#x201D; &hellip;</p><ul><li>First item</li><li>Second item</li></ul>",
            "Don\u2019t stop, \u201Ccaf\u00E9\u201D \u2026", "First item", "Second item");

    [Theory]
    [InlineData("&amp;#8217;", "&#8217;")]
    [InlineData("&amp;amp;", "&amp;")]
    [InlineData("&lt;b&gt;", "<b>")]
    public void Entities_AreDecodedOnce(string html, string expected) =>
        AssertParagraphs($"<p>{html}</p>", expected);

    [Fact]
    public void LooseTextAroundBlocks_IsItsOwnParagraph() =>
        AssertParagraphs("loose before<p>Before</p>loose <em>after</em><div>outer<p>inner</p>tail</div>",
            "loose before", "Before", "loose after", "outer", "inner", "tail");

    [Fact]
    public void DefinitionLists_SplitTermsAndDefinitions() =>
        AssertParagraphs("<dl><dt>Term</dt><dd>Meaning</dd><dt>Other</dt><dd>Another</dd></dl>",
            "Term", "Meaning", "Other", "Another");

    [Fact]
    public void Pre_IsOneParagraphWithItsWhitespaceCollapsed() =>
        AssertParagraphs("before<pre>line one\n    line two</pre>after", "before", "line one line two", "after");

    [Fact]
    public void Figcaption_IsItsOwnParagraph() =>
        AssertParagraphs("<figure><img src=\"a.png\"/><figcaption>The map</figcaption></figure>after", "The map", "after");

    [Fact]
    public void TableRow_WithInlineCells_IsOneParagraph() =>
        AssertParagraphs(
            "<table><tr><th>No.</th><th>Title</th></tr><tr><td>I.</td><td><a href=\"#c1\">Down the <i>Rabbit</i>-Hole</a></td></tr></table>after",
            "No. Title", "I. Down the Rabbit-Hole", "after");

    [Fact]
    public void TableCell_HoldingBlocks_GivesThoseBlocksTheirOwnParagraphs() =>
        AssertParagraphs("<table><tr><td>I.</td><td>One</td><td><p>First</p><p>Second</p></td><td>last</td></tr></table>",
            "I. One", "First", "Second", "last");

    [Fact]
    public void LineBreaks_AreSpacesInTheTextAndKeptAsLines()
    {
        var paragraphs = ChapterHtml.Parse("<p>JACK<br/>Good\n morning<br/><br/><i>Sir</i></p><p>No break<br/></p>").Paragraphs;

        Assert.Equal(["JACK Good morning Sir", "No break"], paragraphs.Select(p => p.Text));
        Assert.Equal(["JACK", "Good morning", "Sir"], paragraphs[0].Lines!);
        Assert.Null(paragraphs[1].Lines);
    }

    [Fact]
    public void Comments_NeverBecomeText() =>
        AssertParagraphs("<p>One<!-- a > b <p>hidden</p> --> two</p>", "One two");

    [Fact]
    public void ScriptAndStyle_NeverBecomeText() =>
        AssertParagraphs("<style>p > a { color: red }</style><p>One</p><script>if (a > b) { run(); }</script><p>Two</p>",
            "One", "Two");

    // Markup that is not HTML in the head makes the parser start the body early, title and all.
    [Theory]
    [InlineData("<html><head><x:foo/><title>T</title></head><body><p>A</p></body></html>")]
    [InlineData("<!DOCTYPE html [ <!ENTITY foo \"bar\"> ]><html><head><title>T</title></head><body><p>A</p></body></html>")]
    public void HeadContent_NeverBecomesText(string html) => AssertParagraphs(html, "A");

    [Fact]
    public void Title_DropsMarkupButKeepsEscapedBrackets() =>
        Assert.Equal("T <b> x", ChapterHtml.Parse("<title>T &lt;b&gt; <i>x</i></title>").Title);

    [Fact]
    public void FigureDiv_IsDroppedWithEverythingNestedInIt() =>
        AssertParagraphs("<div role=\"figure\"><div>Plate</div><p>Caption</p></div><p>Real</p>", "Real");

    // XHTML allows any element to close itself; HTML parsing alone would leave these open and lose the text after them.
    [Theory]
    [InlineData("<html><head><title/></head><body><p>Text</p></body></html>")]
    [InlineData("<html><head><script src=\"a.js\"/><style/></head><body><p>Text</p></body></html>")]
    [InlineData("<body><div role=\"figure\"/><p>Text</p></body>")]
    [InlineData("<body><p><span class='caption' title=\"a > b\" />Text</p></body>")]
    public void SelfClosedElements_DoNotSwallowTheTextAfterThem(string html) => AssertParagraphs(html, "Text");

    [Theory]
    [InlineData("<ul><li>A</li><li id=\"x\">B</li></ul>")]
    [InlineData("<table><tr><td>A</td></tr><tr id=\"x\"><td>B</td></tr></table>")]
    [InlineData("<p>A</p><p>text <i>before</i> <a id=\"x\"></a>more</p>")]
    [InlineData("<p>A</p><a id=\"x\"/><h2>B</h2>")]
    [InlineData("loose<div><span name='x'></span></div><p>B</p>")]
    [InlineData("<ul><li>A</li></ul><section id=\"x\"><h2>B</h2></section>")]
    public void Anchor_PointsAtTheParagraphItStartsOrSitsIn(string html) =>
        Assert.Equal(1, ChapterHtml.Parse(html).Anchors["x"]);

    [Theory]
    [InlineData("<ul><li>One</li><li>Two</li></ul>")]
    [InlineData("<table><tr><td>One</td></tr><tr><td>Two</td></tr></table>")]
    public void ChapterSlice_StartsInTheRightPlaceAfterAListOrTable(string contents)
    {
        var html = $"<h2 id=\"c1\">I</h2>{contents}loose<h2 id=\"c2\">II</h2><p>Second chapter</p>";
        var nav = new List<EpubNavigationItem> { Leaf("I", "c1"), Leaf("II", "c2") };
        var content = new Dictionary<string, ChapterContent> { ["f.html"] = new("Book", ChapterHtml.Parse(html).Paragraphs) };

        var result = EpubFileReader.BuildAnchoredContent(nav, content, new() { ["f.html"] = ChapterHtml.Parse(html) });

        Assert.Equal(["I", "One", "Two", "loose"], result["f.html#c1"].Paragraphs.Select(p => p.Text));
        Assert.Equal(["II", "Second chapter"], result["f.html#c2"].Paragraphs.Select(p => p.Text));
    }

    private static EpubNavigationItem Leaf(string title, string anchor) =>
        new(EpubNavigationItemType.LINK, title, new EpubNavigationItemLink("f.html", "f.html", anchor), null, []);
}
