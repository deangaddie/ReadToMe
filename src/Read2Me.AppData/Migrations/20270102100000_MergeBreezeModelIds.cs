using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Read2Me.AppData.Migrations
{
    /// <summary>
    /// #729: the local audio.cpp server lists Breeze once, as <c>breeze</c>, for speech and voice
    /// design, so configs that name either old entry are renamed. Another server keeps its own
    /// server.json, so its configs are left alone, as is any other model id. Pure data migration —
    /// the schema does not change.
    /// </summary>
    /// <remarks>
    /// Literals, not enum names or settings constants: a migration is frozen at the moment it was
    /// written, and must keep doing the same thing if those names drift later.
    /// </remarks>
    public partial class MergeBreezeModelIds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Key casing depends on which form wrote the row; the runtime reads either.
            var onLocalAudioCpp = string.Join(" OR ", new[] { "baseUrl", "BaseUrl" }.Select(key =>
                $"lower(rtrim({Extract(key)}, '/')) IN ('http://localhost:8004', 'http://127.0.0.1:8004')"));

            foreach (var table in new[] { "ParagraphTtsServiceConfigs", "VoiceDesignServiceConfigs" })
            {
                foreach (var key in new[] { "modelId", "ModelId" })
                {
                    migrationBuilder.Sql(
                        $"UPDATE {table} SET SettingsJson = json_set(SettingsJson, '$.{key}', 'breeze') " +
                        $"WHERE {Extract(key)} IN ('breeze-q8', 'breeze-design') AND ({onLocalAudioCpp});");
                }
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Irreversible by design: the two old entries are gone from server.json.
        }

        /// <summary>
        /// The value at <c>$.key</c>, or NULL when absent. The CASE keeps json_extract away from a
        /// malformed blob, which would otherwise abort the whole migration; such a row is skipped.
        /// </summary>
        private static string Extract(string key) =>
            $"(CASE WHEN json_valid(SettingsJson) THEN json_extract(SettingsJson, '$.{key}') END)";
    }
}
