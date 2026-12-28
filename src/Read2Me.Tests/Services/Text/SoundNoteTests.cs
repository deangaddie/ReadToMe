using Read2Me.Services.Audio;
using Read2Me.Services.Text;
using Xunit;

namespace Read2Me.Tests.Services.Text
{
    public class SoundNoteTests
    {
        private static double Wer(string text, string transcript)
        {
            var (t, h) = SoundNote.StripForComparison(text, transcript);
            return new WerComparer().Compute(t, h);
        }

        [Theory]
        [InlineData("Laughs.")]
        [InlineData("laughter")]
        [InlineData("He laughs.")]
        [InlineData("Laughs heartily.")]
        [InlineData("Chuckling")]
        [InlineData("They chuckle.")]
        [InlineData("chuckles softly")]
        [InlineData("Sighs.")]
        [InlineData("She sighs deeply.")]
        [InlineData("sighing a little")]
        [InlineData("Sobs.")]
        [InlineData("almost sobbing")]
        [InlineData("she sobs")]
        [InlineData("Coughs.")]
        [InlineData("He coughs again.")]
        [InlineData("coughing slightly")]
        [InlineData("Gasps.")]
        [InlineData("she gasps")]
        [InlineData("half-gasping")]
        [InlineData("_Coughs._")]
        public void OnlyASound_IsLeftOut_InEitherBracketShape(string note)
        {
            Assert.True(SoundNote.IsOnlySound(note));
            Assert.True(SoundNote.IsOnlySound($"[{note}]"));
            Assert.Equal(0.0, Wer($"I am glad. [{note}] I went twice.", "I am glad. I went twice."));
            Assert.Equal(0.0, Wer($"I am glad. ({note}) I went twice.", "I am glad. I went twice."));
        }

        [Theory]
        [InlineData("(whispering)")]
        [InlineData("(groans)")]
        [InlineData("[Sinks into a chair.]")]
        [InlineData("(he sighs and sits)")]
        [InlineData("(he laughed)")]
        [InlineData("(I laugh)")]
        [InlineData("(laughs at him)")]
        [InlineData("(not laughing)")]
        [InlineData("(very softly)")]
        [InlineData("()")]
        public void AnythingElseInBrackets_IsStillChecked(string note)
        {
            Assert.False(SoundNote.IsOnlySound(note));

            var text = $"I am glad. {note} I went twice.";

            Assert.Equal((text, "I am glad."), SoundNote.StripForComparison(text, "I am glad."));
        }

        [Theory]
        [InlineData("[laughs]")]
        [InlineData("(LAUGHTER)")]
        [InlineData("*cough*")]
        [InlineData("*sighs deeply*")]
        public void ASoundWhisperNoted_IsLeftOutOfTheTranscript(string note)
        {
            Assert.Equal(0.0, Wer("I am glad. I went twice.", $"I am glad. {note} I went twice."));
        }

        [Theory]
        [InlineData("*groans*")]
        [InlineData("[Music]")]
        public void AnyOtherNoteInTheTranscript_StillCounts(string note)
        {
            // One inserted word against five.
            Assert.Equal(0.2, Wer("I went down there twice.", $"I went down {note} there twice."));
        }

        [Fact]
        public void AsterisksInTheItemsText_AreNotABracketShape()
        {
            Assert.Equal(("He *coughs* twice.", "He twice."),
                SoundNote.StripForComparison("He *coughs* twice.", "He twice."));
        }

        [Fact]
        public void TwoNotesInOneLine_AreBothLeftOut()
        {
            Assert.Equal(("I am glad. I went twice.", "I am glad. I went twice."),
                SoundNote.StripForComparison(
                    "[Coughs.] I am glad. (She sighs.) I went twice.",
                    "*cough* I am glad. I went twice. [sighs]"));
        }

        [Fact]
        public void ANoteBetweenTwoWords_DoesNotJoinThem()
        {
            Assert.Equal(("so glad, sir", "so glad, sir"),
                SoundNote.StripForComparison("so[laughs]glad [laughs], sir", "so glad, sir"));
        }

        [Theory]
        [InlineData("[Coughs.]", "coughs")]
        [InlineData("[Coughs.]", "[coughs]")]
        [InlineData("[Coughs.] Well.", "*cough*")]
        public void WhenASideWouldBeEmpty_BothAreComparedAsGiven(string text, string transcript)
        {
            Assert.Equal((text, transcript), SoundNote.StripForComparison(text, transcript));
        }

        [Theory]
        [InlineData("alpha beta gamma delta epsilon", "alpha beta XXXX delta epsilon", 0.2)]
        [InlineData("She laughs and sighs.", "She laughs.", 0.5)]
        [InlineData("  105 cats ", "one hundred and five cats", 0.0)]
        [InlineData("Hello", "", 1.0)]
        [InlineData("", "something here", 1.0)]
        [InlineData("", "", 0.0)]
        public void WithoutBracketsOrAsterisks_NothingChanges(string text, string transcript, double wer)
        {
            Assert.Equal((text, transcript), SoundNote.StripForComparison(text, transcript));
            Assert.Equal(wer, Wer(text, transcript));
        }
    }
}
