using Read2Me.Core.Models;
using Read2Me.Services.Books;
using Read2Me.TestUtils;
using Xunit;

namespace Read2Me.Tests.Services.Books;

/// <summary>Which paragraphs are read as a script, and what a label takes with it (#696, rules in #674).</summary>
public class ScriptDetectorTests
{
    // ── labels ───────────────────────────────────────────────────────────

    [Theory]
    [InlineData("Q. Did you go into the room?", "Q.", null, "Did you go into the room?")]
    [InlineData("A: I did.", "A:", null, "I did.")]
    [InlineData("Q. [Showing a paper.] Is this it?", "Q.", "[Showing a paper.]", "Is this it?")]
    [InlineData("_Q._ Were you there?", "Q.", null, "Were you there?")]
    [InlineData("ALGERNON. Did you hear what I was playing, Lane?", "ALGERNON.", null, "Did you hear what I was playing, Lane?")]
    [InlineData("ROSALIND: Yes?", "ROSALIND:", null, "Yes?")]
    [InlineData("JUDGE HUNT--The Court orders it.", "JUDGE HUNT--", null, "The Court orders it.")]
    [InlineData("HIGGINS [chuckling] Oh, that’s all right.", "HIGGINS", "[chuckling]", "Oh, that’s all right.")]
    [InlineData("DAGGOO (grimly). None.", "DAGGOO", "(grimly)", "None.")]
    [InlineData("JACK. [Nervously.] Miss Fairfax.", "JACK.", "[Nervously.]", "Miss Fairfax.")]
    [InlineData("1ST NANTUCKET SAILOR. Oh, boys, don’t be sentimental.", "1ST NANTUCKET SAILOR.", null, "Oh, boys, don’t be sentimental.")]
    [InlineData("GWENDOLEN and CECILY [Speaking together.] That is all!", "GWENDOLEN and CECILY", "[Speaking together.]", "That is all!")]
    [InlineData("MRS. PEARCE. Will you tell him?", "MRS. PEARCE.", null, "Will you tell him?")]
    [InlineData("Miss PRISM. I know no one.", "Miss PRISM.", null, "I know no one.")]
    public void ALabel_LeavesTheSpokenText(string paragraph, string label, string? opening, string spoken)
    {
        var speech = Assert.IsType<ScriptSpeech>(InASection(paragraph).Script);

        Assert.Equal(label, speech.Label);
        List<ScriptPart> parts = [new(ScriptPartKind.Spoken, spoken)];
        if (opening is not null) parts.Insert(0, new(ScriptPartKind.OpeningDirection, opening));
        Assert.Equal(parts, speech.Parts);
    }

    [Theory]
    [InlineData("CHAPTER XL. Midnight.")]
    [InlineData("ACT II. The garden at the Manor House.")]
    [InlineData("SCENE. Morning-room in Algernon’s flat.")]
    [InlineData("BOOK I. (Folio), CHAPTER I. (Sperm Whale). This whale, among the English of old.")]
    [InlineData("XIV. The day after that.")]
    [InlineData("1872. The year of the election.")]
    [InlineData("MR. Evarts then rose.")]
    [InlineData("SUSAN B. Anthony was called.")]
    [InlineData("BY MR. EVARTS: Is not the hospital at Old Point?")]
    [InlineData("By Mr. Evarts: Is not the hospital at Old Point?")]
    [InlineData("MY DEAR BOY: All you need tell me of yourself is that you still are.")]
    [InlineData("DEAR SIR: I have the honour.")]
    [InlineData("B. Not one of the two initials.")]
    public void AParagraphThatOnlyLooksLabelled_StaysAsItIs(string paragraph)
    {
        // Printed twice: one plain name alone would not count anyway.
        var found = ScriptDetector.Detect(Blocks([.. Talk, paragraph, .. Talk, paragraph, .. Talk]));

        Assert.Equal(2, found.Count(p => p.Script is null && p.Text == paragraph));
        Assert.Equal(3 * Talk.Length, found.Count(p => p.Script is not null));
    }

    [Fact]
    public void APlainName_CountsInsideASectionOnlyWhenUsedTwice()
    {
        var once = ScriptDetector.Detect(Blocks([.. Talk, "Mr. Evarts: I object.", .. Talk]));
        var twice = ScriptDetector.Detect(Blocks([.. Talk, "Mr. Evarts: I object.", .. Talk, "Mr. Evarts: I object again.", .. Talk]));

        Assert.DoesNotContain(once, p => p.Script?.Label == "Mr. Evarts:");
        Assert.Equal(2, twice.Count(p => p.Script?.Label == "Mr. Evarts:"));
    }

    [Fact]
    public void AnUnlabelledParagraphInASection_IsTheSameParagraph()
    {
        var paragraphs = Blocks([.. Talk, "[Enter _Lane_.]", .. Talk]);

        Assert.Same(paragraphs[Talk.Length], ScriptDetector.Detect(paragraphs)[Talk.Length]);
    }

    // ── a name above its speech ──────────────────────────────────────────

    [Theory]
    [InlineData("BRAM", new string[0])]
    [InlineData("BRAM (O.S.)", new string[0])]
    [InlineData("BRAM (O.C.)", new string[0])]
    [InlineData("BRAM (V.O.)", new string[0])]
    [InlineData("BRAM (CONT'D)", new string[0])]
    [InlineData("BRAM (CONT’D)", new string[0])]
    [InlineData("BRAM (MORE)", new string[0])]
    [InlineData("BRAM (quietly)", new[] { "(quietly)" })]
    [InlineData("BRAM (V.O.) (quietly)", new[] { "(quietly)" })]
    public void ABracketOnTheLabelsLine_IsADirectionUnlessItIsTechnical(string labelLine, string[] directions)
    {
        var speech = Assert.IsType<ScriptSpeech>(InASection($"{labelLine}\nThe oven is cold.").Script);

        Assert.Equal("BRAM", speech.Label);
        Assert.Equal(
            [.. directions.Select(d => new ScriptPart(ScriptPartKind.OpeningDirection, d)), new(ScriptPartKind.Spoken, "The oven is cold.")],
            speech.Parts);
    }

    [Fact]
    public void ALabelAbove_KeepsBothTheBracketOnItsLineAndTheOneBelow()
    {
        var speech = InASection("BRAM (quietly)\n(He sits.)\nThe oven\nis cold.").Script!;

        Assert.Equal(
            [
                new(ScriptPartKind.OpeningDirection, "(quietly)"), new(ScriptPartKind.OpeningDirection, "(He sits.)"),
                new(ScriptPartKind.Spoken, "The oven is cold."),
            ],
            speech.Parts);
    }

    // ── directions inside a speech ───────────────────────────────────────

    [Fact]
    public void SquareBrackets_AreAlwaysDirections()
    {
        var speech = InASection("ALGERNON. Bring me the [Lane goes out.] cucumber sandwiches. [Sits.]").Script!;

        Assert.Equal(
            [
                new(ScriptPartKind.Spoken, "Bring me the"), new(ScriptPartKind.LaterDirection, "[Lane goes out.]"),
                new(ScriptPartKind.Spoken, "cucumber sandwiches."), new(ScriptPartKind.LaterDirection, "[Sits.]"),
            ],
            speech.Parts);
    }

    [Theory]
    [InlineData("JACK. I went twice. [Coughs.] No cucumbers.", "I went twice. [Coughs.] No cucumbers.")]
    [InlineData("JACK. I went [she sighs deeply], twice.", "I went [she sighs deeply], twice.")]
    [InlineData("JACK. I went twice. [Sobs.]", "I went twice. [Sobs.]")]
    [InlineData("JACK. All right [laughing].", "All right [laughing].")]
    [InlineData("JACK. I went (Sighs.) twice.", "I went (Sighs.) twice.")]
    public void ASoundInsideASpeech_StaysInItsText(string paragraph, string spoken) =>
        Assert.Equal([new(ScriptPartKind.Spoken, spoken)], InASection(paragraph).Script!.Parts);

    [Fact]
    public void ASound_StaysWithTheWordsAroundItAndIsADirectionWithoutAny()
    {
        var speech = InASection("JACK. [Sighs.] Yes. [Sits.] [Coughs.] No. [Rises.] [Laughs.] [He groans.]").Script!;

        Assert.Equal(
            [
                new(ScriptPartKind.OpeningDirection, "[Sighs.]"), new(ScriptPartKind.Spoken, "Yes."),
                new(ScriptPartKind.LaterDirection, "[Sits.]"), new(ScriptPartKind.Spoken, "[Coughs.] No."),
                new(ScriptPartKind.LaterDirection, "[Rises.]"), new(ScriptPartKind.LaterDirection, "[Laughs.]"),
                new(ScriptPartKind.LaterDirection, "[He groans.]"),
            ],
            speech.Parts);
    }

    [Fact]
    public void ARoundBracketSound_StaysWhereRoundBracketsAreDirections()
    {
        var found = ScriptDetector.Detect(Blocks([
            "PIP. (Shrinking.) No.", "ALL. (Dancing.) Yes.", "PIP. (Rising.) No.", "ALL. Yes.", "PIP. I (coughs) am (he sits) here."]));

        Assert.Equal(
            [
                new(ScriptPartKind.Spoken, "I (coughs) am"), new(ScriptPartKind.LaterDirection, "(he sits)"),
                new(ScriptPartKind.Spoken, "here."),
            ],
            found[^1].Script!.Parts);
    }

    [Theory]
    [InlineData("HIGGINS. Oh, that’s all right [rising].", "Oh, that’s all right.")]
    [InlineData("HIGGINS. Nonsense! [He sits].", "Nonsense!")]
    [InlineData("LIZA [darting at his face] !!", "!!")]
    public void PunctuationAfterADirection_IsNoLineOfItsOwn(string paragraph, string spoken) =>
        Assert.Equal(spoken, Assert.Single(InASection(paragraph).Script!.Parts, p => p.Kind is ScriptPartKind.Spoken).Text);

    [Theory]
    [InlineData(2, 0, 0, false)]
    [InlineData(3, 0, 0, true)]
    [InlineData(3, 27, 0, true)] // 3 of 30 is the least share
    [InlineData(3, 28, 0, false)]
    [InlineData(3, 0, 1, false)]
    public void RoundBrackets_AreDirectionsOnlyWhereTheSectionUsesThemSo(int opening, int plain, int square, bool directions)
    {
        // The tested speech opens with a round bracket too, so it is one of the opening ones.
        List<string> lines = [];
        for (var i = 0; i < opening - 1; i++) lines.Add($"{Name(i)}. (Rising.) Aye, aye.");
        lines.Add("PIP. (Shrinking.) Jollies? (He crouches.) Lord help such jollies!");
        for (var i = 0; i < plain; i++) lines.Add($"{Name(i)}. Aye, aye.");
        for (var i = 0; i < square; i++) lines.Add($"{Name(i)}. Aye [He sits.] aye.");
        // Five more speeches make even the smallest of these a section.
        if (plain == 0) lines.AddRange(Talk);

        var pip = ScriptDetector.Detect(Blocks([.. lines])).Single(p => p.Script?.Label == "PIP.").Script!;

        Assert.Equal(new ScriptPart(ScriptPartKind.OpeningDirection, "(Shrinking.)"), pip.Parts[0]);
        Assert.Equal(directions ? 4 : 2, pip.Parts.Count);

        static string Name(int i) => i % 2 == 0 ? "TASHTEGO" : "DAGGOO";
    }

    // ── sections ─────────────────────────────────────────────────────────

    [Theory]
    [InlineData("JACK CECILY JACK CECILY", false)] // four speeches
    [InlineData("JACK CECILY JACK CECILY JACK", true)]
    [InlineData("JACK CECILY JACK JACK JACK", false)] // one return
    [InlineData("JACK CECILY JACK CECILY CECILY", true)]
    [InlineData("JACK JACK JACK JACK JACK JACK", false)] // one speaker
    public void ASection_NeedsFiveSpeechesAndTwoReturns(string speakers, bool isScript)
    {
        var paragraphs = Blocks([.. speakers.Split(' ').Select(s => $"{s}. Good morning.")]);

        var found = ScriptDetector.Detect(paragraphs);

        if (isScript) Assert.All(found, p => Assert.NotNull(p.Script));
        else Assert.Same(paragraphs, found);
    }

    [Theory]
    [InlineData(8, true)]
    [InlineData(9, false)]
    public void MoreThanEightUnlabelledParagraphs_EndASection(int between, bool isOneSection)
    {
        // Neither half is enough on its own.
        var paragraphs = Blocks([
            "JACK. One.", "CECILY. Two.", "JACK. Three.", .. Prose(between), "CECILY. Four.", "JACK. Five.", "CECILY. Six."]);

        Assert.Equal(isOneSection ? 6 : 0, ScriptDetector.Detect(paragraphs).Count(p => p.Script is not null));
    }

    [Theory]
    [InlineData(2, true)] // 6 of 8 paragraphs is 75%
    [InlineData(3, false)]
    public void PlainNames_NeedThreeQuartersOfTheChapter(int prose, bool isScript)
    {
        var paragraphs = Blocks([
            .. Prose(prose), "Marta: One.", "Fenn: Two.", "Marta: Three.", "Fenn: Four.", "Marta: Five.", "Fenn: Six."]);

        Assert.Equal(isScript ? 6 : 0, ScriptDetector.Detect(paragraphs).Count(p => p.Script is not null));
    }

    [Theory]
    [InlineData(4, true)]
    [InlineData(3, false)]
    public void ALineUsedOnceAndSetApart_IsNoSpeech(int between, bool isDropped)
    {
        var found = ScriptDetector.Detect(Blocks(["TIME: The Present.", .. Prose(between), .. Talk, .. Prose(between), "CURTAIN: The end."]));

        Assert.Equal(isDropped, found[0].Script is null);
        Assert.Equal(isDropped, found[^1].Script is null);
        Assert.Equal(Talk.Length, found.Skip(1).SkipLast(1).Count(p => p.Script is not null));
    }

    [Fact]
    public void AKnownName_CountsAnywhereInTheChapterButAnInitialDoesNot()
    {
        var found = ScriptDetector.Detect(Blocks([
            .. Talk, "Q. Who?", .. Prose(9), "ALGERNON. Lane!", .. Prose(9), "Q. Is it a question?"]));

        Assert.Single(found, p => p.Script?.Parts[0].Text == "Lane!");
        Assert.Null(found[^1].Script);
    }

    [Fact]
    public void LettersToTwoPeople_AreNoScript()
    {
        var paragraphs = Blocks([
            "MY DEAR BOY: One.", "MY DEAR SIR: Two.", "MY DEAR BOY: Three.", "MY DEAR SIR: Four.", "MY DEAR BOY: Five."]);

        Assert.Same(paragraphs, ScriptDetector.Detect(paragraphs));
    }

    [Fact]
    public async Task MobyDicksCarpenter_IsNoScript()
    {
        // Printed like a play, but one label in the whole chapter.
        var text = await File.ReadAllTextAsync(
            Path.Combine(SourceTree.Root, "Read2Me.Tests", "ScriptTestSet", "texts", "pg2701.txt"));
        var from = text.LastIndexOf("CHAPTER 108.", StringComparison.Ordinal);
        var chapter = text[from..text.LastIndexOf("CHAPTER 109.", StringComparison.Ordinal)];
        Assert.Contains("AHAB (_advancing_).", chapter);
        var paragraphs = Blocks(chapter.ReplaceLineEndings("\n").Split("\n\n", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

        Assert.Same(paragraphs, ScriptDetector.Detect(paragraphs));
    }

    // ── lines ────────────────────────────────────────────────────────────

    [Fact]
    public void LinesWithNoBlankLineBetween_JoinInASectionAndOnlyThere()
    {
        var found = ScriptDetector.Detect(Blocks([
            "Two lines\nof a preface.", .. Prose(9), .. Talk, "LANE. I didn’t think it\npolite to listen, sir.", "[Lane goes\nout.]", .. Talk]));

        Assert.Equal(["Two lines", "of a preface."], found.Take(2).Select(p => p.Text));
        Assert.Contains(found, p => p.Script is { Label: "LANE.", Parts: [{ Text: "I didn’t think it polite to listen, sir." }] });
        var direction = Assert.Single(found, p => p.Text == "[Lane goes out.]");
        Assert.Null(direction.Script);
        Assert.Equal(["[Lane goes", "out.]"], direction.Lines!);
    }

    [Fact]
    public void ABlockWhereTwoSpeakersAlternate_IsOneSpeechPerLabel()
    {
        // Pygmalion, act III.
        var found = ScriptDetector.Detect(Blocks([
            .. Talk, "PICKERING. We’re always talking Eliza.", "HIGGINS. Inventing new Elizas.",
            """
            HIGGINS.    You know, she has the most extraordinary quickness of ear:
            PICKERING.  I assure you, my dear Mrs. Higgins, that girl
            HIGGINS.    just like a parrot. I’ve tried her with every
            PICKERING.  is a genius. She can play the piano quite beautifully
            """.ReplaceLineEndings("\n")]));

        Assert.Equal(
            ["HIGGINS.", "PICKERING.", "HIGGINS.", "PICKERING."], found.Skip(Talk.Length + 2).Select(p => p.Script!.Label));
        Assert.Equal("is a genius. She can play the piano quite beautifully", found[^1].Script!.Parts[0].Text);
    }

    [Fact]
    public void ALabelBesideAFirstLineOfOnlyNames_IsStillTheLabel() =>
        Assert.Equal("JACK.", InASection("JACK. Miss Fairfax\never since I met you I have admired you.").Script!.Label);

    [Fact]
    public void AWrappedLineThatStartsWithAName_StaysInItsSpeech()
    {
        var speech = InASection("ALGERNON. I hope to-morrow you will all come and dine with\nJACK, who is my brother.").Script!;

        Assert.Equal("I hope to-morrow you will all come and dine with JACK, who is my brother.", Assert.Single(speech.Parts).Text);
    }

    [Theory]
    [InlineData("")]
    [InlineData("A Trivial Comedy\n\n")]
    public void ATextWithNoBlankLines_IsReadOneLinePerParagraph(string title)
    {
        var lines = string.Join("\n", Talk.Concat(Talk).Append("[Music.]").Concat(Talk));

        var found = ScriptDetector.Detect(Blocks([.. title.Split("\n\n", StringSplitOptions.RemoveEmptyEntries), lines]));

        Assert.Equal(3 * Talk.Length, found.Count(p => p.Script is not null));
        Assert.Single(found, p => p.Text == "[Music.]");
    }

    [Fact]
    public void LineBreaksOfAnEpub_AreLinesToo()
    {
        ParagraphContent Broken(params string[] lines) => new(string.Join(" ", lines)) { Lines = lines };

        var found = ScriptDetector.Detect([.. Blocks(Talk), Broken("LANE", "Yes, sir."), Broken("JACK. Bunbury?", "ALGERNON. Yes.")]);

        Assert.Equal(["LANE", "JACK.", "ALGERNON."], found.Skip(Talk.Length).Select(p => p.Script!.Label));
    }

    // ── helpers ──────────────────────────────────────────────────────────

    // Enough for a section by itself, with labels no test asks about elsewhere.
    private static readonly string[] Talk =
    [
        "JACK. Good morning.", "ALGERNON. How are you?", "JACK. Very well.", "ALGERNON. What brings you up to town?", "JACK. Oh, pleasure.",
    ];

    private static IEnumerable<string> Prose(int count) => Enumerable.Repeat("The rain had stopped by then.", count);

    private static ParagraphContent InASection(string paragraph)
    {
        var found = ScriptDetector.Detect(Blocks([.. Talk, paragraph, .. Talk]));
        Assert.Equal(2 * Talk.Length + 1, found.Count);
        return found[Talk.Length];
    }

    /// <summary>A text file as the reader gives it: blocks have a blank line between them, and lines are paragraphs.</summary>
    private static List<ParagraphContent> Blocks(IEnumerable<string> blocks) =>
        [.. blocks.SelectMany(b => b.Split('\n').Select((line, i) => new ParagraphContent(line.Trim()) { ContinuesPrevious = i > 0 }))];
}
