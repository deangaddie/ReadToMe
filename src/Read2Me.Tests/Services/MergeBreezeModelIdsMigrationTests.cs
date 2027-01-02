using Microsoft.EntityFrameworkCore;
using Read2Me.AppData.Migrations;
using Read2Me.Tests.Infrastructure;
using Xunit;

namespace Read2Me.Tests.Services
{
    /// <summary>
    /// #729: server.json lists Breeze once, as <c>breeze</c>, so stored configs on the local audio.cpp
    /// server that name either old entry move to it. Rows are seeded with raw SQL, as older versions stored them.
    /// </summary>
    public class MergeBreezeModelIdsMigrationTests : AppDbMigrationTestBase
    {
        [Theory]
        // Both old ids, in both key casings, at every spelling of the local address.
        [InlineData("""{"baseUrl":"http://localhost:8004","modelId":"breeze-q8","topK":40}""", """{"baseUrl":"http://localhost:8004","modelId":"breeze","topK":40}""")]
        [InlineData("""{"baseUrl":"http://localhost:8004","modelId":"breeze-design"}""", """{"baseUrl":"http://localhost:8004","modelId":"breeze"}""")]
        [InlineData("""{"BaseUrl":"http://127.0.0.1:8004","ModelId":"breeze-q8"}""", """{"BaseUrl":"http://127.0.0.1:8004","ModelId":"breeze"}""")]
        [InlineData("""{"BaseUrl":"HTTP://LocalHost:8004/","ModelId":"breeze-design"}""", """{"BaseUrl":"HTTP://LocalHost:8004/","ModelId":"breeze"}""")]
        [InlineData("""{"BaseUrl":"http://localhost:8004","modelId":"breeze-q8"}""", """{"BaseUrl":"http://localhost:8004","modelId":"breeze"}""")]
        // A custom id, another server and another port are someone's own set-up.
        [InlineData("""{"baseUrl":"http://localhost:8004","modelId":"breeze-q4"}""", null)]
        [InlineData("""{"baseUrl":"http://gpu-box:8004","modelId":"breeze-q8"}""", null)]
        [InlineData("""{"baseUrl":"http://localhost:9004","modelId":"breeze-design"}""", null)]
        // Nothing to rename, or nothing that can be read: skipped, and the migration still completes.
        [InlineData("""{"baseUrl":"http://localhost:8004"}""", null)]
        [InlineData("""{"modelId":"breeze-q8"}""", null)]
        [InlineData("""{"baseUrl":"http://localhost:8004","modelId":"breeze-q8" """, null)]
        [InlineData("""["breeze-q8"]""", null)]
        [InlineData("", null)]
        public async Task Only_an_old_Breeze_id_on_the_local_server_becomes_breeze(string before, string? after)
        {
            await using (var old = await OpenDbAtAsync(nameof(RemoveSentenceSplitEnabled)))
            {
                await old.Database.ExecuteSqlAsync(
                    $"INSERT INTO ParagraphTtsServiceConfigs (Id, Name, Type, SettingsJson, EnabledStepIds) VALUES (1, 'c', 'Breeze', {before}, '[]')");
                await old.Database.ExecuteSqlAsync(
                    $"INSERT INTO VoiceDesignServiceConfigs (Id, Name, Type, SettingsJson) VALUES (1, 'c', 'Breeze', {before})");
            }

            await using var db = await OpenDbAsync();

            Assert.Equal(after ?? before, (await db.ParagraphTtsServiceConfigs.SingleAsync()).SettingsJson);
            Assert.Equal(after ?? before, (await db.VoiceDesignServiceConfigs.SingleAsync()).SettingsJson);
        }
    }
}
