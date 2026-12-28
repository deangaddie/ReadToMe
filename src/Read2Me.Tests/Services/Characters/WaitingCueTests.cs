using Xunit;
using Read2Me.Data;
using Read2Me.Data.Entities;
using Read2Me.Services;
using Read2Me.Services.Llm;

namespace Read2Me.Tests.Services.Characters;

/// <summary>
/// Which lines wait for a cue is asked of the database and of a chapter already read: every line must
/// get the same answer from both.
/// </summary>
public class WaitingCueTests
{
    [Fact]
    public void The_queries_and_the_chapter_read_agree_on_every_line()
    {
        var isLine = WaitingCue.IsLineExpression.Compile();
        var hasLabel = WaitingCue.HasScriptLabelExpression.Compile();
        var waiting = 0;
        foreach (var speaker in new[] { "Ada Crane", null })
            foreach (var cue in new[] { null, "", "dry" })
                foreach (var asked in new[] { false, true })
                    foreach (var label in new[] { null, "ADA." })
                    {
                        var stored = new ParagraphItem
                        {
                            CharacterId = speaker is null ? null : Guid.NewGuid(),
                            VoiceInstructions = cue, CueAsked = asked, ScriptLabel = label,
                        };
                        var read = new ContextItem(Guid.NewGuid(), "Mind the rope.", AttributionWire.Dialog,
                            speaker ?? AttributionWire.Unknown, label, Cue: cue, CueAsked: asked);

                        Assert.Equal(isLine(stored), read.WaitsForCue);
                        Assert.Equal(isLine(stored) && hasLabel(stored), read.WaitsForScriptCue);
                        if (read.WaitsForCue) waiting++;
                    }
        // Ada, with a null or an empty cue, never asked: once with a label and once without.
        Assert.Equal(4, waiting);
    }
}
