using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Read2Me.AppData;
using Read2Me.AppData.Entities;
using Read2Me.AppData.Migrations;
using Read2Me.Tests.Infrastructure;
using Xunit;

namespace Read2Me.Tests.Services
{
    /// <summary>
    /// #687: only Breeze is left, so stored configs of the removed TTS models go. Their Type is stored
    /// as an enum name that no longer exists, so a row left behind would stop its settings page loading.
    /// Rows are seeded with raw SQL, as the previous version stored them.
    /// </summary>
    public class RemoveTtsModelsMigrationTests : AppDbMigrationTestBase
    {
        private const string Breeze = """{"baseUrl":"http://localhost:8004","modelId":"breeze-q8","carrierPrefixEnabled":true,"maxChunkChars":350}""";

        [Theory]
        [InlineData(1, 3)]       // a removed type was active -> the Breeze config with the lowest id
        [InlineData(5, 5)]       // a Breeze config was active -> stays, though another has a lower id
        [InlineData(null, null)] // nothing was active -> nothing becomes active
        public async Task Removed_paragraph_tts_configs_go_with_their_children(int? active, int? expectedActive)
        {
            await SeedAsync(
                Tts(1, "VoxCpm2"), Tts(2, "Chatterbox"), Tts(3, "Breeze", Breeze), Tts(4, "Qwen3Base"), Tts(5, "Breeze", Breeze),
                Step("s1", 1), Step("s2", 2), Step("s3", 3), Step("s4", 4),
                SentenceCase(1), SentenceCase(3),
                Settings(tts: active));

            await using var db = await OpenDbAsync();

            var configs = await db.ParagraphTtsServiceConfigs
                .Include(c => c.SubstitutionSteps).Include(c => c.ToSentenceCaseConfig).OrderBy(c => c.Id).ToListAsync();
            Assert.Equal([3, 5], configs.Select(c => c.Id));
            Assert.All(configs, c => Assert.Equal((ParagraphTtsServiceType.Breeze, Breeze), (c.Type, c.SettingsJson)));
            Assert.Equal("s3", Assert.Single(configs[0].SubstitutionSteps).Id);
            Assert.NotNull(configs[0].ToSentenceCaseConfig);
            Assert.Equal(1, await db.Set<TextSubstitutionStep>().CountAsync());
            Assert.Equal(1, await db.Set<ToSentenceCaseConfig>().CountAsync());
            Assert.Equal(expectedActive, (await db.Settings.SingleAsync()).ActiveParagraphTtsConfigId);
        }

        [Theory]
        [InlineData(1, 3)]
        [InlineData(5, 5)]
        [InlineData(null, null)]
        public async Task Removed_voice_design_configs_go(int? active, int? expectedActive)
        {
            await SeedAsync(
                Design(1, "VoxCpm2"), Design(2, "Qwen3"), Design(3, "Breeze", Breeze), Design(5, "Breeze", Breeze),
                Settings(design: active));

            await using var db = await OpenDbAsync();

            var configs = await db.VoiceDesignServiceConfigs.OrderBy(c => c.Id).ToListAsync();
            Assert.Equal([3, 5], configs.Select(c => c.Id));
            Assert.All(configs, c => Assert.Equal((VoiceDesignServiceType.Breeze, Breeze), (c.Type, c.SettingsJson)));
            Assert.Equal(expectedActive, (await db.Settings.SingleAsync()).ActiveVoiceDesignConfigId);
        }

        [Fact]
        public async Task With_no_Breeze_config_nothing_is_active()
        {
            await SeedAsync(
                Tts(1, "Chatterbox"), Design(1, "Qwen3"),
                Settings(tts: 1, design: 1));

            await using var db = await OpenDbAsync();

            Assert.Empty(await db.ParagraphTtsServiceConfigs.ToListAsync());
            Assert.Empty(await db.VoiceDesignServiceConfigs.ToListAsync());
            var settings = await db.Settings.SingleAsync();
            Assert.Null(settings.ActiveParagraphTtsConfigId);
            Assert.Null(settings.ActiveVoiceDesignConfigId);
        }

        /// <summary>A workspace the previous version set up: Breeze active and VoxCPM2 beside it, in each area.</summary>
        [Fact]
        public async Task A_workspace_seeded_by_the_previous_version_keeps_Breeze_active_in_both_areas()
        {
            await SeedAsync(
                Tts(1, "Breeze", Breeze), Tts(2, "VoxCpm2"), Step("s1", 1), Step("s2", 2), SentenceCase(1), SentenceCase(2),
                Design(1, "Breeze", Breeze), Design(2, "VoxCpm2"),
                Settings(tts: 1, design: 1));

            await using var db = await OpenDbAsync();

            Assert.Equal(1, (await db.ParagraphTtsServiceConfigs.SingleAsync()).Id);
            Assert.Equal(1, (await db.VoiceDesignServiceConfigs.SingleAsync()).Id);
            // The row survives losing its SentenceSplitEnabled column.
            var settings = await db.Settings.SingleAsync();
            Assert.Equal((1, 1), (settings.ActiveParagraphTtsConfigId, settings.ActiveVoiceDesignConfigId));
            Assert.Equal((0.2, 450), (settings.WerThreshold, settings.ChunkPauseMs));
        }

        // --- helpers ---

        private static string Tts(int id, string type, string settings = "{}") =>
            $"INSERT INTO ParagraphTtsServiceConfigs (Id, Name, Type, SettingsJson, EnabledStepIds) VALUES ({id}, 'c{id}', '{type}', '{settings}', '[]')";

        private static string Design(int id, string type, string settings = "{}") =>
            $"INSERT INTO VoiceDesignServiceConfigs (Id, Name, Type, SettingsJson) VALUES ({id}, 'c{id}', '{type}', '{settings}')";

        private static string Step(string id, int configId) =>
            $"INSERT INTO TextSubstitutionSteps (Id, ParagraphTtsServiceConfigId, FromText, ToText, \"Order\") VALUES ('{id}', {configId}, 'a', 'b', 0)";

        private static string SentenceCase(int configId) =>
            $"INSERT INTO ToSentenceCaseConfigs (ParagraphTtsServiceConfigId, ParagraphEnabled, WordEnabled, WordMinLength) VALUES ({configId}, 1, 0, 4)";

        private static string Settings(int? tts = null, int? design = null) =>
            "INSERT INTO Settings (Id, ActiveParagraphTtsConfigId, ActiveVoiceDesignConfigId, WerThreshold, ChunkPauseMs, SentenceSplitEnabled, " +
            "FollowSystemPreference, AttributionSelfConsistency, AudioMaxAttempts, VolumePauseMs, PartPauseMs, ChapterPauseMs, ParagraphPauseMs, PauseMs) " +
            $"VALUES (1, {tts?.ToString() ?? "NULL"}, {design?.ToString() ?? "NULL"}, 0.2, 450, 0, 0, 0, 1, 4000, 3000, 2500, 800, 500)";

        private async Task SeedAsync(params string[] statements)
        {
            await using var before = await OpenDbAtAsync(nameof(RetireNativeTtsServices));
            var conn = (SqliteConnection)before.Database.GetDbConnection();
            if (conn.State != System.Data.ConnectionState.Open) await conn.OpenAsync();
            // Off, so a child left behind shows up here rather than being cascaded away.
            foreach (var sql in statements.Prepend("PRAGMA foreign_keys = OFF"))
            {
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = sql;
                await cmd.ExecuteNonQueryAsync();
            }
        }
    }
}
