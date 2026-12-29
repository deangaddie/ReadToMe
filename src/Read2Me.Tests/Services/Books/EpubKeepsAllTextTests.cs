using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Read2Me.Core.Models;
using Read2Me.Services.Books;
using Read2Me.TestUtils;
using Xunit;

namespace Read2Me.Tests.Services.Books;

/// <summary>An EPUB's text is all imported (#681), and only once (#682), wherever and however deep its contents list points (#721, #723).</summary>
public sealed partial class EpubKeepsAllTextTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"Read2MeAllText_{Guid.NewGuid():N}.epub");

    public void Dispose() => File.Delete(_path);

    // ── the EPUBs in the repo ────────────────────────────────────────────

    public static TheoryData<string> RepoEpubs() =>
        [.. new[] { Path.Combine(SourceTree.Root, "..", "tools", "browse", "books"), Path.Combine(SourceTree.Root, "Read2Me.Tests", "ScriptTestSet", "texts") }
            .SelectMany(folder => Directory.GetFiles(folder, "*.epub"))
            .Select(file => Path.GetRelativePath(SourceTree.Root, file).Replace('\\', '/')).Order(StringComparer.Ordinal)];

    [Theory, MemberData(nameof(RepoEpubs))]
    public async Task AGutenbergBook_ImportsEveryParagraphOnceInOrder_ExceptGutenbergsOwnLines(string file)
    {
        var path = Path.Combine(SourceTree.Root, file);
        var all = (await Reader().ReadFilesAsync(path)).SelectMany(f => f).Select(p => p.Text).ToList();
        var start = all.FindIndex(t => StartLine().IsMatch(t));
        var end = all.FindIndex(t => EndLine().IsMatch(t));
        var licence = all.FindIndex(t => t == "THE FULL PROJECT GUTENBERG™ LICENSE");
        Assert.True(start > 0 && end > start && licence > end);

        // In these two the last chapter's file goes on into the END lines, so they always were imported.
        var keepsEndLines = Path.GetFileName(file) is "a-study-in-scarlet.epub" or "pride-and-prejudice.epub";
        var expected = all[(start + 1)..(keepsEndLines ? licence : end)].Concat(all[licence..]);

        Assert.Equal(expected, Texts((await Reader().ReadAsync(path)).Content));
    }

    [Fact]
    public async Task PrideAndPrejudice_ChapterOneRunsOnIntoTheNextFile()
    {
        var chapter = Chapters(await ReadRepoAsync("tools/browse/books/pride-and-prejudice.epub")).Single(c => c.Title == "Chapter I.");
        var texts = chapter.Paragraphs.Select(p => p.Text).ToList();

        // An illustration's caption and copyright line stand between them in the book.
        var before = texts.IndexOf("“You want to tell me, and I have no objection to hearing it.”");
        Assert.True(before > 0);
        Assert.Equal("This was invitation enough.", texts[before + 3]);
    }

    [Fact]
    public async Task TheImportanceOfBeingEarnest_EachActOpensWithItsHeading()
    {
        var chapters = Chapters(await ReadRepoAsync("src/Read2Me.Tests/ScriptTestSet/texts/pg844.epub")).Where(c => c.Title == "SCENE");

        Assert.Equal(["FIRST ACT", "SECOND ACT", "THIRD ACT"], chapters.Select(c => c.Paragraphs[0].Text));
    }

    // ── synthetic books ──────────────────────────────────────────────────

    [Fact]
    public async Task OneEntryInTheLastFile_EachFileBeforeItIsAChapter()
    {
        var book = await ReadAsync(
            """<ol><li><a href="c.xhtml#licence">Licence</a></li></ol>""",
            ("a.xhtml", "<p>A1</p><p>A2</p>"), ("b.xhtml", "<p>B1</p>"), ("c.xhtml", """<p>C1</p><p id="licence">L1</p>"""));

        Assert.Equal(["a.xhtml: A1, A2", "b.xhtml: B1", "c.xhtml: C1", "Licence: L1"], Shown(book));
    }

    [Fact]
    public async Task AChapterThatSpansThreeFiles_IsOneChapter()
    {
        var book = await ReadAsync(
            """<ol><li><a href="a.xhtml#one">One</a></li><li><a href="c.xhtml#two">Two</a></li></ol>""",
            ("a.xhtml", """<p id="one">1a</p><p>same</p>"""), ("b.xhtml", "<p>1b</p><p>same</p>"),
            ("c.xhtml", """<p>1c</p><p id="two">2</p>"""));

        Assert.Equal(["One: 1a, same, 1b, same, 1c", "Two: 2"], Shown(book));
    }

    [Fact]
    public async Task AnEntryAtTheVeryEndOfItsFile_GetsTheTextOfTheNext()
    {
        var book = await ReadAsync(
            """<ol><li><a href="a.xhtml#one">One</a></li><li><a href="a.xhtml#two">Two</a></li></ol>""",
            ("a.xhtml", """<p id="one">1</p><div id="two"></div>"""), ("b.xhtml", "<p>2</p>"));

        Assert.Equal(["One: 1", "Two: 2"], Shown(book));
    }

    [Theory]
    [InlineData("<h1 id='p2'>PART 2</h1>", "One: 1, tail|Two: PART 2, 2")]
    [InlineData("<h1 id='p2'>PART 2</h1><p>Intro</p>", "One: 1, tail|Part 2: PART 2, Intro|Two: 2")]
    public async Task TextBetweenAnEntryAndItsFirstSubEntry_StaysOutOfTheChapterBefore(string opening, string expected)
    {
        var book = await ReadAsync(
            """
            <ol><li><a href="a.xhtml#p1">Part 1</a><ol><li><a href="a.xhtml#one">One</a></li></ol></li>
              <li><a href="b.xhtml#p2">Part 2</a><ol><li><a href="b.xhtml#two">Two</a></li></ol></li></ol>
            """,
            ("a.xhtml", """<p id="p1"><span id="one">1</span></p>"""),
            ("b.xhtml", $"""<p>tail</p>{opening}<p id="two">2</p>"""));

        Assert.Equal(expected.Split('|'), Shown(book));
        Assert.Equal(["Part 1", "Part 2"], Assert.Single(book.Volumes).Parts.Select(p => p.Title));
    }

    [Fact]
    public async Task OneLongParagraphBeforeTheFirstSubEntry_IsNotAHeading()
    {
        var introduction = string.Join(" ", Enumerable.Repeat("word", 100));
        var book = await ReadAsync(
            """<ol><li><a href="a.xhtml#p">Part</a><ol><li><a href="a.xhtml#one">One</a></li></ol></li></ol>""",
            ("a.xhtml", $"""<p id="p">{introduction}</p><p id="one">1</p>"""));

        Assert.Equal([$"Part: {introduction}", "One: 1"], Shown(book));
    }

    [Fact]
    public async Task TwoLevels_TextBeforeTheFirstEntry_IsNotPutInTheFirstPart()
    {
        var book = await ReadAsync(
            """<ol><li><span>Part 1</span><ol><li><a href="b.xhtml#one">One</a></li></ol></li></ol>""",
            ("a.xhtml", "<p>Front</p>"), ("b.xhtml", """<p>Epigraph</p><p id="one">1</p>"""));

        Assert.Equal(["a.xhtml: Front", "b.xhtml: Epigraph", "One: 1"], Shown(book));
        Assert.Equal([null, "Part 1"], Assert.Single(book.Volumes).Parts.Select(p => p.Title));
    }

    [Fact]
    public async Task AMissingAnchor_LosesNothing()
    {
        var book = await ReadAsync(
            """<ol><li><a href="b.xhtml#gone">One</a></li><li><a href="d.xhtml#two">Two</a></li></ol>""",
            ("a.xhtml", "<p>Front</p>"), ("b.xhtml", "<p>1b</p>"), ("c.xhtml", "<p>1c</p>"),
            ("d.xhtml", """<p>1d</p><p id="two">2</p>"""));

        Assert.Equal(["a.xhtml: Front", "One: 1b, 1c, 1d", "Two: 2"], Shown(book));
    }

    [Fact]
    public async Task AMissingAnchorAfterAnotherEntry_GetsTheTextThatFollows()
    {
        var book = await ReadAsync(
            """<ol><li><a href="a.xhtml#one">One</a></li><li><a href="a.xhtml#gone">Two</a></li></ol>""",
            ("a.xhtml", """<p id="one">1</p>"""), ("b.xhtml", "<p>2</p>"));

        Assert.Equal(["One: 1", "Two: 2"], Shown(book));
    }

    [Fact]
    public async Task ThreeLevels_LostTextFollowsTheSameRules_AndAFileWithNoEntryIsStillAVolume()
    {
        var book = await ReadAsync(
            """
            <ol>
              <li><a href="a.xhtml#v1">Volume 1</a><ol><li><a href="a.xhtml#p1">Part 1</a><ol>
                <li><a href="b.xhtml#one">One</a></li><li><a href="c.xhtml#two">Two</a></li></ol></li></ol></li>
              <li><a href="e.xhtml#v2">Volume 2</a><ol><li><a href="e.xhtml#p2">Part 2</a><ol>
                <li><a href="e.xhtml#three">Three</a></li></ol></li></ol></li>
            </ol>
            """,
            ("front.xhtml", "<p>Front</p>"),
            ("a.xhtml", """<p>Epigraph</p><p id="v1">V1</p><p id="p1">P1</p>"""),
            ("b.xhtml", """<p id="one">1</p>"""), ("c.xhtml", """<p>1 tail</p><p id="two">2</p>"""),
            ("d.xhtml", "<p>Between</p>"),
            ("e.xhtml", """<p>d tail</p><p id="v2">V2</p><p>About</p><p id="p2">P2</p><p id="three">3</p>"""));

        Assert.Equal(["front.xhtml", "Volume 1", "d.xhtml", "Volume 2"], book.Volumes.Select(v => v.Title));
        // Part 1's own file is its introduction, as before.
        Assert.Equal(
            ["front.xhtml: Front", "Part 1: Epigraph, V1, P1", "One: 1, 1 tail", "Two: 2", "d.xhtml: Between, d tail",
                "Volume 2: V2, About", "Three: P2, 3"],
            Shown(book));
    }

    [Fact]
    public async Task ThreeLevels_AFileWithNoEntryInsideAVolume_JoinsTheChapterBeforeWithTheTextAfterIt()
    {
        var book = await ReadAsync(
            """
            <ol><li><span>Volume</span><ol><li><span>Part</span><ol>
              <li><a href="a.xhtml#one">One</a></li><li><a href="c.xhtml#two">Two</a></li></ol></li></ol></li></ol>
            """,
            ("a.xhtml", """<p id="one">1</p>"""), ("b.xhtml", "<p>Plate</p>"), ("c.xhtml", """<p>tail</p><p id="two">2</p>"""));

        Assert.Equal(["One: 1, Plate, tail", "Two: 2"], Shown(book));
    }

    [Fact]
    public async Task EntriesBelowTheThirdLevel_LoseNoText()
    {
        var book = await ReadAsync(
            """
            <ol><li><span>Volume</span><ol><li><span>Part</span><ol><li><a href="a.xhtml#one">One</a><ol>
              <li><a href="b.xhtml#sub">Sub</a></li></ol></li></ol></li></ol></li></ol>
            """,
            ("a.xhtml", """<p id="one">1</p>"""), ("b.xhtml", """<p>more</p><p id="sub">sub</p>"""));

        Assert.Equal(["One: 1, more, sub"], Shown(book));
    }

    [Fact]
    public async Task GutenbergsLines_StayOut_AndBookTextAroundThemIsKept()
    {
        var book = await ReadAsync(
            """<ol><li><a href="b.xhtml#one">One</a></li><li><a href="d.xhtml#licence">Licence</a></li></ol>""",
            ("a.xhtml", """
                <p>Cover</p><p>The Project Gutenberg eBook of Test</p><p>Title: Test</p>
                <p>*** START OF THE PROJECT GUTENBERG EBOOK TEST ***</p><p>Transcriber's note</p>
                """),
            ("b.xhtml", """<p id="one">1</p>"""),
            ("c.xhtml", "<p>The end</p><p>*** END OF THE PROJECT GUTENBERG EBOOK TEST ***</p><p>Updated editions</p>"),
            ("d.xhtml", """<p>START: FULL LICENSE</p><p id="licence">Licence text</p>"""));

        Assert.Equal(["a.xhtml: Cover, Transcriber's note", "One: 1, The end", "Licence: Licence text"], Shown(book));
    }

    [Fact]
    public async Task AFlatListWithNoAnchors_IsAChapterPerFile()
    {
        var book = await ReadAsync(
            """<ol><li><a href="a.xhtml">One</a></li></ol>""", ("a.xhtml", "<p>1</p>"), ("b.xhtml", "<p>2</p>"));

        Assert.Equal(["a.xhtml: 1", "b.xhtml: 2"], Shown(book));
    }

    // ── entries that share a file (#682) ─────────────────────────────────
    // Under(n, list) puts n more levels above the list.

    [Theory, InlineData(0), InlineData(1)]
    public async Task AParentsIntroduction_StartsAtItsAnchor_AndEndsTheChapterBefore(int levels)
    {
        var book = await ReadAsync(
            Under(levels, """
                <ol><li><a href="a.xhtml#p1">Part 1</a><ol><li><a href="a.xhtml#one">One</a></li></ol></li>
                  <li><a href="a.xhtml#p2">Part 2</a><ol><li><a href="b.xhtml#two">Two</a></li></ol></li></ol>
                """),
            ("a.xhtml", """<p id="p1"><span id="one">1</span></p><h1 id="p2">heading</h1><p>Intro</p>"""),
            ("b.xhtml", """<p id="two">2</p>"""));

        Assert.Equal(["One: 1", "Part 2: heading, Intro", "Two: 2"], Shown(book));
        Assert.Equal(["Part 1", "Part 2"], Assert.Single(book.Volumes).Parts.Select(p => p.Title));
    }

    [Theory, InlineData(0), InlineData(1)]
    public async Task AParentAloneInItsFile_KeepsTheTextBeforeItsAnchor(int levels)
    {
        var book = await ReadAsync(
            Under(levels, """<ol><li><a href="a.xhtml#p">Part</a><ol><li><a href="b.xhtml#one">One</a></li></ol></li></ol>"""),
            ("a.xhtml", """<p>Epigraph</p><p id="p">Intro</p>"""), ("b.xhtml", """<p id="one">1</p>"""));

        Assert.Equal(["Part: Epigraph, Intro", "One: 1"], Shown(book));
    }

    [Theory, InlineData(0), InlineData(1)]
    public async Task AParentWithNoAnchor_EndsWhereItsLaterChildStarts(int levels)
    {
        var book = await ReadAsync(
            Under(levels, """
                <ol><li><a href="a.xhtml">Part</a><ol>
                  <li><a href="b.xhtml">One</a></li><li><a href="a.xhtml#two">Two</a></li></ol></li></ol>
                """),
            ("a.xhtml", """<p>Intro</p><p id="two">2</p>"""), ("b.xhtml", "<p>1</p>"));

        Assert.Equal(["Part: Intro", "One: 1", "Two: 2"], Shown(book));
    }

    [Theory, InlineData(0), InlineData(1), InlineData(2)]
    public async Task OfTwoEntriesWithTheSameLink_TheLaterGetsTheText(int levels)
    {
        var book = await ReadAsync(
            Under(levels, """
                <ol><li><a href="a.xhtml#one">One</a></li><li><a href="a.xhtml#one">One again</a></li>
                  <li><a href="a.xhtml#two">Two</a></li></ol>
                """),
            ("a.xhtml", """<p id="one">1</p><p>1 more</p><p id="two">2</p>"""));

        Assert.Equal(["One again: 1, 1 more", "Two: 2"], Shown(book));
    }

    [Theory, InlineData(0), InlineData(1)]
    public async Task OfTwoFirstSubEntriesWithTheSameLink_TheLaterGetsTheHeadingToo(int levels)
    {
        var book = await ReadAsync(
            Under(levels, """
                <ol><li><a href="a.xhtml#p">Part</a><ol>
                  <li><a href="a.xhtml#one">One</a></li><li><a href="a.xhtml#one">One again</a></li></ol></li></ol>
                """),
            ("a.xhtml", """<h1 id="p">heading</h1><p id="one">1</p>"""));

        Assert.Equal(["One again: heading, 1"], Shown(book));
    }

    [Theory, InlineData(1), InlineData(2)]
    public async Task EntriesWithNoAnchorForOneFile_TheLastGetsTheFile(int levels)
    {
        var book = await ReadAsync(
            Under(levels, """
                <ol><li><a href="a.xhtml">One</a></li><li><a href="a.xhtml">Two</a></li><li><a href="b.xhtml">Three</a></li></ol>
                """),
            ("a.xhtml", "<p>1</p><p>2</p>"), ("b.xhtml", "<p>3</p>"));

        Assert.Equal(["Two: 1, 2", "Three: 3"], Shown(book));
    }

    [Theory, InlineData(0), InlineData(1), InlineData(2)]
    public async Task AMissingAnchor_TakesNothingThatAnotherChapterHas(int levels)
    {
        var book = await ReadAsync(
            Under(levels, """
                <ol><li><a href="a.xhtml#one">One</a></li><li><a href="a.xhtml#gone">Gone</a></li>
                  <li><a href="a.xhtml#two">Two</a></li></ol>
                """),
            ("a.xhtml", """<p id="one">1</p><p id="two">2</p>"""), ("b.xhtml", "<p>3</p>"));

        // In a three-level list a file with no entry is a volume of its own.
        Assert.Equal(levels == 2 ? ["One: 1", "Two: 2", "b.xhtml: 3"] : ["One: 1", "Two: 2, 3"], Shown(book));
    }

    [Theory, InlineData(0), InlineData(1), InlineData(2)]
    public async Task AMissingAnchorListedFirst_StillGetsTheTextNoOtherChapterHas(int levels)
    {
        var book = await ReadAsync(
            Under(levels, """<ol><li><a href="a.xhtml#gone">Gone</a></li><li><a href="a.xhtml#one">One</a></li></ol>"""),
            ("a.xhtml", """<p>0</p><p id="one">1</p>"""));

        Assert.Equal(["Gone: 0", "One: 1"], Shown(book));
    }

    [Theory, InlineData(0), InlineData(1), InlineData(2)]
    public async Task OfTwoMissingAnchorsInOneFile_TheLaterGetsTheFile(int levels)
    {
        var book = await ReadAsync(
            Under(levels, """<ol><li><a href="a.xhtml#gone">One</a></li><li><a href="a.xhtml#lost">Two</a></li></ol>"""),
            ("a.xhtml", "<p>1</p><p>2</p>"));

        Assert.Equal(["Two: 1, 2"], Shown(book));
    }

    [Fact]
    public async Task ThirdLevelChaptersInOneFile_WithAFourthLevelUnderThem_EachGetTheirOwnText()
    {
        var book = await ReadAsync(
            Under(2, """
                <ol><li><a href="a.xhtml#one">One</a><ol><li><a href="a.xhtml#sub1">Sub 1</a></li></ol></li>
                  <li><a href="a.xhtml#two">Two</a><ol><li><a href="a.xhtml#sub2">Sub 2</a></li></ol></li></ol>
                """),
            ("a.xhtml", """<p id="one">1</p><p id="sub1">1.1</p><p id="two">2</p><p id="sub2">2.1</p>"""));

        Assert.Equal(["One: 1, 1.1", "Two: 2, 2.1"], Shown(book));
    }

    [Fact]
    public async Task APartAndAVolumeLeftWithNoText_AreDropped()
    {
        var book = await ReadAsync(
            """
            <ol>
              <li><span>Volume 1</span><ol><li><span>Part 1</span><ol><li><a href="a.xhtml">One</a></li></ol></li></ol></li>
              <li><span>Volume 2</span><ol>
                <li><span>Part 2</span><ol><li><a href="a.xhtml">Two</a></li></ol></li>
                <li><span>Part 3</span><ol><li><a href="a.xhtml">Three</a></li></ol></li></ol></li>
            </ol>
            """,
            ("a.xhtml", "<p>text</p>"));

        Assert.Equal(["Three: text"], Shown(book));
        var volume = Assert.Single(book.Volumes);
        Assert.Equal("Volume 2", volume.Title);
        Assert.Equal("Part 3", Assert.Single(volume.Parts).Title);
    }

    [Fact]
    public async Task AParentAtTheVeryEndOfASharedFile_GetsTheTextOfTheNext()
    {
        var book = await ReadAsync(
            """
            <ol><li><a href="a.xhtml#p1">Part 1</a><ol><li><a href="a.xhtml#one">One</a></li></ol></li>
              <li><a href="a.xhtml#p2">Part 2</a><ol><li><a href="b.xhtml#two">Two</a></li></ol></li></ol>
            """,
            ("a.xhtml", """<p id="p1"><span id="one">1</span></p><div id="p2"></div>"""),
            ("b.xhtml", """<p>Intro</p><p id="two">2</p>"""));

        Assert.Equal(["One: 1", "Part 2: Intro", "Two: 2"], Shown(book));
    }

    [Fact]
    public async Task ANestedChapterThatNeverHadText_Stays()
    {
        var book = await ReadAsync(
            Under(1, """
                <ol><li><a href="a.xhtml#one">One</a></li><li><a href="a.xhtml#two">Two</a></li>
                  <li><a href="b.xhtml">Three</a></li><li><a href="b.xhtml">Four</a></li></ol>
                """),
            ("a.xhtml", """<p id="one"><span id="two">1 and 2</span></p>"""), ("b.xhtml", "<p>4</p>"));

        Assert.Equal(["One: ", "Two: 1 and 2", "Four: 4"], Shown(book));
    }

    // ── entries below the third level (#723) ─────────────────────────────

    [Theory]
    [InlineData("""<a href="b.xhtml#sec">Section</a>""")]
    [InlineData("""<span>Section</span><ol><li><a href="b.xhtml#sec">Subsection</a></li></ol>""")]
    public async Task ADeepEntrysText_IsNotTakenByTheNextPartsIntroduction(string section)
    {
        var book = await ReadAllAsync(
            Under(1, $"""
                <ol><li><span>Part 1</span><ol><li><a href="a.xhtml#one">One</a><ol><li>{section}</li></ol></li></ol></li>
                  <li><a href="b.xhtml#p2">Part 2</a><ol><li><a href="c.xhtml#two">Two</a></li></ol></li></ol>
                """),
            ("a.xhtml", """<p id="one">1</p>"""),
            ("b.xhtml", """<p id="sec">1.1</p><h1 id="p2">heading</h1><p>Intro</p>"""), ("c.xhtml", """<p id="two">2</p>"""));

        Assert.Equal(["One: 1, 1.1", "Part 2: heading, Intro", "Two: 2"], Shown(book));
    }

    [Theory]
    [InlineData("""<a href="b.xhtml#sec">Section</a>""")]
    [InlineData("""<span>Section</span><ol><li><a href="b.xhtml#sec">Subsection</a></li></ol>""")]
    public async Task ADeepEntrysText_IsNotTakenByTheNextChapter(string section)
    {
        var book = await ReadAllAsync(
            Under(2, $"""
                <ol><li><a href="a.xhtml#one">One</a><ol><li>{section}</li></ol></li>
                  <li><a href="b.xhtml#two">Two</a><ol><li><a href="b.xhtml#s2">Section 2</a></li></ol></li></ol>
                """),
            ("a.xhtml", """<p id="one">1</p>"""),
            ("b.xhtml", """<p id="sec">1.1</p><p id="two">2</p><p id="s2">2.1</p>"""));

        Assert.Equal(["One: 1, 1.1", "Two: 2, 2.1"], Shown(book));
    }

    [Fact]
    public async Task ADeepEntryWithNoAnchor_LosesNothing()
    {
        var book = await ReadAllAsync(
            Under(2, """
                <ol><li><a href="a.xhtml">One</a><ol><li><a href="b.xhtml">Section</a></li></ol></li>
                  <li><a href="c.xhtml">Two</a></li></ol>
                """),
            ("a.xhtml", "<p>1</p>"), ("b.xhtml", "<p>1.1</p>"), ("c.xhtml", "<p>2</p>"));

        Assert.Equal(["One: 1, 1.1", "Two: 2"], Shown(book));
    }

    [Fact]
    public async Task AChapterWithSections_DoesNotTakeTheTextBeforeItsAnchor()
    {
        var book = await ReadAllAsync(
            Under(2, """
                <ol><li><a href="a.xhtml#one">One</a></li>
                  <li><a href="b.xhtml#two">Two</a><ol><li><a href="b.xhtml#s2">Section 2</a></li></ol></li></ol>
                """),
            ("a.xhtml", """<p id="one">1</p>"""), ("b.xhtml", """<p>tail</p><p id="two">2</p><p id="s2">2.1</p>"""));

        Assert.Equal(["One: 1, tail", "Two: 2, 2.1"], Shown(book));
    }

    [Theory]
    [InlineData("a", "One: 1, 1.1|Part 2: Epigraph, Intro|Two: 2")]
    [InlineData("b", "One: 1, 1.1, Epigraph|Part 2: Intro|Two: 2")]
    public async Task AParentsIntroduction_KeepsTheTextBeforeItsAnchor_UnlessAnEarlierChapterHasAnEntryInItsFile(
        string sectionFile, string expected)
    {
        const string section = """<p id="sec">1.1</p>""";
        var book = await ReadAllAsync(
            Under(1, $"""
                <ol><li><span>Part 1</span><ol><li><a href="a.xhtml#one">One</a><ol>
                  <li><a href="{sectionFile}.xhtml#sec">Section</a></li></ol></li></ol></li>
                  <li><a href="b.xhtml#p2">Part 2</a><ol><li><a href="c.xhtml#two">Two</a></li></ol></li></ol>
                """),
            ("a.xhtml", $"""<p id="one">1</p>{(sectionFile == "a" ? section : "")}"""),
            ("b.xhtml", $"""{(sectionFile == "b" ? section : "")}<p>Epigraph</p><p id="p2">Intro</p>"""),
            ("c.xhtml", """<p id="two">2</p>"""));

        Assert.Equal(expected.Split('|'), Shown(book));
    }

    // ── nested lists with no anchors (#723) ──────────────────────────────

    [Theory, InlineData(""), InlineData("#one")]
    public async Task TwoLevels_FilesWithNoEntry_AreKept_WithOrWithoutAnAnchor(string anchor)
    {
        var book = await ReadAllAsync(
            $"""
            <ol><li><span>Part</span><ol><li><a href="a.xhtml{anchor}">One</a></li><li><a href="c.xhtml">Two</a></li></ol></li></ol>
            """,
            ("cover.xhtml", "<p>Front</p>"), ("a.xhtml", """<p id="one">1</p>"""), ("b.xhtml", "<p>1 cont</p>"),
            ("c.xhtml", "<p>2</p>"), ("d.xhtml", "<p>2 cont</p>"));

        Assert.Equal(["cover.xhtml: Front", "One: 1, 1 cont", "Two: 2, 2 cont"], Shown(book));
    }

    [Theory]
    [InlineData("<h1>V1 title</h1><p>V1 intro</p>", "Volume 1: V1 title, V1 intro|Part: P title|One: 1")]
    [InlineData("<h1>V1 title</h1>", "Part: V1 title, P title|One: 1")]
    public async Task ThreeLevelsWithNoAnchors_AVolumesOwnFile_IsKept(string volumeFile, string expected)
    {
        var book = await ReadAllAsync(
            """
            <ol><li><a href="a.xhtml">Volume 1</a><ol><li><a href="b.xhtml">Part</a><ol>
              <li><a href="c.xhtml">One</a></li></ol></li></ol></li></ol>
            """,
            ("a.xhtml", volumeFile), ("b.xhtml", "<p>P title</p>"), ("c.xhtml", "<p>1</p>"));

        Assert.Equal(expected.Split('|'), Shown(book));
        Assert.Equal("Volume 1", Assert.Single(book.Volumes).Title);
    }

    [Fact]
    public async Task ANestedListWithNoAnchors_KeepsGutenbergsLinesOut()
    {
        var book = await ReadAsync(
            Under(2, """<ol><li><a href="b.xhtml">One</a></li><li><a href="d.xhtml">Licence</a></li></ol>"""),
            ("a.xhtml", """
                <p>The Project Gutenberg eBook of Test</p><p>*** START OF THE PROJECT GUTENBERG EBOOK TEST ***</p>
                """),
            ("b.xhtml", "<p>1</p>"),
            ("c.xhtml", "<p>The end</p><p>*** END OF THE PROJECT GUTENBERG EBOOK TEST ***</p>"),
            ("d.xhtml", "<p>Licence text</p>"));

        Assert.Equal(["One: 1, The end", "Licence: Licence text"], Shown(book));
    }

    [Theory, InlineData(true), InlineData(false)]
    public async Task ADeepEntry_DoesNotBringInGutenbergsEndLines(bool anchors)
    {
        var book = await ReadAsync(
            Links(anchors, Under(2, """
                <ol><li><a href="a.xhtml#x">One</a><ol><li><a href="b.xhtml#x">Section</a></li></ol></li>
                  <li><a href="c.xhtml#x">Licence</a></li></ol>
                """)),
            ("a.xhtml", """<p id="x">1</p>"""),
            ("b.xhtml", """
                <p id="x">1.1</p><p>*** END OF THE PROJECT GUTENBERG EBOOK TEST ***</p><p>Updated editions</p>
                """),
            ("c.xhtml", """<p id="x">Licence text</p>"""));

        Assert.Equal(["One: 1, 1.1", "Licence: Licence text"], Shown(book));
    }

    // ── files with no entry in a three-level list (#721) ─────────────────
    // Each runs with an anchor on every link, and with none.

    [Theory, InlineData(true), InlineData(false)]
    public async Task ThreeLevels_FilesWithNoEntryInsideAVolume_JoinTheChapterBefore(bool anchors)
    {
        var book = await ReadAllAsync(
            Links(anchors, """
                <ol><li><span>Volume</span><ol>
                  <li><span>Part 1</span><ol><li><a href="a.xhtml#x">One</a></li><li><a href="d.xhtml#x">Two</a></li></ol></li>
                  <li><span>Part 2</span><ol><li><a href="f.xhtml#x">Three</a></li></ol></li></ol></li></ol>
                """),
            ("a.xhtml", """<p id="x">1</p>"""), ("b.xhtml", "<p>1b</p>"), ("c.xhtml", "<p>1c</p>"),
            ("d.xhtml", """<p id="x">2</p>"""), ("e.xhtml", "<p>2e</p>"), ("f.xhtml", """<p id="x">3</p>"""));

        Assert.Equal(["One: 1, 1b, 1c", "Two: 2, 2e", "Three: 3"], Shown(book));
        Assert.Equal(["Part 1", "Part 2"], Assert.Single(book.Volumes).Parts.Select(p => p.Title));
    }

    [Theory]
    [InlineData(true, "", "Part: Plate, 1")]
    [InlineData(false, "", "Part: Plate, 1")]
    [InlineData(true, "<p>V</p>", "Volume: V, Plate|Part: 1")]
    [InlineData(false, "<p>V</p>", "Volume: V, Plate|Part: 1")]
    public async Task ThreeLevels_AFileWithNoEntryBetweenAVolumeAndItsFirstPart_OpensTheVolume(
        bool anchors, string volumeText, string expected)
    {
        var book = await ReadAllAsync(
            Links(anchors, """
                <ol><li><a href="a.xhtml#x">Volume</a><ol><li><a href="c.xhtml#x">Part</a><ol>
                  <li><a href="d.xhtml#x">Two</a></li></ol></li></ol></li></ol>
                """),
            ("a.xhtml", $"""<div id="x">{volumeText}</div>"""), ("b.xhtml", "<p>Plate</p>"),
            ("c.xhtml", """<p id="x">1</p>"""), ("d.xhtml", """<p id="x">2</p>"""));

        Assert.Equal([.. expected.Split('|'), "Two: 2"], Shown(book));
        Assert.Equal("Volume", Assert.Single(book.Volumes).Title);
    }

    [Theory, InlineData(true), InlineData(false)]
    public async Task ThreeLevels_FilesWithNoEntryOutsideTheVolumes_AreVolumesInReadingOrder(bool anchors)
    {
        var book = await ReadAllAsync(
            Links(anchors, """
                <ol>
                  <li><span>Volume 1</span><ol><li><span>Part 1</span><ol><li><a href="b.xhtml#x">One</a></li></ol></li></ol></li>
                  <li><span>Volume 2</span><ol><li><span>Part 2</span><ol><li><a href="e.xhtml#x">Two</a></li></ol></li></ol></li>
                </ol>
                """),
            ("a.xhtml", "<p>before</p>"), ("b.xhtml", """<p id="x">1</p>"""), ("c.xhtml", "<p>between</p>"),
            ("d.xhtml", "<p>between too</p>"), ("e.xhtml", """<p id="x">2</p>"""), ("f.xhtml", "<p>after</p>"));

        Assert.Equal(["a.xhtml", "Volume 1", "c.xhtml", "d.xhtml", "Volume 2", "f.xhtml"], book.Volumes.Select(v => v.Title));
        Assert.Equal(
            ["a.xhtml: before", "One: 1", "c.xhtml: between", "d.xhtml: between too", "Two: 2", "f.xhtml: after"],
            Shown(book));
    }

    [Theory, InlineData(true), InlineData(false)]
    public async Task ThreeLevels_AFileWithNoEntryAroundATopLevelChapter_IsAVolume(bool anchors)
    {
        var book = await ReadAllAsync(
            Links(anchors, """
                <ol>
                  <li><a href="a.xhtml#x">Preface</a></li>
                  <li><span>Volume</span><ol><li><span>Part</span><ol><li><a href="c.xhtml#x">One</a></li></ol></li></ol></li>
                </ol>
                """),
            ("a.xhtml", """<p id="x">0</p>"""), ("b.xhtml", "<p>Plate</p>"), ("c.xhtml", """<p id="x">1</p>"""));

        Assert.Equal(["Preface", "b.xhtml", "Volume"], book.Volumes.Select(v => v.Title));
        Assert.Equal(["Preface: 0", "b.xhtml: Plate", "One: 1"], Shown(book));
    }

    [Fact]
    public async Task ThreeLevels_AVolumeOfAFileWithNoEntry_KeepsGutenbergsLinesOut()
    {
        var book = await ReadAsync(
            Under(2, """<ol><li><a href="b.xhtml">One</a></li></ol>"""),
            ("a.xhtml", """
                <p>The Project Gutenberg eBook of Test</p><p>*** START OF THE PROJECT GUTENBERG EBOOK TEST ***</p><p>Front</p>
                """),
            ("b.xhtml", "<p>1</p>"), ("c.xhtml", "<p>*** END OF THE PROJECT GUTENBERG EBOOK TEST ***</p><p>Licence</p>"));

        Assert.Equal(["a.xhtml: Front", "One: 1"], Shown(book));
    }

    // ── helpers ──────────────────────────────────────────────────────────

    private static string Links(bool anchors, string navList) => anchors ? navList : navList.Replace("#x", "", StringComparison.Ordinal);

    /// <summary>Reads a book of the given files, and checks that each paragraph is in it once, in reading order.</summary>
    private async Task<BookContent> ReadAllAsync(string navList, params (string, string)[] files)
    {
        var book = await ReadAsync(navList, files);
        Assert.Equal((await Reader().ReadFilesAsync(_path)).SelectMany(f => f).Select(p => p.Text), Texts(book));
        return book;
    }

    private static string Under(int levels, string navList) =>
        levels == 0 ? navList : Under(levels - 1, $"<ol><li><span>Level {levels}</span>{navList}</li></ol>");

    private static EpubFileReader Reader() =>
        new(Options.Create(new EpubImportOptions()), NullLogger<EpubFileReader>.Instance);

    private static async Task<BookContent> ReadRepoAsync(string file) =>
        (await Reader().ReadAsync(Path.Combine(SourceTree.Root, "..", file))).Content;

    private async Task<BookContent> ReadAsync(string navList, params (string, string)[] files)
    {
        TestEpub.Write(_path, navList, files);
        return (await Reader().ReadAsync(_path)).Content;
    }

    private static IEnumerable<ChapterContent> Chapters(BookContent book) =>
        book.Volumes.SelectMany(v => v.Parts).SelectMany(p => p.Chapters);

    private static IEnumerable<string> Texts(BookContent book) =>
        Chapters(book).SelectMany(c => c.Paragraphs).Select(p => p.Text);

    private static IEnumerable<string> Shown(BookContent book) =>
        Chapters(book).Select(c => $"{c.Title}: {string.Join(", ", c.Paragraphs.Select(p => p.Text))}");

    [GeneratedRegex(@"^\*\*\* START OF THE PROJECT GUTENBERG EBOOK .*\*\*\*$")]
    private static partial Regex StartLine();

    [GeneratedRegex(@"^\*\*\* END OF THE PROJECT GUTENBERG EBOOK .*\*\*\*$")]
    private static partial Regex EndLine();
}
