using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Read2Me.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddScriptLineMemory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ScriptLabel",
                table: "ParagraphItems",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "SpeakerProtected",
                table: "ParagraphItems",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "CueProtected",
                table: "ParagraphItems",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "CueAsked",
                table: "ParagraphItems",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ScriptLabel",
                table: "ParagraphItems");

            migrationBuilder.DropColumn(
                name: "SpeakerProtected",
                table: "ParagraphItems");

            migrationBuilder.DropColumn(
                name: "CueProtected",
                table: "ParagraphItems");

            migrationBuilder.DropColumn(
                name: "CueAsked",
                table: "ParagraphItems");
        }
    }
}
