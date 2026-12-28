using Read2Me.Core.Models;
using Read2Me.Services.Books;
using Xunit;

namespace Read2Me.Tests.Services.Books;

/// <summary>Which headings of a text file start chapters (#698, decided in #686).</summary>
public class ScriptActsTests
{
    // ── what a heading is ────────────────────────────────────────────────

    [Theory]
    [InlineData("ACT I")]
    [InlineData("ACT I.")]
    [InlineData("ACT ONE")]
    [InlineData("ACT 1")]
    [InlineData("Act 1")]
    [InlineData("ACT XIV")]
    [InlineData("FIRST ACT")]
    [InlineData("THE FIRST ACT.")]
    [InlineData("ACT THE FIRST")]
    [InlineData("Act First")]
    [InlineData("ACT I. Algernon Moncrieff’s Flat in Half-Moon Street, W.")]
    [InlineData("ACT I The Garden at the Manor House")]
    [InlineData("ACT ONE--A garden")]
    [InlineData("Act I. A garden")]
    [InlineData("FIRST ACT. A garden")]
    public void AnActHeading_BecomesTheTitleAndLeavesTheText(string heading)
    {
        var chapters = Read("A Comedy", heading, Talk());

        Assert.Equal([null, heading], chapters.Select(c => c.Title));
        Assert.Equal(["A Comedy"], chapters[0].Paragraphs.Select(p => p.Text));
        Assert.Equal(Speeches(5), chapters[1].Paragraphs.Select(p => p.Script?.Label));
    }

    [Fact]
    public void ItalicMarks_AreNoPartOfTheTitle() =>
        Assert.Equal(["ACT I."], Read("_ACT I._", Talk()).Select(c => c.Title));

    [Theory]
    [InlineData("ACT DROP")]
    [InlineData("ACTS I AND II")]
    [InlineData("END OF ACT I")]
    [InlineData("ACT ILL")]
    [InlineData("Act I saw with my own eyes.")]
    [InlineData("First act of kindness that day.")]
    [InlineData("The last words of\nACT I")]
    public void AnyOtherLine_StartsNoChapter(string text) =>
        Assert.Equal(["the-play"], Read(text, Talk()).Select(c => c.Title));

    // ── which headings count ─────────────────────────────────────────────

    [Fact]
    public void AContentsList_StartsNoChapters()
    {
        var chapters = Read("A Comedy", "ACT I. A garden.", "ACT II. A flat.", "ACT I", Talk(), "ACT II", Talk());

        Assert.Equal([null, "ACT I", "ACT II"], chapters.Select(c => c.Title));
        Assert.Equal(["A Comedy", "ACT I. A garden.", "ACT II. A flat."], chapters[0].Paragraphs.Select(p => p.Text));
    }

    [Fact]
    public void AContentsListWithoutBlankLines_StaysAsItIs()
    {
        var chapters = Read("ACT I\nACT II", "ACT I", Talk(), "ACT II", Talk());

        Assert.Equal([null, "ACT I", "ACT II"], chapters.Select(c => c.Title));
        Assert.Equal(["ACT I", "ACT II"], chapters[0].Paragraphs.Select(p => p.Text));
    }

    [Theory]
    [InlineData("ACT V")]
    [InlineData("Act 5. A street.")]
    public void AnInductionAfterTheContentsList_IsNotItsLastAct(string last)
    {
        // The Taming of the Shrew: speeches stand between the contents list and the first act.
        var chapters = Read("Contents", "INDUCTION", "ACT IV", last, "INDUCTION", Talk(), "ACT IV", Talk(), "ACT V", Talk());

        Assert.Equal([null, "ACT IV", "ACT V"], chapters.Select(c => c.Title));
        Assert.Equal(5, chapters[0].Paragraphs.Count(p => p.Script is not null));
    }

    [Fact]
    public void TwoPlaysInOneFile_KeepTheirActs()
    {
        string[] play = ["ACT I", "ACT II", "ACT I", Talk(), "ACT II", Talk()];

        Assert.Equal([null, "ACT I", "ACT II", "ACT I", "ACT II"], Read([.. play, .. play]).Select(c => c.Title));
    }

    [Theory]
    [InlineData(4, false)]
    [InlineData(5, true)]
    public void AnAct_NeedsFiveSpeeches(int speeches, bool starts)
    {
        var chapters = Read("ACT I", Talk(), "ACT II", Talk(speeches), "ACT III", Talk());

        Assert.Equal(starts ? ["ACT I", "ACT II", "ACT III"] : ["ACT I", "ACT III"], chapters.Select(c => c.Title));
        if (starts) return;
        // The short act stays in the chapter before it, heading included, and its speeches are still speeches.
        Assert.Equal([.. Speeches(5), null, .. Speeches(4)], chapters[0].Paragraphs.Select(p => p.Script?.Label));
        Assert.Equal("ACT II", chapters[0].Paragraphs[5].Text);
    }

    [Fact]
    public void ScenesOfAnAct_AreRead()
    {
        var chapters = Read("ACT I", "SCENE I. A garden", Talk(), "SCENE II.", Talk(), "ACT II", "SCENE I", Talk());

        Assert.Equal(["ACT I", "ACT II"], chapters.Select(c => c.Title));
        Assert.Equal(["SCENE I. A garden", "SCENE II."], chapters[0].Paragraphs.Where(p => p.Script is null).Select(p => p.Text));
    }

    [Fact]
    public void WithoutActs_NumberedScenesStartChapters()
    {
        var chapters = Read("SCENE I. A garden", Talk(), "SCENE", Talk(), "SCENE II.\nA flat.", Talk());

        Assert.Equal(["SCENE I. A garden", "SCENE II."], chapters.Select(c => c.Title));
        Assert.Contains(chapters[0].Paragraphs, p => p.Text == "SCENE");
        Assert.Equal("A flat.", chapters[1].Paragraphs[0].Text);
    }

    [Fact]
    public void AnOrdinaryText_IsOneChapterWithItsLinesAsTheyWere()
    {
        var file = File("ACT I", "It was raining\nin Covent Garden.", "ACT II", "The rain had stopped.");

        var chapter = Assert.Single(Chapters(ScriptDetector.DetectInTextFile(file)));

        Assert.Same(Chapters(file)[0], chapter);
    }

    // ── the text around a heading ────────────────────────────────────────

    [Theory]
    [InlineData("ACT I")]
    [InlineData("FIRST ACT")]
    public void TextOnTheLineAfterTheHeading_IsTheFirstParagraph(string heading)
    {
        var chapters = Read($"{heading}\nMorning-room in Algernon’s flat.\nThe room is furnished.", Talk());

        Assert.Equal([heading], chapters.Select(c => c.Title));
        Assert.Null(chapters[0].Paragraphs[0].Script);
        Assert.Equal("Morning-room in Algernon’s flat. The room is furnished.", chapters[0].Paragraphs[0].Text);
        Assert.Equal(6, chapters[0].Paragraphs.Count);
    }

    [Theory]
    [InlineData("ACT I. A room furnished comfortably, but not\nextravagantly.", "ACT I. A room furnished comfortably, but not extravagantly.", null)]
    [InlineData("ACT I. A room furnished comfortably, but not\nextravagantly. A door\nto the right.", "ACT I. A room furnished comfortably, but not extravagantly.", "A door to the right.")]
    [InlineData("ACT I. The garden of Mr. Hale, at the end of the long and\nLeafy Lane. Evening.", "ACT I. The garden of Mr. Hale, at the end of the long and Leafy Lane.", "Evening.")]
    [InlineData("ACT I. A room furnished comfortably, but not\nextravagantly", "ACT I. A room furnished comfortably, but not extravagantly", null)]
    [InlineData("ACT I. A garden\nMorning.", "ACT I. A garden", "Morning.")]
    [InlineData("ACT I. A garden.\na bench stands in it.", "ACT I. A garden.", "a bench stands in it.")]
    public void AHeadingWrappedOverTwoLines_IsReadToItsFullStop(string text, string title, string? rest)
    {
        var chapter = Assert.Single(Read(text, Talk()));

        Assert.Equal(title, chapter.Title);
        Assert.Equal(rest is null ? [] : [rest], chapter.Paragraphs.Where(p => p.Script is null).Select(p => p.Text));
        Assert.Equal(5, chapter.Paragraphs.Count(p => p.Script is not null));
    }

    [Fact]
    public void AWrappedHeadingEndsAtASpeech()
    {
        var chapter = Assert.Single(Read("ACT I. A room furnished comfortably, but not\nJACK. Good evening.", Talk()));

        Assert.Equal("ACT I. A room furnished comfortably, but not", chapter.Title);
        Assert.Equal(6, chapter.Paragraphs.Count(p => p.Script is not null));
    }

    [Fact]
    public void ASpeechOnTheLineAfterTheHeading_IsASpeech()
    {
        var chapters = Read("ACT I\nJACK.\nGood evening.", Talk());

        Assert.Equal(["JACK.", .. Speeches(5)], chapters[0].Paragraphs.Select(p => p.Script?.Label));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(12)] // further than a section reaches by itself
    public void LinesBetweenTheHeadingAndTheFirstSpeech_Join(int paragraphs)
    {
        string[] scene = [.. Enumerable.Repeat("The room is luxuriously\nfurnished.", paragraphs)];

        var chapters = Read(["Two lines\nof a preface.", "ACT I", .. scene, Talk(), "ACT II", .. scene, Talk()]);

        Assert.Equal(["Two lines", "of a preface."], chapters[0].Paragraphs.Select(p => p.Text));
        foreach (var act in chapters.Skip(1))
        {
            Assert.Equal(paragraphs + 5, act.Paragraphs.Count);
            Assert.All(act.Paragraphs.Take(paragraphs), p => Assert.Equal("The room is luxuriously furnished.", p.Text));
        }
    }

    [Fact]
    public void WithoutBlankLines_EachHeadingLineStillCounts()
    {
        var text = string.Join("\n", "ACT I", Talk().Replace("\n\n", "\n"), "ACT II", Talk().Replace("\n\n", "\n"));

        Assert.Equal(["ACT I", "ACT II"], Read(text).Select(c => c.Title));
    }

    // ── helpers ──────────────────────────────────────────────────────────

    private static string Talk(int speeches = 5) =>
        string.Join("\n\n", Speeches(speeches).Select(label => $"{label} Good morning."));

    private static IEnumerable<string> Speeches(int count) =>
        Enumerable.Range(0, count).Select(i => i % 2 == 0 ? "JACK." : "ALGERNON.");

    private static List<ChapterContent> Read(params string[] blocks) => Chapters(ScriptDetector.DetectInTextFile(File(blocks)));

    private static List<ChapterContent> Chapters(BookContent book) => Assert.Single(Assert.Single(book.Volumes).Parts).Chapters;

    /// <summary>A text file as the reader gives it, with a blank line between the blocks.</summary>
    private static BookContent File(params string[] blocks) => new([new("Volume 1", [new(null, [new("the-play",
        [.. blocks.SelectMany(b => b.Split("\n\n")).SelectMany(b => b.Split('\n')
            .Select((line, i) => new ParagraphContent(line) { ContinuesPrevious = i > 0 }))])])])]);
}
