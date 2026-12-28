using System.Linq.Expressions;
using Read2Me.Data.Entities;

namespace Read2Me.Data
{
    /// <summary>
    /// Which lines still wait for a delivery cue: a speaker other than the narrator, no cue, and no run
    /// has answered for one (<see cref="ParagraphItem.CueAsked"/>, "plain" included). These say only the
    /// cue half: query them over <see cref="NarrationRule.IsDialogExpression"/>, which leaves out the
    /// narrator's lines and the pauses.
    /// </summary>
    public static class WaitingCue
    {
        /// <summary>Any such line of the book.</summary>
        public static readonly Expression<Func<ParagraphItem, bool>> IsLineExpression =
            item => item.CharacterId != null
                 && (item.VoiceInstructions == null || item.VoiceInstructions == "")
                 && !item.CueAsked;

        /// <summary>
        /// Narrows such lines to those under a Script label: what an attribution run over a node also
        /// takes. Query it after <see cref="IsLineExpression"/>.
        /// </summary>
        public static readonly Expression<Func<ParagraphItem, bool>> HasScriptLabelExpression =
            item => item.ScriptLabel != null;
    }
}
