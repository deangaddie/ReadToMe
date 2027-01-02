using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Read2Me.AppData.Migrations
{
    /// <summary>
    /// ADR 0021: Breeze is the only TTS model, so the stored paragraph-TTS and voice-design configs of
    /// the removed ones go, with the text steps they own. Pure data migration — the schema does not change.
    /// </summary>
    /// <remarks>
    /// Literals, not enum names or settings constants: a migration is frozen at the moment it was
    /// written, and must keep doing the same thing if those names drift later.
    /// </remarks>
    public partial class RemoveTtsModels : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Type is stored as the enum's name.
            const string removedTts = "Type IN ('VoxCpm2', 'Chatterbox', 'Qwen3Base')";
            const string removedDesign = "Type IN ('VoxCpm2', 'Qwen3')";
            const string removedTtsIds = $"SELECT Id FROM ParagraphTtsServiceConfigs WHERE {removedTts}";

            // A deleted config that was active hands over to the Breeze one with the lowest id; MIN over
            // no rows is NULL, so without a Breeze config nothing is active.
            migrationBuilder.Sql(
                "UPDATE Settings SET ActiveParagraphTtsConfigId = (SELECT MIN(Id) FROM ParagraphTtsServiceConfigs WHERE Type = 'Breeze') " +
                $"WHERE ActiveParagraphTtsConfigId IN ({removedTtsIds});");
            migrationBuilder.Sql(
                "UPDATE Settings SET ActiveVoiceDesignConfigId = (SELECT MIN(Id) FROM VoiceDesignServiceConfigs WHERE Type = 'Breeze') " +
                $"WHERE ActiveVoiceDesignConfigId IN (SELECT Id FROM VoiceDesignServiceConfigs WHERE {removedDesign});");

            // Children are deleted explicitly rather than trusting the FK cascade, which only fires
            // when the connection has foreign_keys on.
            migrationBuilder.Sql($"DELETE FROM TextSubstitutionSteps WHERE ParagraphTtsServiceConfigId IN ({removedTtsIds});");
            migrationBuilder.Sql($"DELETE FROM ToSentenceCaseConfigs WHERE ParagraphTtsServiceConfigId IN ({removedTtsIds});");
            migrationBuilder.Sql($"DELETE FROM ParagraphTtsServiceConfigs WHERE {removedTts};");
            migrationBuilder.Sql($"DELETE FROM VoiceDesignServiceConfigs WHERE {removedDesign};");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Irreversible by design: the deleted configs named models the app no longer speaks to.
        }
    }
}
