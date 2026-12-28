using System.Text.RegularExpressions;
using Read2Me.Core.Models;
using Read2Me.Services.Books;
using Read2Me.TestUtils;
using Xunit;

namespace Read2Me.Tests.Services.UseCases;

/// <summary>
/// The Fountain files of the script test set through the real import, as stored (#702). What each element becomes is
/// FountainReaderTests'.
/// </summary>
public sealed partial class FountainImportTests
{
    private static Task<ImportDump> ImportAsync(string file, ManualReadOptions? splitRules = null) =>
        ImportDump.OfFileAsync(Path.Combine(SourceTree.Root, "Read2Me.Tests", "ScriptTestSet", "written", file), splitRules);

    /// <summary>The chapters, each with its items as <c>LABEL Speaker {cue}: text</c>. An item without a label is the narrator's.</summary>
    private static string Show(ImportDump dump) => string.Join("\n", dump.Sections.Skip(1).SelectMany(s =>
        s.Text.Split('\n').Select(line => line.Split('\t')).Where(cells => cells is ["", _, ..]).Select(cells =>
        {
            var values = cells.Length > 4 ? cells[4] : "";
            var cue = Cue().Match(values) is { Success: true } c ? $" {{{c.Groups[1].Value}}}" : "";
            Assert.Equal(cue.Length > 0, values.Contains("CueProtected=True"));
            if (Label().Match(values) is not { Success: true } label)
            {
                Assert.Equal(("Narrator", ""), (cells[2], values));
                return cells[3];
            }
            Assert.Contains("SpeakerProtected=True", values);
            return $"{label.Groups[1].Value} = {cells[2]}{cue}: {cells[3]}";
        }).Prepend($"# {s.Title}")));

    [Fact]
    public async Task TheLastLoaf_GivesItsNineSpeechesToTheRightSpeakers()
    {
        var dump = await ImportAsync("the-last-loaf.fountain");

        Assert.Equal("""
            # source
            INT. BAKERY - BEFORE DAWN
            Flour hangs in the lamplight. NELL (60s) shapes a loaf. The bell over the door rings.
            (out of breath)
            BRAM = Bram: Are you open?
            NELL = Nell: The door is. I'm not.
            BRAM (CONT'D) = Bram: I only want one loaf. It's for my mother. (He hesitates.) She says yours are the only ones that taste of anything.
            She looks at him.
            (softening)
            NELL = Nell: What's her name?
            (then, quickly)
            NELL = Nell: No. Don't tell me. I'll only like her.
            THE OVEN It ticks as it cools.
            McKay = McKay: Nell! Is that the oven I can hear?
            NELL = Nell: No!
            BRAM = Bram: Yes!
            BRAM = Bram: One loaf, one loaf, my mother's one loaf
            Nell wraps the loaf in paper.
            NELL (O.S.) = Nell: Mind the step.
            EXT. STREET - DAY
            Bram minds the step.
            THE END
            """.ReplaceLineEndings("\n"), Show(dump));
        Assert.Equal(["Bram", "McKay", "Narrator", "Nell"], Characters(dump));
    }

    private const string NightFerry = """
        # <null>
        The harbour clock strikes nine.
        # Act One
        INT. TICKET OFFICE - NIGHT
        A sign reads "NO SAILINGS AFTER NINE". Ada taps the glass. The clerk points at the word "NO".
        ADA = Ada {coldly}: You are still open. (coughs) I can see you.
        (on the radio)
        HANS (on the radio) = Hans: Last call. Last call for the island.
        EXT. SLIPWAY - NIGHT
        ADA (CONT'D) = Ada: Wait!
        (running)
        ADA (CONT'D) = Ada: I have a ticket! (sighs)
        # Act Two
        THE WHEELHOUSE
        HANS (V.O.) = Hans {softly}: She says "wait". They all say wait.
        """;

    [Fact]
    public async Task TheNightFerry_KeepsQuotesSoundsAndTheHighestSections()
    {
        var dump = await ImportAsync("the-night-ferry.fountain");

        Assert.Equal(NightFerry.ReplaceLineEndings("\n"), Show(dump));
        Assert.Equal(["Ada", "Hans", "Narrator"], Characters(dump));
    }

    [Fact]
    public async Task RereadWithSplitRules_StoresTheSameItemsUnderOtherChapters()
    {
        var dump = await ImportAsync("the-night-ferry.fountain", new ManualReadOptions(false, false, null, null,
            new SectionSplitRule(SplitDetectionMode.Prefix, "EXT.")));

        var lines = NightFerry.ReplaceLineEndings("\n").Split('\n').Where(l => !l.StartsWith("# Act")).ToList();
        lines[lines.IndexOf("EXT. SLIPWAY - NIGHT")] = "# EXT. SLIPWAY - NIGHT";
        Assert.Equal(string.Join("\n", lines), Show(dump));
    }

    private static IEnumerable<string> Characters(ImportDump dump) =>
        dump.Sections[0].Text.Split('\n').Where(l => l.StartsWith("character\t", StringComparison.Ordinal)).Select(l => l.Split('\t')[1]);

    [GeneratedRegex(@"[{ ]ScriptLabel=(.*?)(?:; |\}$)")]
    private static partial Regex Label();

    [GeneratedRegex(@"[{ ]VoiceInstructions=(.*?)\}$")]
    private static partial Regex Cue();
}
