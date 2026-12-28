using System.Text.Json;
using Read2Me.Services.Books;
using Read2Me.TestUtils;
using Xunit;

namespace Read2Me.Tests.Services.Books;

/// <summary>Which opening directions are only about delivery (#675), against directions sorted by hand.</summary>
public class ScriptDirectionTests
{
    /// <summary>The numbers of the prototype. The rules were written on the first file and never saw the second.</summary>
    [Theory]
    [InlineData("openings.json", 265, 216, 280, 0)]
    [InlineData("openings-unseen.json", 131, 106, 169, 2)]
    public async Task DirectionsSortedByHand_AreSortedAlike(string file, int delivery, int atLeast, int others, int atMost)
    {
        var kinds = JsonSerializer.Deserialize<Dictionary<string, string>>(await File.ReadAllTextAsync(
            Path.Combine(SourceTree.Root, "Read2Me.Tests", "ScriptTestSet", file)))!;
        var ofDelivery = kinds.Where(k => k.Value == "delivery").Select(k => k.Key).ToList();
        var ofOthers = kinds.Keys.Except(ofDelivery).ToList();
        Assert.Equal((delivery, others), (ofDelivery.Count, ofOthers.Count));

        var missed = ofDelivery.Where(d => ScriptDirection.CueOf(d) is null).ToList();
        var wrong = ofOthers.Where(d => ScriptDirection.CueOf(d) is not null).ToList();

        Assert.True(delivery - missed.Count >= atLeast, "Read aloud: " + string.Join(" ", missed));
        Assert.True(wrong.Count <= atMost, "Made a cue: " + string.Join(" ", wrong));
    }

    [Theory]
    [InlineData("[Languidly.]", "Languidly")]
    [InlineData("(grimly)", "grimly")]
    [InlineData("[With a sigh.]", "With a sigh")]
    [InlineData("[Laughing.]", "Laughing")]
    [InlineData("[In a severe, judicial voice.]", "In a severe, judicial voice")]
    [InlineData("[Gravely, but with great tenderness.]", "Gravely, but with great tenderness")]
    public void Delivery_IsACueWordedAsPrinted(string direction, string cue) =>
        Assert.Equal(cue, ScriptDirection.CueOf(direction));

    [Theory]
    [InlineData("[Quite politely, rising.]")]
    [InlineData("[To Jack.]")]
    [InlineData("[After a pause.]")]
    [InlineData("(Outside)")]
    [InlineData("[Suddenly.]")]
    [InlineData("[With a scornful smile.]")] // a part of the body
    [InlineData("[Gravely, hat in hand.]")] // a prop
    [InlineData("[]")]
    [InlineData("[_Beneath._]")] // Hamlet
    [InlineData("[Later.]")]
    [InlineData("[Tomorrow night.]")]
    [InlineData("[Upstage.]")]
    [InlineData("[Off-stage.]")]
    [InlineData("[Upstairs.]")]
    [InlineData("[Elsewhere.]")]
    [InlineData("[Nearby.]")]
    [InlineData("[Unseen.]")]
    [InlineData("[Asleep.]")]
    [InlineData("[Music.]")]
    [InlineData("[Thunder.]")]
    [InlineData("[Curtain.]")]
    [InlineData("[Blackout.]")]
    public void AnythingElse_IsNoCue(string direction) => Assert.Null(ScriptDirection.CueOf(direction));

    [Fact]
    public void ADirectionOver80Characters_IsNoCue()
    {
        const string eighty = "Gravely, sadly, tenderly, solemnly, earnestly, mournfully, wearily and patiently";
        Assert.Equal(80, eighty.Length);

        Assert.Equal(eighty, ScriptDirection.CueOf($"[{eighty}.]"));
        Assert.Null(ScriptDirection.CueOf($"[{eighty.Replace("sadly", "gladly")}.]"));
    }
}
