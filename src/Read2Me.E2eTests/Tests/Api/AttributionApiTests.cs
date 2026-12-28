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

    // ── the delivery cue run ─────────────────────────────────────────────────

    /// <summary>
    /// A chapter of an ordinary book, one paragraph per line: narration, two lines of Ada's (the first
    /// with audio), one with a cue and audio, one with a protected cue, and one nobody has.
    /// </summary>
    private async Task<(string Folder, Read2Me.TestUtils.BookHierarchyBuilder Book)> SeedCueBookAsync()
    {
        app.FakeAi.Reset();
        var folder = $"api-cue-run-{Guid.NewGuid():N}";
        var book = await app.SeedNarrationBookAsync(folder, "Ferry",
            ["The jetty creaked.", "Mind the rope.", "Which rope?", "That one.", "Oh.", "Who is there?"]);
        var ada = new Read2Me.Data.Entities.Character { Id = Guid.NewGuid(), Name = "Ada Crane" };
        await using (var scope = app.Services.CreateAsyncScope())
        await using (var db = await scope.ServiceProvider.GetRequiredService<IProjectDbContextFactory>()
            .CreateAsync(Path.Combine(app.WorkspaceDir, folder)))
        {
            db.Characters.Add(ada);
            foreach (var item in db.ParagraphItems.Where(i => i.Text != null && i.Text != "The jetty creaked."))
            {
                item.CharacterId = item.Text == "Who is there?" ? null : ada.Id;
                if (item.Text is "Mind the rope." or "That one.") item.AudioFileName = $"audio/{item.Id}.wav";
                if (item.Text is "That one." or "Oh.") item.VoiceInstructions = "dry";
                item.CueProtected = item.Text == "Oh.";
            }
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }
        // History starts here, not with the run's own commit.
        await Http.GetStringAsync($"{app.BaseUrl}/api/projects/{folder}/history");
        return (folder, book);
    }

    private async Task<JsonElement> PostAsync(string folder, string route, object body, HttpStatusCode expected)
    {
        var response = await Http.PostAsJsonAsync($"{app.BaseUrl}/api/projects/{folder}/attribution/{route}", body);
        Assert.Equal(expected, response.StatusCode);
        return JsonElement.Parse(await response.Content.ReadAsStringAsync());
    }

    private async Task<Dictionary<string, JsonElement>> ItemsAsync(string folder, Guid chapterId) =>
        JsonElement.Parse(await Http.GetStringAsync($"{app.BaseUrl}/api/projects/{folder}/nodes/Chapter/{chapterId}/children"))
            .GetProperty("paragraphs").EnumerateArray().SelectMany(p => p.GetProperty("items").EnumerateArray())
            .Where(i => i.GetProperty("text").ValueKind == JsonValueKind.String)
            .ToDictionary(i => i.GetProperty("text").GetString()!);

    private static (string? Cue, bool Asked, bool HasAudio) Line(JsonElement item) =>
        (item.GetProperty("voiceInstructions").GetString(), item.GetProperty("cueAsked").GetBoolean(),
            item.GetProperty("audioFileName").ValueKind == JsonValueKind.String);

    private static (int, int, int, int) Preview(JsonElement p) =>
        (p.GetProperty("unattributed").GetInt32(), p.GetProperty("lines").GetInt32(),
            p.GetProperty("skippedNoSpeaker").GetInt32(), p.GetProperty("linesWithAudio").GetInt32());

    private static (int, int) Enqueued(JsonElement e) =>
        (e.GetProperty("lines").GetInt32(), e.GetProperty("skippedNoSpeaker").GetInt32());

    private async Task<JsonElement> LastStepAsync(string folder) =>
        JsonElement.Parse(await Http.GetStringAsync($"{app.BaseUrl}/api/projects/{folder}/history")).GetProperty("steps")[0];

    [Fact]
    public async Task A_cue_run_from_a_chapter_does_what_its_preview_said_as_one_step()
    {
        var (folder, book) = await SeedCueBookAsync();
        var chapter = book.ChapterId("ch1");
        var node = new { level = "Chapter", nodeId = chapter };
        app.FakeAi.LlmReply = p => p.Contains("⟦Mind the rope.⟧") ? """{"cue": "sharp"}""" : """{"cue": "plain"}""";

        Assert.Equal((1, 2, 1, 1), Preview(await PostAsync(folder, "cues/preview", node, HttpStatusCode.OK)));
        Assert.Equal((1, 2, 1, 1), Preview(await PostAsync(folder, "cues/preview", new { }, HttpStatusCode.OK)));
        Assert.Equal((2, 1), Enqueued(await PostAsync(folder, "cues/enqueue", node, HttpStatusCode.Accepted)));
        await app.WaitForQueueDrainAsync("/api/attribution/queue");

        var items = await ItemsAsync(folder, chapter);
        Assert.Equal(("sharp", true, false), Line(items["Mind the rope."]));
        Assert.Equal((null, true, false), Line(items["Which rope?"]));
        Assert.Equal(("dry", false, true), Line(items["That one."]));
        Assert.Equal(("dry", false, false), Line(items["Oh."]));
        Assert.Equal(JsonValueKind.Null, items["Who is there?"].GetProperty("characterId").ValueKind);
        lock (app.FakeAi.LlmPromptsSeen) Assert.Equal(2, app.FakeAi.LlmPromptsSeen.Count);

        var step = await LastStepAsync(folder);
        Assert.Equal(("Write delivery cues", "BackgroundRun"), (step.GetProperty("label").GetString(), step.GetProperty("kind").GetString()));
        Assert.Equal((1, 0, 1, 0), Preview(await PostAsync(folder, "cues/preview", node, HttpStatusCode.OK)));
    }

    [Fact]
    public async Task A_cue_run_from_a_selection_asks_again_and_keeps_the_audio_where_the_cue_is_the_same()
    {
        var (folder, book) = await SeedCueBookAsync();
        var items = await ItemsAsync(folder, book.ChapterId("ch1"));
        var paragraphs = JsonElement.Parse(await Http.GetStringAsync(
                $"{app.BaseUrl}/api/projects/{folder}/nodes/Chapter/{book.ChapterId("ch1")}/children"))
            .GetProperty("paragraphs").EnumerateArray().Select(p => p.GetProperty("id").GetGuid()).ToArray();
        app.FakeAi.LlmReply = p => p.Contains("⟦That one.⟧") ? """{"cue": "dry"}""" : """{"cue": "sharp"}""";
        var selection = new { paragraphIds = paragraphs };

        Assert.Equal((1, 3, 1, 2), Preview(await PostAsync(folder, "cues/preview", selection, HttpStatusCode.OK)));
        Assert.Equal((3, 1), Enqueued(await PostAsync(folder, "cues/enqueue-paragraphs", selection, HttpStatusCode.Accepted)));
        await app.WaitForQueueDrainAsync("/api/attribution/queue");

        items = await ItemsAsync(folder, book.ChapterId("ch1"));
        Assert.Equal(("sharp", true, false), Line(items["Mind the rope."]));
        Assert.Equal(("dry", true, true), Line(items["That one."]));
        Assert.Equal(("dry", false, false), Line(items["Oh."]));
    }

    [Fact]
    public async Task Cancel_stops_a_cue_run_and_its_step_says_how_far_it_got()
    {
        var (folder, book) = await SeedCueBookAsync();
        app.FakeAi.LlmReply = _ => """{"cue": "sharp"}""";
        app.FakeAi.HoldLlmAfter(1);
        await PostAsync(folder, "cues/enqueue", new { level = "Chapter", nodeId = book.ChapterId("ch1") }, HttpStatusCode.Accepted);
        await WaitForPromptsAsync(2);

        (await Http.PostAsync($"{app.BaseUrl}/api/attribution/cancel", null)).EnsureSuccessStatusCode();
        await app.WaitForQueueDrainAsync("/api/attribution/queue");

        var items = await ItemsAsync(folder, book.ChapterId("ch1"));
        Assert.Equal(("sharp", true, false), Line(items["Mind the rope."]));
        Assert.Equal((null, false, false), Line(items["Which rope?"]));
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while ((await LastStepAsync(folder)).GetProperty("isOpen").GetBoolean() && DateTime.UtcNow < deadline)
            await Task.Delay(100, TestContext.Current.CancellationToken);
        var step = await LastStepAsync(folder);
        Assert.Equal(("Write delivery cues", "1 of 2 paragraphs, cancelled"),
            (step.GetProperty("label").GetString(), step.GetProperty("note").GetString()));
    }

    /// <summary>
    /// While the first line's question is out: that line is edited, so its answer is dropped, and the
    /// second is enqueued for attribution, which takes it over although the worker already holds it.
    /// </summary>
    [Fact]
    public async Task An_edited_line_keeps_no_answer_and_attribution_takes_a_waiting_paragraph_over()
    {
        var (folder, book) = await SeedCueBookAsync();
        var chapter = book.ChapterId("ch1");
        app.FakeAi.LlmReply = p => p.Contains('⟦') ? """{"cue": "sharp"}""" : FakeAiResponses.AttributionReply(p, "Ada Crane");
        app.FakeAi.HoldLlmAfter(0);
        await PostAsync(folder, "cues/enqueue", new { level = "Chapter", nodeId = chapter }, HttpStatusCode.Accepted);
        await WaitForPromptsAsync(1);
        try
        {
            var items = await ItemsAsync(folder, chapter);
            (await Http.PostAsJsonAsync($"{app.BaseUrl}/api/projects/{folder}/commands", new
            {
                type = "UpdateParagraphItemText", itemId = items["Mind the rope."].GetProperty("id").GetGuid(), text = "Mind that rope.",
            })).EnsureSuccessStatusCode();
            var second = JsonElement.Parse(await Http.GetStringAsync($"{app.BaseUrl}/api/projects/{folder}/nodes/Chapter/{chapter}/children"))
                .GetProperty("paragraphs").EnumerateArray()
                .Single(p => p.GetProperty("items")[0].GetProperty("text").GetString() == "Which rope?").GetProperty("id").GetGuid();
            var attributed = await PostAsync(folder, "enqueue-paragraphs", new { paragraphIds = new[] { second } }, HttpStatusCode.Accepted);
            Assert.Equal(1, attributed.GetProperty("enqueued").GetInt32());
        }
        finally
        {
            app.FakeAi.ReleaseLlm();
        }
        await app.WaitForQueueDrainAsync("/api/attribution/queue");

        Assert.Equal((null, false, false), Line((await ItemsAsync(folder, chapter))["Mind that rope."]));
        lock (app.FakeAi.LlmPromptsSeen)
        {
            Assert.Equal(2, app.FakeAi.LlmPromptsSeen.Count);
            Assert.Contains("⟦Mind the rope.⟧", app.FakeAi.LlmPromptsSeen[0]);
            Assert.DoesNotContain("⟦", app.FakeAi.LlmPromptsSeen[1]);
        }
    }

    [Theory]
    [InlineData("cues/enqueue", "restoring")]
    [InlineData("cues/enqueue", "deleting")]
    [InlineData("cues/enqueue-paragraphs", "restoring")]
    [InlineData("cues/enqueue-paragraphs", "deleting")]
    public async Task A_cue_enqueue_is_409_while_the_project_is_restoring_or_deleting(string route, string state)
    {
        var (folder, book) = await SeedCueBookAsync();
        var folderId = new Read2Me.Core.Models.ProjectFolderId(folder);
        var activity = app.Services.GetRequiredService<Read2Me.Services.History.ProjectActivity>();
        object body = route == "cues/enqueue"
            ? new { level = "Chapter", nodeId = book.ChapterId("ch1") }
            : new
            {
                paragraphIds = JsonElement.Parse(await Http.GetStringAsync(
                        $"{app.BaseUrl}/api/projects/{folder}/nodes/Chapter/{book.ChapterId("ch1")}/children"))
                    .GetProperty("paragraphs").EnumerateArray().Select(p => p.GetProperty("id").GetGuid()).ToArray(),
            };
        Assert.Null(state == "restoring" ? activity.TryBeginRestore(folderId) : activity.TryBeginDelete(folderId));
        try
        {
            var problem = await PostAsync(folder, route, body, HttpStatusCode.Conflict);
            Assert.Equal(state, problem.GetProperty("activity").GetString());
        }
        finally
        {
            if (state == "restoring") activity.EndRestore(folderId);
            else activity.EndDelete(folderId);
        }
    }

    [Fact]
    public async Task A_cue_preview_of_half_a_node_or_of_two_places_is_400()
    {
        var folder = $"api-cue-preview-{Guid.NewGuid():N}";
        await app.SeedNarrationBookAsync(folder, "Ferry", ["The jetty creaked."]);

        await PostAsync(folder, "cues/preview", new { level = "Chapter" }, HttpStatusCode.BadRequest);
        await PostAsync(folder, "cues/preview", new { nodeId = Guid.NewGuid() }, HttpStatusCode.BadRequest);
        await PostAsync(folder, "cues/preview",
            new { level = "Chapter", nodeId = Guid.NewGuid(), paragraphIds = new[] { Guid.NewGuid() } }, HttpStatusCode.BadRequest);
    }

    private async Task WaitForPromptsAsync(int count)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (true)
        {
            lock (app.FakeAi.LlmPromptsSeen)
                if (app.FakeAi.LlmPromptsSeen.Count >= count) return;
            Assert.True(DateTime.UtcNow < deadline, $"The LLM was not asked {count} times.");
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }
    }

    [Theory]
    [InlineData("enqueue")]
    [InlineData("cues/enqueue")]
    [InlineData("cues/enqueue-paragraphs")]
    [InlineData("cues/preview")]
    public async Task Unknown_folder_is_404(string route)
    {
        object body = route.EndsWith("paragraphs")
            ? new { paragraphIds = Array.Empty<Guid>() }
            : new { level = "Chapter", nodeId = Guid.NewGuid() };

        var response = await Http.PostAsJsonAsync($"{app.BaseUrl}/api/projects/nope-attr/attribution/{route}", body);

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
