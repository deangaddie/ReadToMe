using Read2Me.Data.Enums;

namespace Read2Me.Data.Entities
{
    public class ParagraphItem : IBookEntity
    {
        public Guid Id { get; set; }
        public Guid ParagraphId { get; set; }
        public string Order { get; set; } = string.Empty;
        public ParagraphItemType ItemType { get; set; }
        public string? Text { get; set; }
        public Guid? CharacterId { get; set; }
        public string? VoiceInstructions { get; set; }
        public string? AudioFileName { get; set; }

        /// <summary>
        /// The speaker label as printed in a script (<c>ALGERNON.</c>, <c>Q.</c>), left out of
        /// <see cref="Text"/>. Null when the item was not spoken under one. It never decides the
        /// speaker by itself (ADR 0020).
        /// </summary>
        public string? ScriptLabel { get; set; }

        /// <summary>The script gave the speaker, so no attribution run may change it. Clearing the speaker removes it.</summary>
        public bool SpeakerProtected { get; set; }

        /// <summary>A script direction gave the delivery cue, or the user typed it, so no run may change it. Removing the cue removes it.</summary>
        public bool CueProtected { get; set; }

        /// <summary>A run has answered for the delivery cue, "plain" included: what tells "plain" from "never asked".</summary>
        public bool CueAsked { get; set; }

        public Paragraph Paragraph { get; set; } = null!;
        public Character? Character { get; set; }
    }
}
