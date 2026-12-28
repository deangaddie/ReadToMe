using System.Text.RegularExpressions;

namespace Read2Me.Services.Text
{
    /// <summary>
    /// A bracketed note that is only a sound the TTS performs: a laugh, chuckle, sigh, sob, cough or
    /// gasp, the ones heard in the #684 listening test. The one definition of "only a sound". When
    /// unsure the answer is no, because an ordinary aside in brackets is spoken.
    /// </summary>
    public static partial class SoundNote
    {
        /// <summary>
        /// Whether <paramref name="note"/> (with or without its brackets) is only a sound. A pronoun
        /// in front and words of degree around it are allowed: "She sighs deeply.", "almost sobbing".
        /// </summary>
        public static bool IsOnlySound(string note) =>
            OnlySound().IsMatch(string.Join(' ', Word().Matches(note).Select(m => m.Value)));

        /// <summary>
        /// The bracketed sounds in <paramref name="text"/>, brackets included, in order. Nothing may change them on
        /// their way to the TTS, or it reads the word out instead of making the sound.
        /// </summary>
        public static IReadOnlyList<Range> NotesIn(string text) =>
            [.. Bracketed().Matches(text).Where(m => IsOnlySound(m.Groups["note"].Value))
                .Select(m => (m.Groups["note"].Index - 1)..(m.Index + m.Length))];

        /// <summary>
        /// The two texts the accuracy check compares: <paramref name="text"/> without its bracketed
        /// sounds, and <paramref name="transcript"/> without those Whisper noted, which may also stand
        /// between asterisks. When that would leave either side without a word, both come back as given.
        /// </summary>
        public static (string Text, string Transcript) StripForComparison(string text, string transcript)
        {
            var strippedText = Strip(text, Bracketed());
            var strippedTranscript = Strip(transcript, BracketedOrStarred());
            return Word().IsMatch(strippedText) && Word().IsMatch(strippedTranscript)
                ? (strippedText, strippedTranscript)
                : (text, transcript);
        }

        private static string Strip(string text, Regex notes)
        {
            var stripped = notes.Replace(text, m =>
            {
                if (!IsOnlySound(m.Groups["note"].Value))
                    return m.Value;
                // The match took the space before the note. Put one back only if two words would join.
                var end = m.Index + m.Length;
                return end < text.Length && char.IsLetterOrDigit(text[end]) ? " " : "";
            });
            return stripped.Length == text.Length ? text : stripped.Trim();
        }

        [GeneratedRegex(@"[\p{L}\p{N}'’]+")]
        private static partial Regex Word();

        [GeneratedRegex(@"\s*(?:\[(?<note>[^\[\]]*)\]|\((?<note>[^()]*)\))")]
        private static partial Regex Bracketed();

        [GeneratedRegex(@"\s*(?:\[(?<note>[^\[\]]*)\]|\((?<note>[^()]*)\)|\*(?<note>[^*]*)\*)")]
        private static partial Regex BracketedOrStarred();

        // Third person only: "(I laugh)" and "(you laugh)" are narration, not a direction.
        // Present tense only, for the same reason.
        private const string Degree =
            "(?:a little|a bit|slightly|somewhat|rather|quite|very|so|almost|nearly|half|still|again" +
            "|deeply|heavily|heartily|loudly|softly|quietly|gently|lightly)";

        [GeneratedRegex(
            "^(?:(?:he|she|they|it) )?(?:" + Degree + " )*" +
            "(?:laugh(?:s|ing|ter)?|chuckl(?:e|es|ing)|sigh(?:s|ing)?|sob(?:s|bing)?|cough(?:s|ing)?|gasp(?:s|ing)?)" +
            "(?: " + Degree + ")*$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
        private static partial Regex OnlySound();
    }
}
