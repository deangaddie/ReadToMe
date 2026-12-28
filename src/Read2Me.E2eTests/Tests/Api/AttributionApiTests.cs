using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Read2Me.Data;
using Read2Me.E2eTests.Infrastructure;
using Read2Me.E2eTests.Infrastructure.FakeAi;

namespace Read2Me.E2eTests.Tests.Api;

/// <summary>
/// Attribution over HTTP: enqueue a chapter, poll the queue, read the per-paragraph
/// resolution — the same flow the UI drives, minus the UI.
/// </summary>
public class AttributionApiTests(E2eAppFixture app) : IClassFixture<E2eAppFixture>
{
    private static readonly HttpClient Http = new();

    [Fact]
    public async Task Enqueue_poll_and_read_resolution()
    {
        var folder = $"api-attr-{Guid.NewGuid():N}";
        var builder = await app.SeedProjectAsync(folder, "Attr Api Book", "Author", characterName: "Alice");
        app.FakeAi.LlmReply = p => FakeAiResponses.AttributionReply(p, "Alice");
        var chapterId = builder.ChapterId("ch1");
        var paragraphId = builder.ParagraphId("p2");

        var enqueue = await Http.PostAsJsonAsync(
            $"{app.BaseUrl}/api/projects/{folder}/attribution/enqueue",
            new { level = "Chapter", nodeId = chapterId, unprocessedOnly = true });
        Assert.Equal(HttpStatusCode.Accepted, enqueue.StatusCode);
        var enqueued = JsonElement.Parse(await enqueue.Content.ReadAsStringAsync())
            .GetProperty("enqueued").GetInt32();
        Assert.Equal(1, enqueued);

        // Poll until the queue drains (fake LLM answers instantly; generous ceiling).
        await app.WaitForQueueDrainAsync("/api/attribution/queue");

        // Queue state is done and carries no outcome; the attribution itself is on the items.
        var status = JsonElement.Parse(await Http.GetStringAsync(
            $"{app.BaseUrl}/api/projects/{folder}/attribution/paragraphs/{paragraphId}"));
        Assert.Equal(JsonValueKind.Null, status.GetProperty("status").ValueKind);
        Assert.Equal(JsonValueKind.Null, status.GetProperty("outcome").ValueKind);

        var children = JsonElement.Parse(await Http.GetStringAsync(
            $"{app.BaseUrl}/api/projects/{folder}/nodes/Chapter/{chapterId}/children"));
        var paragraph = children.GetProperty("paragraphs").EnumerateArray()
            .Single(p => p.GetProperty("id").GetGuid() == paragraphId);
        var characterItems = paragraph.GetProperty("items").EnumerateArray()
            .Where(i => i.GetProperty("itemType").GetString() == "Character")
            .ToList();
        Assert.NotEmpty(characterItems);
        Assert.All(characterItems, i =>
            Assert.NotEqual(JsonValueKind.Null, i.GetProperty("characterId").ValueKind));
    }

    /// <summary>
    /// A transcript's <c>Q.</c> and <c>A.</c> lines in each prompt style: one request for the whole
    /// exchange, a Character for a new name, no cue written, and an unknown answer filled in from one
    /// line assigned by hand.
    /// </summary>
    [Theory]
    [InlineData("Full")]
    [InlineData("Simple")]
    [InlineData("Chapter")]
    public async Task An_exchange_is_one_request_and_one_hand_assigned_line_fills_the_rest(string style)
    {
        var folder = $"api-exchange-{Guid.NewGuid():N}";
        var builder = await app.SeedNarrationBookAsync(folder, "Trial",
            ["TOBY FINCH, sworn. Examined by Ada Crane:", "Your name?", "Toby, sir.", "Where were you?", "Under the jetty."]);
        await using (var scope = app.Services.CreateAsyncScope())
        await using (var db = await scope.ServiceProvider.GetRequiredService<IProjectDbContextFactory>()
            .CreateAsync(Path.Combine(app.WorkspaceDir, folder)))
        {
            foreach (var item in db.ParagraphItems.Where(i => i.Text != null && !i.Text.StartsWith("TOBY FINCH")))
                // A protected cue, so an answered exchange has no cues to ask for and the prompts counted are its own.
                (item.CharacterId, item.ScriptLabel, item.VoiceInstructions, item.CueProtected) =
                    (null, item.Text!.EndsWith('?') ? "Q." : "A.", "softly", true);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var active = JsonElement.Parse(await Http.GetStringAsync($"{app.BaseUrl}/api/settings/llm/active"));
        await SetChainAsync([new { configId = active.GetProperty("id").GetInt32(), thinking = false, promptStyle = style }]);
        try
        {
            app.FakeAi.LlmReply = _ => "Q = Ada Crane\nA = Unknown";
            var before = PromptCount();
            await AttributeAsync();

            Assert.Equal(before + 1, PromptCount());
            var lines = await LinesAsync();
            Assert.Equal(["Q.", "A.", "Q.", "A."], lines.Select(l => l.GetProperty("scriptLabel").GetString()));
            Assert.Equal(["Ada Crane", null, "Ada Crane", null], await SpeakersAsync(lines));

            var assigned = await Http.PostAsJsonAsync($"{app.BaseUrl}/api/projects/{folder}/commands", new
            {
                type = "CreateCharacterAndAssign", name = "Toby Finch", itemId = lines[1].GetProperty("id").GetGuid(),
            });
            assigned.EnsureSuccessStatusCode();
            await AttributeAsync();

            Assert.Equal(before + 1, PromptCount());
            lines = await LinesAsync();
            Assert.Equal(["Ada Crane", "Toby Finch", "Ada Crane", "Toby Finch"], await SpeakersAsync(lines));
            Assert.All(lines, l =>
            {
                Assert.Equal("softly", l.GetProperty("voiceInstructions").GetString());
                Assert.False(l.GetProperty("cueAsked").GetBoolean());
                Assert.False(l.GetProperty("speakerProtected").GetBoolean());
            });
        }
        finally
        {
            await SetChainAsync([]);
        }

        async Task SetChainAsync(object[] steps) =>
            (await Http.PutAsJsonAsync($"{app.BaseUrl}/api/settings/llm/attribution-chain",
                new { steps, selfConsistency = false })).EnsureSuccessStatusCode();

        int PromptCount()
        {
            lock (app.FakeAi.LlmPromptsSeen) return app.FakeAi.LlmPromptsSeen.Count;
        }

        async Task AttributeAsync()
        {
            (await Http.PostAsJsonAsync($"{app.BaseUrl}/api/projects/{folder}/attribution/enqueue",
                new { level = "Chapter", nodeId = builder.ChapterId("ch1"), unprocessedOnly = true })).EnsureSuccessStatusCode();
            await app.WaitForQueueDrainAsync("/api/attribution/queue");
        }

        async Task<List<JsonElement>> LinesAsync() =>
            [.. JsonElement.Parse(await Http.GetStringAsync(
                    $"{app.BaseUrl}/api/projects/{folder}/nodes/Chapter/{builder.ChapterId("ch1")}/children"))
                .GetProperty("paragraphs").EnumerateArray()
                .SelectMany(p => p.GetProperty("items").EnumerateArray())
                .Where(i => i.GetProperty("scriptLabel").ValueKind == JsonValueKind.String)];

        async Task<List<string?>> SpeakersAsync(List<JsonElement> lines)
        {
            var cast = JsonElement.Parse(await Http.GetStringAsync($"{app.BaseUrl}/api/projects/{folder}/characters"))
                .EnumerateArray().ToDictionary(c => c.GetProperty("id").GetGuid(), c => c.GetProperty("name").GetString());
            return [.. lines.Select(l => l.GetProperty("characterId") is { ValueKind: JsonValueKind.String } id ? cast[id.GetGuid()] : null)];
        }
    }

    /// <summary>
    /// A script whose names came with it: the status counts its waiting lines apart from unassigned
    /// ones, <c>unprocessedOnly</c> takes them, and each is asked only for its cue.
    /// </summary>
    [Fact]
    public async Task Script_lines_waiting_for_a_cue_are_counted_taken_and_asked_only_for_it()
    {
        var folder = $"api-cues-{Guid.NewGuid():N}";
        var builder = await app.SeedNarrationBookAsync(folder, "Ferry",
            ["The jetty creaked.", "Mind the rope.", "Which rope?", "That one."]);
        await using (var scope = app.Services.CreateAsyncScope())
        await using (var db = await scope.ServiceProvider.GetRequiredService<IProjectDbContextFactory>()
            .CreateAsync(Path.Combine(app.WorkspaceDir, folder)))
        {
            var ada = new Read2Me.Data.Entities.Character { Id = Guid.NewGuid(), Name = "Ada Crane" };
            db.Characters.Add(ada);
            foreach (var item in db.ParagraphItems.Where(i => i.Text != null && i.Text != "The jetty creaked."))
            {
                item.CharacterId = ada.Id;
                // The last has a speaker and no cue, as in any ordinary book.
                if (item.Text != "That one.")
                    (item.ScriptLabel, item.SpeakerProtected) = ("ADA.", true);
            }
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }
        app.FakeAi.LlmReply = p => p.Contains("⟦Mind the rope.⟧") ? """{"cue": "sharp"}""" : """{"cue": "plain"}""";

        Assert.Equal((3, 2, 0), await CountsAsync());
        var response = await Http.PostAsJsonAsync($"{app.BaseUrl}/api/projects/{folder}/attribution/enqueue",
            new { level = "Chapter", nodeId = builder.ChapterId("ch1") });
        Assert.Equal(2, JsonElement.Parse(await response.Content.ReadAsStringAsync()).GetProperty("enqueued").GetInt32());
        await app.WaitForQueueDrainAsync("/api/attribution/queue");

        Assert.Equal((1, 0, 0), await CountsAsync());
        var items = JsonElement.Parse(await Http.GetStringAsync(
                $"{app.BaseUrl}/api/projects/{folder}/nodes/Chapter/{builder.ChapterId("ch1")}/children"))
            .GetProperty("paragraphs").EnumerateArray().SelectMany(p => p.GetProperty("items").EnumerateArray())
            .ToDictionary(i => i.GetProperty("text").GetString()!);
        Assert.Equal("sharp", items["Mind the rope."].GetProperty("voiceInstructions").GetString());
        Assert.Equal(JsonValueKind.Null, items["Which rope?"].GetProperty("voiceInstructions").ValueKind);
        Assert.Equal([true, true, false],
            new[] { "Mind the rope.", "Which rope?", "That one." }.Select(t => items[t].GetProperty("cueAsked").GetBoolean()));

        async Task<(int Lines, int ScriptLines, int Unassigned)> CountsAsync()
        {
            var status = JsonElement.Parse(await Http.GetStringAsync($"{app.BaseUrl}/api/projects/{folder}/status"));
            var waiting = status.GetProperty("waitingCues");
            return (waiting.GetProperty("lines").GetInt32(), waiting.GetProperty("scriptLines").GetInt32(),
                status.GetProperty("attribution").GetProperty("remaining").GetInt32());
        }
    }

    [Fact]
    public async Task Enqueue_unknown_folder_is_404()
    {
        var response = await Http.PostAsJsonAsync(
            $"{app.BaseUrl}/api/projects/nope-attr/attribution/enqueue",
            new { level = "Chapter", nodeId = Guid.NewGuid() });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Cancel_returns_no_content()
    {
        var response = await Http.PostAsync($"{app.BaseUrl}/api/attribution/cancel", null);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task Dismiss_returns_no_content_and_is_idempotent()
    {
        var first = await Http.PostAsync($"{app.BaseUrl}/api/attribution/dismiss", null);
        var second = await Http.PostAsync($"{app.BaseUrl}/api/attribution/dismiss", null);

        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, second.StatusCode);
    }
}
