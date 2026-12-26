using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Read2Me.Core.Models;
using Read2Me.Services.Books;
using Xunit;

namespace Read2Me.Tests.Services.Books;

/// <summary>An EPUB 3's navigation document gives the structure but is never book text (#650).</summary>
public sealed class EpubNavigationDocumentTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"Read2MeNavDoc_{Guid.NewGuid():N}.epub");

    public void Dispose() => File.Delete(_path);

    private async Task<BookContent> ReadAsync(string navList, params (string, string)[] chapters)
    {
        TestEpub.Write(_path, navList, chapters);
        return (await new EpubFileReader(Options.Create(new EpubImportOptions()), NullLogger<EpubFileReader>.Instance).ReadAsync(_path)).Content;
    }

    private static IEnumerable<ChapterContent> Chapters(BookContent book) =>
        book.Volumes.SelectMany(v => v.Parts).SelectMany(p => p.Chapters);

    private static IEnumerable<string> Texts(BookContent book) =>
        Chapters(book).SelectMany(c => c.Paragraphs).Select(p => p.Text);

    [Fact]
    public async Task FlatImport_LeavesOutTheNavigationDocument_AndKeepsAContentsListInAChapter()
    {
        var book = await ReadAsync(
            """<ol><li><a href="ch1.xhtml">One</a></li></ol>""",
            ("ch1.xhtml", "<ul><li>Chapter list</li></ul><p>Text one</p>"));

        Assert.Equal(["Chapter list", "Text one"], Texts(book));
    }

    [Fact]
    public async Task ThreeLevelNavigation_DoesNotAddTheNavigationDocumentAsAnOrphan()
    {
        var book = await ReadAsync(
            """
            <ol><li><span>Volume</span><ol><li><span>Part</span><ol>
              <li><a href="ch1.xhtml">One</a></li>
            </ol></li></ol></li></ol>
            """,
            ("front.xhtml", "<p>Front matter</p>"), ("ch1.xhtml", "<p>Text one</p>"));

        Assert.Equal(["front.xhtml", "Volume"], book.Volumes.Select(v => v.Title));
        Assert.Equal(["Front matter", "Text one"], Texts(book));
    }

    [Fact]
    public async Task NavigationEntryForTheNavigationDocumentItself_AddsNoChapter()
    {
        var book = await ReadAsync(
            """
            <ol><li><a href="nav.xhtml#toc">Contents</a></li>
              <li><span>Part</span><ol><li><a href="ch1.xhtml">One</a></li></ol></li></ol>
            """,
            ("ch1.xhtml", "<p>Text one</p>"));

        Assert.Equal(["Part"], Assert.Single(book.Volumes).Parts.Select(p => p.Title));
        Assert.Equal(["One"], Chapters(book).Select(c => c.Title));
        Assert.Equal(["Text one"], Texts(book));
    }

    [Fact]
    public async Task HeadingThatOnlyHoldsTheNavigationDocument_AddsNoPart()
    {
        var book = await ReadAsync(
            """
            <ol><li><span>Front</span><ol><li><a href="nav.xhtml">Contents</a></li></ol></li>
              <li><span>Part</span><ol><li><a href="ch1.xhtml">One</a></li></ol></li></ol>
            """,
            ("ch1.xhtml", "<p>Text one</p>"));

        Assert.Equal(["Part"], Assert.Single(book.Volumes).Parts.Select(p => p.Title));
    }
}
