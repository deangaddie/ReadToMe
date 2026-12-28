using Read2Me.Core.Models;
using Read2Me.Services.Books;
using Xunit;

namespace Read2Me.Tests.Services.Books;

/// <summary>What each Fountain element becomes (#683). How it is then stored is FountainImportTests'.</summary>
public class FountainReaderTests
{
    private static List<ChapterContent> Chapters(string text) =>
        Assert.Single(Assert.Single(FountainReader.Read(text, "source").Volumes).Parts).Chapters;

    /// <summary>One line per paragraph: <c>LABEL| part | part</c> for a speech, with &lt; an opening and &gt; a later direction.</summary>
    private static string Show(ParagraphContent p) => p.Script is not { } speech
        ? p.Text
        : $"{speech.Label}| " + string.Join(" | ", speech.Parts.Select(part => part.Kind switch
        {
            ScriptPartKind.OpeningDirection => "<" + part.Text,
            ScriptPartKind.LaterDirection => ">" + part.Text,
            _ => part.Text,
        }));

    private static string[] Read(string text) => [.. Chapters(text).SelectMany(c => c.Paragraphs).Select(Show)];

    // ── characters and dialogue ──────────────────────────────────────────

    [Theory]
    [InlineData("BRAM\nAre you open?", "BRAM| Are you open?")]
    [InlineData("  BRAM\n\tAre you open?", "BRAM| Are you open?")]
    [InlineData("@McKay\nNell!", "McKay| Nell!")]
    [InlineData("R2D2\nBeep.", "R2D2| Beep.")]
    [InlineData("**BRAM**\nYes.", "BRAM| Yes.")]
    [InlineData("BRAM\nOne line\nand another.", "BRAM| One line and another.")]
    [InlineData("BRAM\n...", "BRAM| ...")]
    [InlineData("BRAM\n#1 is mine.\n> = !", "BRAM| #1 is mine. > = !")]
    public void ACharacterAndItsDialogue_AreOneSpeech(string text, string speech) => Assert.Equal([speech], Read(text));

    [Theory]
    [InlineData("23\nskidoo.")]
    [InlineData("Bram\nleaves.")]
    [InlineData("INT. BAKERY\nIt is dark.")]
    [InlineData("CUT TO:\nThe street.")]
    [InlineData("He hears\nBANG\nand runs.")]
    [InlineData("BRAM\n\nleaves.")]
    [InlineData("SILENCE")]
    [InlineData("SILENCE\n  \n\nIt lasts.")]
    public void AnyOtherLine_IsNoCharacter(string text) =>
        Assert.All(Chapters(text)[0].Paragraphs, p => Assert.Null(p.Script));

    [Fact]
    public void ABlankLineEndsASpeech_AndALineOfTwoSpacesDoesNot()
    {
        Assert.Equal(["BRAM| One. Two.", "Three."], Read("BRAM\nOne.\n  \nTwo.\n\nThree."));
        Assert.Equal(["BRAM| One. Two.", "Three."], Read("BRAM\r\nOne.\r\n  \r\nTwo.\r\n\r\nThree."));
        Assert.Equal(["BRAM| One.", "Two."], Read("BRAM\nOne.\n \nTwo."));
    }

    // ── extensions and parentheticals ────────────────────────────────────

    [Theory]
    [InlineData("NELL (O.S.)\nHi.", "NELL (O.S.)| Hi.")]
    [InlineData("NELL (O. C.)\nHi.", "NELL (O. C.)| Hi.")]
    [InlineData("NELL (V.O.) (CONT’D)\nHi.", "NELL (V.O.) (CONT’D)| Hi.")]
    [InlineData("NELL (cont'd)\nHi.\n(MORE)", "NELL (cont'd)| Hi.")]
    [InlineData("NELL\n(O.S.)\nHi.", "NELL| Hi.")]
    public void ATechnicalExtension_IsOnlyInTheLabel(string text, string speech) => Assert.Equal([speech], Read(text));

    [Theory]
    [InlineData("HANS (on the radio)\n(softly)\nHi.", "HANS (on the radio)| <(on the radio) | <(softly) | Hi.")]
    [InlineData("NELL\n(softening)\nHi.\n(then, quickly)\nNo.", "NELL| <(softening) | Hi. | >(then, quickly) | No.")]
    [InlineData("BRAM\nIt's hers. (He stops.) She says so.", "BRAM| It's hers. (He stops.) She says so.")]
    [InlineData("BRAM\n(a) or (b), you choose.", "BRAM| (a) or (b), you choose.")]
    [InlineData("BRAM\n(a) or (b)", "BRAM| (a) or (b)")]
    [InlineData("BRAM\n(He nods.)", "BRAM| <(He nods.)")]
    public void OtherBrackets_AreDirectionsOnlyAfterTheNameOrOnTheirOwnLine(string text, string speech) =>
        Assert.Equal([speech], Read(text));

    [Theory]
    [InlineData("Wait!\n(coughs)\nPlease.", "Wait! (coughs) Please.")]
    [InlineData("Wait!\n(She sighs deeply.)", "Wait! (She sighs deeply.)")]
    [InlineData("(sighs)\nWait!", "<(sighs) | Wait!")]
    [InlineData("Wait!\n(He sits.)\n(sighs)", "Wait! | >(He sits.) | >(sighs)")]
    [InlineData("Wait!\n(He sits.)\n(sighs)\nPlease.", "Wait! | >(He sits.) | (sighs) Please.")]
    public void ASoundInsideASpeech_StaysInItsText(string dialogue, string parts) =>
        Assert.Equal([$"ADA| {parts}"], Read($"ADA\n{dialogue}"));

    [Fact]
    public void ACharacterWithNothingToSay_IsNotRead() => Assert.Equal(["Before.", "After."], Read("Before.\n\nNELL\n(MORE)\n\nAfter."));

    [Fact]
    public void DualDialogue_IsTwoSpeechesInFileOrder() =>
        Assert.Equal(["NELL| No!", "BRAM (O.S.)| Yes!"], Read("NELL\nNo!\n\nBRAM (O.S.) ^\nYes!"));

    [Fact]
    public void Lyrics_AreSpokenByTheCharacterOrElseTheNarrator() =>
        Assert.Equal(["BRAM| One loaf, one loaf", "Somebody sings outside"], Read("BRAM\n~One loaf,\n~ one loaf\n\n~Somebody sings outside"));

    // ── what the narrator reads ──────────────────────────────────────────

    [Fact]
    public void Action_JoinsItsLinesAndIsNotSplitOnQuotes()
    {
        var paragraphs = Chapters("The sign says\n    \"CLOSED\".\n\n!THE OVEN\nIt ticks.")[0].Paragraphs;

        Assert.Equal(["The sign says \"CLOSED\".", "THE OVEN It ticks."], paragraphs.Select(p => p.Text));
        Assert.All(paragraphs, p => Assert.True(p.IsNarration));
    }

    [Theory]
    [InlineData("> THE END <", "THE END")]
    [InlineData("INT. BAKERY - DAWN", "INT. BAKERY - DAWN")]
    [InlineData("int./ext. car #12A#", "int./ext. car")]
    [InlineData("**I/E HOUSE #1-A.#**", "I/E HOUSE")]
    [InlineData(".THE WHEELHOUSE #3#", "THE WHEELHOUSE")]
    [InlineData("...and then", "...and then")]
    [InlineData("INTERIOR DECORATORS arrive.", "INTERIOR DECORATORS arrive.")]
    [InlineData("Mind the step to: here", "Mind the step to: here")]
    public void AHeadingOrCentredText_IsReadWithoutItsMarks(string line, string text)
    {
        var paragraph = Assert.Single(Chapters($"{line}\n\n")[0].Paragraphs);
        Assert.Equal((text, true), (paragraph.Text, paragraph.IsNarration));
    }

    [Theory]
    [InlineData("The *old* **oven** _ticks_.", "The old oven ticks.")]
    [InlineData("***All* of** _**it**_.", "All of it.")]
    [InlineData(@"He dials \*69 and \_waits\_.", "He dials *69 and _waits_.")]
    [InlineData(@"\*Not italic\*", "*Not italic*")]
    [InlineData("2 * 3 * 4, *69 then *23, sign ____", "2 * 3 * 4, *69 then *23, sign ____")]
    public void EmphasisMarks_AreRemovedUnlessEscaped(string line, string text)
    {
        Assert.Equal([text], Read(line));
        Assert.Equal([$"BRAM| {text}"], Read($"BRAM\n{line}"));
    }

    // ── what nobody reads ────────────────────────────────────────────────

    [Theory]
    [InlineData("Before.\n\nCUT TO:\n\nAfter.")]
    [InlineData("Before.\n\n> Burn to white.\n\nAfter.")]
    [InlineData("Before.\n\n= He leaves.\n\nAfter.")]
    [InlineData("Before.\n\n===\n\nAfter.")]
    [InlineData("Before. [[Too sentimental?]]\n\nAfter.")]
    [InlineData("Before.\n\n[[A note\nover lines\n  \nand a gap]]\n\nAfter.")]
    [InlineData("Before.\n\n/*\nCAT\nMiaow.\n\n[[ \n*/\n\nAfter.")]
    [InlineData("Title: X\nCredit: by\nNotes:\n    One\n\tTwo\n\nBefore.\n\nAfter.")]
    public void WhatIsNotPartOfTheStory_IsNotRead(string text) => Assert.Equal(["Before.", "After."], Read(text));

    [Fact]
    public void CutTextInsideASpeech_DoesNotEndIt() =>
        Assert.Equal(["BRAM| One. Two. Three."], Read("BRAM\nOne.\n[[Really?]]\nTwo. /* cut\n\nhere */ Three."));

    [Theory]
    [InlineData("FADE IN:\n\nA door.", "FADE IN:")]
    [InlineData("The sign says: Welcome.\n\nA door.", "The sign says: Welcome.")]
    [InlineData("INT. HALL: NIGHT\n\nA door.", "INT. HALL: NIGHT")]
    public void AFirstLineWithAColon_IsNoTitlePageWithoutAKnownKey(string text, string first) =>
        Assert.Equal([first, "A door."], Read(text));

    [Fact]
    public void AnElementRightAfterASynopsisOrSection_StillStartsAfresh() =>
        Assert.Equal(["INT. HALL", "BRAM| Hi."], Read("# One\nINT. HALL #1#\n= He greets.\nBRAM\nHi."));

    // ── chapters ─────────────────────────────────────────────────────────

    private static string[] Show(IEnumerable<ChapterContent> chapters) =>
        [.. chapters.Select(c => $"{c.Title ?? "-"}: {string.Join(" / ", c.Paragraphs.Select(Show))}")];

    [Theory]
    [InlineData("Dark.\n\n# One\n\nA.\n\n## Deeper\n\nB.\n\n# *Two*\n\nC.", "-: Dark.|One: A. / B.|Two: C.")]
    [InlineData("## One\n\nA.\n\n### Deeper\n\n## Two\n\nC.", "One: A.|Two: C.")]
    [InlineData("A.\n\nINT. HALL\n\nB.", "source: A. / INT. HALL / B.")]
    [InlineData("", "source: ")]
    public void TheHighestSections_StartChapters(string text, string chapters) => Assert.Equal(chapters.Split('|'), Show(Chapters(text)));

    private static string[] Split(string text, string prefix) => Show(Assert.Single(Assert.Single(FountainReader.Read(text,
        new ManualReadOptions(HasVolumes: false, HasParts: false, VolumeRule: null, PartRule: null,
            ChapterRule: new(SplitDetectionMode.Prefix, prefix))).Volumes).Parts).Chapters);

    [Fact]
    public void SplitRules_ReplaceTheSections()
    {
        const string text = "# One\n\nPart A\nIt \"rains\".\n\nPARTRIDGE\nPart of me agrees.\n\n## Part B\n\nPart C\n\nEXT. PART D";

        Assert.Equal(["Part A: It \"rains\". / PARTRIDGE| Part of me agrees.", "Part B: ", "Part C: EXT. PART D"], Split(text, "Part"));
        Assert.Equal(["-: Part A It \"rains\". / PARTRIDGE| Part of me agrees. / Part C", "EXT. PART D: "], Split(text, "EXT."));
    }

    [Fact]
    public void SplitRules_SeeEveryLineOfABlock() => Assert.Equal(
        ["-: Dark.", "Part A: ", "Part B: It rains. All day."], Split("Dark.\n\nPart A\nPart B\nIt rains.\nAll day.", "Part"));

    [Fact]
    public void SplitRules_KeepActionWhole() => Assert.All(
        FountainReader.Read("Part A\nIt \"rains\".", new ManualReadOptions(false, false, null, null, new(SplitDetectionMode.Prefix, "Part")))
            .Volumes[0].Parts[0].Chapters.SelectMany(c => c.Paragraphs),
        p => Assert.True(p.IsNarration));

    [Fact]
    public void SplitRules_MayFindPartsInSectionsAndChaptersInSceneHeadings()
    {
        var book = FountainReader.Read("# Act One\n\nINT. HALL #1#\n\nA.\n\n# Act Two\n\nINT. YARD #2#\n\nB.", new ManualReadOptions(
            HasVolumes: false, HasParts: true, VolumeRule: null,
            PartRule: new(SplitDetectionMode.Prefix, "Act"), ChapterRule: new(SplitDetectionMode.Prefix, "INT.")));

        Assert.Equal([("Act One", "INT. HALL"), ("Act Two", "INT. YARD")],
            Assert.Single(book.Volumes).Parts.Select(p => (p.Title, p.Chapters[^1].Title)));
    }
}
