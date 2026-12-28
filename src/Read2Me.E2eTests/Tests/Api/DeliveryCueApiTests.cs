using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR.Client;
using Read2Me.E2eTests.Infrastructure;

namespace Read2Me.E2eTests.Tests.Api;

/// <summary>
/// <c>SetItemDeliveryCue</c> through the book-command endpoint, end to end: the change reaches the
/// live hub as a receipt and the chapter's audio count. The cue's validation and its audio discard
/// are unit-tested on the handler (<c>SetItemDeliveryCueHandlerTests</c>).
/// </summary>
public class DeliveryCueApiTests(E2eAppFixture app) : IClassFixture<E2eAppFixture>
{
    private static readonly HttpClient Http = new();

    private Task<HttpResponseMessage> SetCueAsync(string folder, Guid itemId, string? cue) =>
        Http.PostAsJsonAsync($"{app.BaseUrl}/api/projects/{folder}/commands",
            new { type = "SetItemDeliveryCue", itemId, cue });

    private async Task<JsonElement> GetJsonAsync(string path)
    {
        var response = await Http.GetAsync($"{app.BaseUrl}{path}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonElement.Parse(await response.Content.ReadAsStringAsync());
    }

    private async Task<Guid> CharacterIdAsync(string folder, string name) =>
        (await GetJsonAsync($"/api/projects/{folder}/characters")).EnumerateArray()
            .Single(c => c.GetProperty("name").GetString() == name).GetProperty("id").GetGuid();

    [Fact]
    public async Task The_change_reaches_the_live_hub_and_the_chapter_audio_count()
    {
        var folder = $"api-cue-hub-{Guid.NewGuid():N}";
        var book = await app.SeedProjectAsync(folder, "Cue Hub Book", "Author");
        var chapter = book.ChapterId("ch1");
        var line = book.ItemId("line1");
        await app.SeedItemAudioAsync(folder, line, await CharacterIdAsync(folder, "Alice"));
        var statusPath = $"/api/projects/{folder}/nodes/Chapter/{chapter}/status";
        var remainingBefore = (await GetJsonAsync(statusPath)).GetProperty("audioRemaining").GetInt32();

        await using var hub = new HubConnectionBuilder().WithUrl($"{app.BaseUrl}/hubs/live").Build();
        var receipts = new ConcurrentQueue<JsonElement>();
        hub.On<JsonElement>("receipt", receipts.Enqueue);
        await hub.StartAsync();
        await hub.InvokeAsync<JsonElement>("JoinProject", folder);

        Assert.Equal(HttpStatusCode.OK, (await SetCueAsync(folder, line, "breathless")).StatusCode);

        var deadline = Stopwatch.StartNew();
        while (receipts.IsEmpty && deadline.Elapsed < TimeSpan.FromSeconds(10))
            await Task.Delay(50);
        var receipt = Assert.Single(receipts);
        Assert.Equal("SetItemDeliveryCueMutation", receipt.GetProperty("mutationName").GetString());
        var effects = receipt.GetProperty("effects");
        Assert.Contains("Audio", effects.GetProperty("facets").EnumerateArray().Select(f => f.GetString()));
        Assert.DoesNotContain("Structure", effects.GetProperty("facets").EnumerateArray().Select(f => f.GetString()));
        Assert.Contains(line, effects.GetProperty("paragraphItemIds").EnumerateArray().Select(i => i.GetGuid()));

        Assert.Equal(remainingBefore + 1, (await GetJsonAsync(statusPath)).GetProperty("audioRemaining").GetInt32());
    }

    /// <summary>A typed cue is a Protected cue (ADR 0020): the answer that follows writes only the speaker.</summary>
    [Fact]
    public async Task An_attribution_answer_keeps_the_typed_cue_and_the_item_read_says_so()
    {
        var folder = $"api-cue-protected-{Guid.NewGuid():N}";
        var book = await app.SeedProjectAsync(folder, "Protected Cue Book", "Author");
        var line = book.ItemId("line1");
        var alice = await CharacterIdAsync(folder, "Alice");
        var children = $"/api/projects/{folder}/nodes/Chapter/{book.ChapterId("ch1")}/children";
        JsonElement Paragraph(JsonElement chapter) => chapter.GetProperty("paragraphs").EnumerateArray()
            .Single(p => p.GetProperty("items").EnumerateArray().Any(i => i.GetProperty("id").GetGuid() == line));
        var paragraphId = Paragraph(await GetJsonAsync(children)).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await SetCueAsync(folder, line, "breathless")).StatusCode);

        var answer = await Http.PostAsJsonAsync($"{app.BaseUrl}/api/projects/{folder}/commands", new
        {
            type = "AttributeItems",
            paragraphId,
            items = new[] { new { itemId = line, characterId = alice, voiceInstructions = "loudly" } },
        });

        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        var item = Paragraph(await GetJsonAsync(children)).GetProperty("items").EnumerateArray()
            .Single(i => i.GetProperty("id").GetGuid() == line);
        Assert.Equal(alice, item.GetProperty("characterId").GetGuid());
        Assert.Equal("breathless", item.GetProperty("voiceInstructions").GetString());
        Assert.True(item.GetProperty("cueProtected").GetBoolean());
        Assert.True(item.GetProperty("cueAsked").GetBoolean());
        Assert.False(item.GetProperty("speakerProtected").GetBoolean());
    }
}
