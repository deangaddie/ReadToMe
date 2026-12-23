using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR.Client;
using Read2Me.E2eTests.Infrastructure;
using Read2Me.E2eTests.Infrastructure.FakeAi;

namespace Read2Me.E2eTests.Tests.Api;

/// <summary>
/// The LLM settings page's own endpoints (Angular ticket 21): model list for an unsaved config,
/// the test console run, the attribution chain, and base URL → managed service resolution.
/// </summary>
public class LlmSettingsApiTests(E2eAppFixture app) : IClassFixture<E2eAppFixture>
{
    private static readonly HttpClient Http = new();

    private string Url(string rest = "") => $"{app.BaseUrl}/api/settings/llm{rest}";

    private async Task<JsonElement> GetJsonAsync(string url) =>
        JsonElement.Parse(await Http.GetStringAsync(url));

    private async Task<int> FakeConfigIdAsync() =>
        (await GetJsonAsync(Url())).EnumerateArray()
            .First(c => c.GetProperty("name").GetString() == "fake").GetProperty("id").GetInt32();

    private async Task<int> CreateConfigAsync(string name)
    {
        var create = await Http.PostAsJsonAsync(Url(), new { name, baseUrl = "http://fake-llm" });
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        return JsonElement.Parse(await create.Content.ReadAsStringAsync()).GetProperty("id").GetInt32();
    }

    // ── models ───────────────────────────────────────────────────────────────

    [Fact]
    public async Task Models_lists_the_servers_models_for_an_unsaved_config()
    {
        var response = await Http.PostAsJsonAsync(Url("/models"), new { name = "unsaved", baseUrl = "http://fake-llm" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var models = JsonElement.Parse(await response.Content.ReadAsStringAsync()).GetProperty("models");
        Assert.Contains(FakeAiRoutingHandler.DefaultModel, models.EnumerateArray().Select(m => m.GetString()));
    }

    [Fact]
    public async Task Models_is_422_with_the_reason_when_the_server_cannot_be_reached()
    {
        var response = await Http.PostAsJsonAsync(Url("/models"), new { name = "bad", baseUrl = "http://no-such-llm" });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var problem = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        Assert.False(string.IsNullOrWhiteSpace(problem.GetProperty("detail").GetString()));
    }

    // ── saved key ────────────────────────────────────────────────────────────

    private const string Key = "sk-test-secret";

    private async Task<int> CreateConfigWithKeyAsync()
    {
        var create = await Http.PostAsJsonAsync(Url(), new { name = $"key-{Guid.NewGuid():N}", baseUrl = "http://fake-llm", apiKey = Key });
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        return JsonElement.Parse(await create.Content.ReadAsStringAsync()).GetProperty("id").GetInt32();
    }

    /// <summary>The Authorization the config's server gets when asked for models with no key in the body.</summary>
    private async Task<string?> SavedAuthorizationAsync(int id)
    {
        var response = await Http.PostAsJsonAsync(Url("/models"), new { id, baseUrl = "http://fake-llm" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return app.FakeAi.LlmModelsAuthorization;
    }

    [Fact]
    public async Task No_answer_carries_a_saved_key()
    {
        var id = await CreateConfigWithKeyAsync();
        var before = (await GetJsonAsync(Url("/active"))).GetProperty("id").GetInt32();
        try
        {
            (await Http.PutAsJsonAsync(Url("/active"), new { id })).EnsureSuccessStatusCode();
            var create = await Http.PostAsJsonAsync(Url(), new { name = "second", baseUrl = "http://fake-llm", apiKey = Key });
            var second = JsonElement.Parse(await create.Content.ReadAsStringAsync()).GetProperty("id").GetInt32();
            var update = await Http.PutAsJsonAsync(Url($"/{second}"), new { name = "second", baseUrl = "http://fake-llm", apiKey = Key });
            var chain = await Http.PutAsJsonAsync(Url("/attribution-chain"),
                new { steps = new[] { new { configId = id, thinking = false } }, selfConsistency = false });

            string[] answers =
            [
                await create.Content.ReadAsStringAsync(),
                await update.Content.ReadAsStringAsync(),
                await chain.Content.ReadAsStringAsync(),
                await Http.GetStringAsync(Url()),
                await Http.GetStringAsync(Url("/active")),
                await Http.GetStringAsync(Url("/attribution-chain")),
            ];
            await Http.DeleteAsync(Url($"/{second}"));

            Assert.All(answers, a =>
            {
                Assert.Contains("\"hasApiKey\":true", a);
                Assert.DoesNotContain(Key, a);
                Assert.DoesNotContain("\"apiKey\"", a);
            });
        }
        finally
        {
            await Http.PutAsJsonAsync(Url("/attribution-chain"), new { steps = Array.Empty<object>(), selfConsistency = false });
            await Http.PutAsJsonAsync(Url("/active"), new { id = before });
            await Http.DeleteAsync(Url($"/{id}"));
        }
    }

    [Fact]
    public async Task A_save_keeps_the_key_when_absent_replaces_it_with_a_value_and_clears_it_with_null()
    {
        var id = await CreateConfigWithKeyAsync();
        try
        {
            var kept = await Http.PutAsJsonAsync(Url($"/{id}"), new { name = "kept", baseUrl = "http://fake-llm/v1" });
            Assert.True(JsonElement.Parse(await kept.Content.ReadAsStringAsync()).GetProperty("hasApiKey").GetBoolean());
            Assert.Equal($"Bearer {Key}", await SavedAuthorizationAsync(id));

            await Http.PutAsJsonAsync(Url($"/{id}"), new { name = "replaced", baseUrl = "http://fake-llm", apiKey = "sk-new" });
            Assert.Equal("Bearer sk-new", await SavedAuthorizationAsync(id));

            var cleared = await Http.PutAsJsonAsync(Url($"/{id}"), new { name = "cleared", baseUrl = "http://fake-llm", apiKey = (string?)null });
            Assert.False(JsonElement.Parse(await cleared.Content.ReadAsStringAsync()).GetProperty("hasApiKey").GetBoolean());
            Assert.Null(await SavedAuthorizationAsync(id));
        }
        finally
        {
            await Http.DeleteAsync(Url($"/{id}"));
        }
    }

    [Theory]
    [InlineData("http://elsewhere")]
    [InlineData("https://fake-llm")]
    [InlineData("http://fake-llm:8080")]
    [InlineData("http://fake-llm@elsewhere")]
    public async Task A_saved_key_never_goes_to_another_server(string baseUrl)
    {
        var id = await CreateConfigWithKeyAsync();
        try
        {
            var save = await Http.PutAsJsonAsync(Url($"/{id}"), new { name = "moved", baseUrl });
            Assert.Equal(HttpStatusCode.UnprocessableEntity, save.StatusCode);
            var models = await Http.PostAsJsonAsync(Url("/models"), new { id, baseUrl });
            Assert.Equal(HttpStatusCode.UnprocessableEntity, models.StatusCode);
            // Refused before the server was asked: a failed connection is a 422 as well.
            Assert.Contains("Enter the API key again", await models.Content.ReadAsStringAsync());

            // Nothing was saved, and saying what happens to the key is enough to move it.
            Assert.Equal($"Bearer {Key}", await SavedAuthorizationAsync(id));
            var moved = await Http.PutAsJsonAsync(Url($"/{id}"), new { name = "moved", baseUrl, apiKey = (string?)null });
            Assert.Equal(HttpStatusCode.OK, moved.StatusCode);
        }
        finally
        {
            await Http.DeleteAsync(Url($"/{id}"));
        }
    }

    // ── test console ─────────────────────────────────────────────────────────

    [Fact]
    public async Task Test_run_streams_over_the_llm_stream_and_reports_done_to_the_caller()
    {
        var id = await FakeConfigIdAsync();
        app.FakeAi.LlmReply = _ => "hello from the fake";
        try
        {
            await using var hub = new HubConnectionBuilder().WithUrl($"{app.BaseUrl}/hubs/live").Build();
            var llm = new ConcurrentQueue<JsonElement>();
            var test = new ConcurrentQueue<JsonElement>();
            hub.On<JsonElement>("llm", llm.Enqueue);
            hub.On<JsonElement>("llmTest", test.Enqueue);
            await hub.StartJoinedAsync();
            await hub.InvokeAsync("JoinStream", "llm");

            var send = await Http.PostAsJsonAsync(Url($"/{id}/test"),
                new { prompt = "say hello", connectionId = hub.ConnectionId });
            Assert.Equal(HttpStatusCode.Accepted, send.StatusCode);

            await WaitForAsync(() => !test.IsEmpty);
            var done = test.Single();
            Assert.Equal("Done", done.GetProperty("kind").GetString());
            Assert.Equal(id, done.GetProperty("configId").GetInt32());

            await WaitForAsync(() => llm.Any(m => m.GetProperty("kind").GetString() == "RunEnded"));
            var kinds = llm.Select(m => m.GetProperty("kind").GetString()).ToList();
            Assert.Contains("RunStarted", kinds);
            Assert.Contains("RequestStarted", kinds);
            lock (app.FakeAi.LlmPromptsSeen) Assert.Contains("say hello", app.FakeAi.LlmPromptsSeen);

            Assert.False((await GetJsonAsync(Url("/test"))).GetProperty("running").GetBoolean());
        }
        finally
        {
            app.FakeAi.Reset();
        }
    }

    [Fact]
    public async Task Test_run_can_be_cancelled_and_a_second_send_while_running_is_409()
    {
        var id = await FakeConfigIdAsync();
        app.FakeAi.HoldLlmAfter(0);
        try
        {
            await using var hub = new HubConnectionBuilder().WithUrl($"{app.BaseUrl}/hubs/live").Build();
            var test = new ConcurrentQueue<JsonElement>();
            hub.On<JsonElement>("llmTest", test.Enqueue);
            await hub.StartJoinedAsync();

            var send = await Http.PostAsJsonAsync(Url($"/{id}/test"),
                new { prompt = "slow", connectionId = hub.ConnectionId });
            Assert.Equal(HttpStatusCode.Accepted, send.StatusCode);

            var status = await GetJsonAsync(Url("/test"));
            Assert.True(status.GetProperty("running").GetBoolean());
            Assert.Equal(id, status.GetProperty("configId").GetInt32());

            var second = await Http.PostAsJsonAsync(Url($"/{id}/test"), new { prompt = "again" });
            Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);

            var cancel = await Http.PostAsync(Url($"/{id}/test/cancel"), null);
            Assert.Equal(HttpStatusCode.NoContent, cancel.StatusCode);

            await WaitForAsync(() => !test.IsEmpty);
            Assert.Equal("Cancelled", test.Single().GetProperty("kind").GetString());
            Assert.False((await GetJsonAsync(Url("/test"))).GetProperty("running").GetBoolean());

            // Cancelling with nothing running is harmless.
            Assert.Equal(HttpStatusCode.NoContent, (await Http.PostAsync(Url($"/{id}/test/cancel"), null)).StatusCode);
        }
        finally
        {
            app.FakeAi.Reset();
        }
    }

    [Fact]
    public async Task Test_run_is_404_for_an_unknown_config_and_400_for_a_blank_prompt()
    {
        var id = await FakeConfigIdAsync();

        var unknown = await Http.PostAsJsonAsync(Url("/999999/test"), new { prompt = "hi" });
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);

        var blank = await Http.PostAsJsonAsync(Url($"/{id}/test"), new { prompt = "  " });
        Assert.Equal(HttpStatusCode.BadRequest, blank.StatusCode);
    }

    // ── attribution chain ────────────────────────────────────────────────────

    /// <summary>
    /// PUT 200 and the GET's wire shape. Dedupe, order and pruning on delete are LlmSettingsServiceTests.
    /// </summary>
    [Fact]
    public async Task Attribution_chain_put_then_get_carries_steps_resolved_and_available()
    {
        var a = await CreateConfigAsync($"chain-a-{Guid.NewGuid():N}");
        var b = await CreateConfigAsync($"chain-b-{Guid.NewGuid():N}");
        try
        {
            var put = await Http.PutAsJsonAsync(Url("/attribution-chain"), new
            {
                steps = new object[]
                {
                    new { configId = b, thinking = true, promptStyle = "Simple" },
                    new { configId = a, thinking = false, promptStyle = "Full" },
                },
                selfConsistency = true,
            });
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);

            var chain = await GetJsonAsync(Url("/attribution-chain"));
            Assert.True(chain.GetProperty("selfConsistency").GetBoolean());
            var first = chain.GetProperty("steps")[0];
            Assert.Equal(b, first.GetProperty("configId").GetInt32());
            Assert.True(first.GetProperty("thinking").GetBoolean());
            Assert.Equal("Simple", first.GetProperty("promptStyle").GetString());

            var resolved = chain.GetProperty("resolved")[0];
            Assert.Equal(b, resolved.GetProperty("config").GetProperty("id").GetInt32());
            Assert.Equal("Simple", resolved.GetProperty("promptStyle").GetString());

            var available = chain.GetProperty("available").EnumerateArray().Select(c => c.GetProperty("id").GetInt32());
            Assert.Contains(a, available);
        }
        finally
        {
            await Http.PutAsJsonAsync(Url("/attribution-chain"), new { steps = Array.Empty<object>(), selfConsistency = false });
            await Http.DeleteAsync(Url($"/{a}"));
            await Http.DeleteAsync(Url($"/{b}"));
        }
    }

    [Fact]
    public async Task Attribution_chain_put_is_422_for_a_step_naming_no_config()
    {
        var put = await Http.PutAsJsonAsync(Url("/attribution-chain"), new
        {
            steps = new[] { new { configId = 999999, thinking = false, promptStyle = "Full" } },
            selfConsistency = false,
        });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, put.StatusCode);
    }

    // ── ai-services/resolve ──────────────────────────────────────────────────

    [Fact]
    public async Task Resolve_maps_a_base_url_to_its_managed_service_or_404()
    {
        var hit = await Http.GetAsync($"{app.BaseUrl}/api/ai-services/resolve?baseUrl={Uri.EscapeDataString("http://127.0.0.1:8080/")}");
        Assert.Equal(HttpStatusCode.OK, hit.StatusCode);
        var service = JsonElement.Parse(await hit.Content.ReadAsStringAsync());
        Assert.Equal("llama", service.GetProperty("name").GetString());

        var miss = await Http.GetAsync($"{app.BaseUrl}/api/ai-services/resolve?baseUrl={Uri.EscapeDataString("https://api.example.com")}");
        Assert.Equal(HttpStatusCode.NotFound, miss.StatusCode);

        var none = await Http.GetAsync($"{app.BaseUrl}/api/ai-services/resolve");
        Assert.Equal(HttpStatusCode.NotFound, none.StatusCode);
    }

    private static async Task WaitForAsync(Func<bool> condition, int timeoutMs = 10000)
    {
        var sw = Stopwatch.StartNew();
        while (!condition())
        {
            if (sw.ElapsedMilliseconds > timeoutMs) throw new TimeoutException($"Condition not met within {timeoutMs} ms");
            await Task.Delay(20);
        }
    }
}
