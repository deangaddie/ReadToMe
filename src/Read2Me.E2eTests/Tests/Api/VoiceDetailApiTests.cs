using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Read2Me.E2eTests.Infrastructure;
using Read2Me.Services.Events;
using Read2Me.Services.Llm;
using Read2Me.E2eTests.Infrastructure.FakeAi;

namespace Read2Me.E2eTests.Tests.Api;

/// <summary>
/// The per-voice endpoints Angular ticket 16 added: one voice by id, audio upload, transcription,
/// and the design-prompt render / generate pair.
/// </summary>
public class VoiceDetailApiTests(E2eAppFixture app) : IClassFixture<E2eAppFixture>
{
    private static readonly HttpClient Http = new();

    private async Task<Guid> CharacterIdAsync(string folder, string name)
    {
        var root = JsonElement.Parse(
            await Http.GetStringAsync($"{app.BaseUrl}/api/projects/{folder}/characters"));
        return root.EnumerateArray()
            .Single(c => c.GetProperty("name").GetString() == name)
            .GetProperty("id").GetGuid();
    }

    private async Task<Guid> CreateVoiceAsync(string folder, Guid characterId, string name, bool isGenerated)
    {
        var response = await Http.PostAsJsonAsync($"{app.BaseUrl}/api/projects/{folder}/commands",
            new { type = "CreateVoice", characterId, name, isGenerated });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        return body.GetProperty("newEntityId").GetGuid();
    }

    private static MultipartFormDataContent WavForm(string fileName)
    {
        var content = new ByteArrayContent(FakeAiResponses.SilentWav());
        content.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
        return new MultipartFormDataContent { { content, "file", fileName } };
    }

    // The in-proc host's normaliser passes bytes through, so a 24 kHz mono WAV is already Canonical
    // WAV and its length is the duration the Reference Limit measures.
    private static MultipartFormDataContent WavForm(string fileName, int durationMs)
    {
        var content = new ByteArrayContent(FakeAiResponses.SilentWav(24000, durationMs));
        content.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
        return new MultipartFormDataContent { { content, "file", fileName } };
    }

    /// <summary>
    /// The Reference Limit on an upload. The limits, their messages and the voice left unchanged
    /// on a refusal are ReferenceLimitTests and FileAudioPipelineTests
    /// (StoreAsync_OverTheHardLimit_StoresNothing_…); this pins the 422 with its <c>detail</c>.
    /// </summary>
    [Fact]
    public async Task Upload_over_the_hard_reference_limit_is_422_with_a_detail()
    {
        var folder = $"api-voice-toolong-{Guid.NewGuid():N}";
        await app.SeedProjectAsync(folder, "Voice Too Long", "Author");
        var aliceId = await CharacterIdAsync(folder, "Alice");
        var voiceId = await CreateVoiceAsync(folder, aliceId, "Reference Voice", isGenerated: false);

        var response = await Http.PutAsync(
            $"{app.BaseUrl}/api/projects/{folder}/voices/{voiceId}/audio", WavForm("long.wav", 31_000));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var problem = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        Assert.False(string.IsNullOrEmpty(problem.GetProperty("detail").GetString()));
    }

    /// <summary>
    /// A recording may be 200 MB, but a form part stops at 128 MB unless the upload raises it. This one
    /// is read whole, so what refuses it is the Reference Limit (422), not the form reader (400).
    /// </summary>
    [Fact]
    public async Task Upload_over_the_form_readers_own_limit_is_still_read()
    {
        var folder = $"api-voice-large-{Guid.NewGuid():N}";
        await app.SeedProjectAsync(folder, "Voice Large", "Author");
        var aliceId = await CharacterIdAsync(folder, "Alice");
        var voiceId = await CreateVoiceAsync(folder, aliceId, "Reference Voice", isGenerated: false);
        var form = new MultipartFormDataContent { { new ByteArrayContent(new byte[130 * 1024 * 1024]), "file", "large.wav" } };

        var response = await Http.PutAsync($"{app.BaseUrl}/api/projects/{folder}/voices/{voiceId}/audio", form);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
    }

    [Fact]
    public async Task Upload_over_the_soft_reference_limit_is_stored_with_a_warning()
    {
        var folder = $"api-voice-soft-{Guid.NewGuid():N}";
        await app.SeedProjectAsync(folder, "Voice Soft Limit", "Author");
        var aliceId = await CharacterIdAsync(folder, "Alice");
        var voiceId = await CreateVoiceAsync(folder, aliceId, "Reference Voice", isGenerated: false);

        var response = await Http.PutAsync(
            $"{app.BaseUrl}/api/projects/{folder}/voices/{voiceId}/audio", WavForm("long.wav", 20_000));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var uploaded = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        Assert.False(string.IsNullOrEmpty(uploaded.GetProperty("audioFileName").GetString()));
        Assert.False(string.IsNullOrEmpty(uploaded.GetProperty("referenceWarning").GetString()));

        // The list reads it back from the stored WAV's header: no stored column.
        var listed = JsonElement.Parse(await Http.GetStringAsync(
                $"{app.BaseUrl}/api/projects/{folder}/characters/{aliceId}/voices"))
            .GetProperty("voices").EnumerateArray().Single(v => v.GetProperty("id").GetGuid() == voiceId);
        Assert.False(string.IsNullOrEmpty(listed.GetProperty("referenceWarning").GetString()));
    }

    [Fact]
    public async Task Get_voice_by_id_answers_the_voice_and_404_for_unknown()
    {
        var folder = $"api-voice-get-{Guid.NewGuid():N}";
        await app.SeedProjectAsync(folder, "Voice Get", "Author");
        var aliceId = await CharacterIdAsync(folder, "Alice");
        var voiceId = await CreateVoiceAsync(folder, aliceId, "Prompt Voice", isGenerated: true);

        var voice = JsonElement.Parse(
            await Http.GetStringAsync($"{app.BaseUrl}/api/projects/{folder}/voices/{voiceId}"));
        Assert.Equal(voiceId, voice.GetProperty("id").GetGuid());
        Assert.Equal(aliceId, voice.GetProperty("characterId").GetGuid());
        Assert.Equal("Prompt Voice", voice.GetProperty("name").GetString());
        Assert.Equal("Generated", voice.GetProperty("source").GetString());
        Assert.False(voice.GetProperty("isEdited").GetBoolean());
        Assert.Equal(JsonValueKind.Null, voice.GetProperty("ttsSettingsOverrideJson").ValueKind);

        var missing = await Http.GetAsync($"{app.BaseUrl}/api/projects/{folder}/voices/{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task Upload_audio_then_transcribe_persists_both()
    {
        var folder = $"api-voice-upload-{Guid.NewGuid():N}";
        await app.SeedProjectAsync(folder, "Voice Upload", "Author");
        var aliceId = await CharacterIdAsync(folder, "Alice");
        var voiceId = await CreateVoiceAsync(folder, aliceId, "Reference Voice", isGenerated: false);

        var upload = await Http.PutAsync(
            $"{app.BaseUrl}/api/projects/{folder}/voices/{voiceId}/audio", WavForm("sample.wav"));
        Assert.Equal(HttpStatusCode.OK, upload.StatusCode);
        var uploaded = JsonElement.Parse(await upload.Content.ReadAsStringAsync());
        var audioFileName = uploaded.GetProperty("audioFileName").GetString();
        Assert.False(string.IsNullOrEmpty(audioFileName));
        Assert.True(File.Exists(Path.Combine(app.WorkspaceDir, folder,
            audioFileName!.Replace('/', Path.DirectorySeparatorChar))));

        var transcribe = await Http.PostAsync(
            $"{app.BaseUrl}/api/projects/{folder}/voices/{voiceId}/transcribe", null);
        Assert.Equal(HttpStatusCode.OK, transcribe.StatusCode);
        // The fake whisper echoes the last text any test synthesised (or "transcript" when none
        // has), so the check is "non-empty and persisted", not a literal.
        var transcript = JsonElement.Parse(await transcribe.Content.ReadAsStringAsync())
            .GetProperty("transcript").GetString();
        Assert.False(string.IsNullOrWhiteSpace(transcript));

        var voice = JsonElement.Parse(
            await Http.GetStringAsync($"{app.BaseUrl}/api/projects/{folder}/voices/{voiceId}"));
        Assert.Equal(transcript, voice.GetProperty("transcript").GetString());
        Assert.Equal(audioFileName, voice.GetProperty("audioFileName").GetString());
    }

    [Fact]
    public async Task Upload_rejects_a_missing_file_and_an_unknown_format()
    {
        var folder = $"api-voice-badupload-{Guid.NewGuid():N}";
        await app.SeedProjectAsync(folder, "Voice Bad Upload", "Author");
        var aliceId = await CharacterIdAsync(folder, "Alice");
        var voiceId = await CreateVoiceAsync(folder, aliceId, "Reference Voice", isGenerated: false);

        var empty = await Http.PutAsync(
            $"{app.BaseUrl}/api/projects/{folder}/voices/{voiceId}/audio",
            new MultipartFormDataContent { { new StringContent("x"), "other" } });
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);

        var text = await Http.PutAsync(
            $"{app.BaseUrl}/api/projects/{folder}/voices/{voiceId}/audio", WavForm("notes.txt"));
        Assert.Equal(HttpStatusCode.BadRequest, text.StatusCode);

        var unknownVoice = await Http.PutAsync(
            $"{app.BaseUrl}/api/projects/{folder}/voices/{Guid.NewGuid()}/audio", WavForm("sample.wav"));
        Assert.Equal(HttpStatusCode.NotFound, unknownVoice.StatusCode);
    }

    [Fact]
    public async Task Transcribe_without_audio_is_422()
    {
        var folder = $"api-voice-notranscribe-{Guid.NewGuid():N}";
        await app.SeedProjectAsync(folder, "Voice No Audio", "Author");
        var aliceId = await CharacterIdAsync(folder, "Alice");
        var voiceId = await CreateVoiceAsync(folder, aliceId, "Silent", isGenerated: false);

        var response = await Http.PostAsync(
            $"{app.BaseUrl}/api/projects/{folder}/voices/{voiceId}/transcribe", null);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
    }

    [Fact]
    public async Task Render_then_generate_design_prompt_round_trips_the_llm()
    {
        var folder = $"api-voice-prompt-{Guid.NewGuid():N}";
        await app.SeedProjectAsync(folder, "Prompt Book", "P. Author");
        var aliceId = await CharacterIdAsync(folder, "Alice");
        app.FakeAi.LlmReply = _ => "A warm, unhurried alto.";

        var render = await Http.PostAsync(
            $"{app.BaseUrl}/api/projects/{folder}/characters/{aliceId}/design-prompt/render", null);
        Assert.Equal(HttpStatusCode.OK, render.StatusCode);
        // What the render holds is VoiceDesignPromptServiceTests (BuildRenderedPrompt_…), and the
        // trimmed reply is its GenerateWithPrompt_Success_….
        var rendered = JsonElement.Parse(await render.Content.ReadAsStringAsync())
            .GetProperty("prompt").GetString();
        Assert.False(string.IsNullOrEmpty(rendered));

        var generate = await Http.PostAsJsonAsync(
            $"{app.BaseUrl}/api/projects/{folder}/characters/{aliceId}/design-prompt/generate",
            new { prompt = rendered });
        Assert.Equal(HttpStatusCode.OK, generate.StatusCode);
        var designPrompt = JsonElement.Parse(await generate.Content.ReadAsStringAsync())
            .GetProperty("designPrompt").GetString();
        Assert.False(string.IsNullOrEmpty(designPrompt));

        // Nothing was persisted: the character still has no voices.
        var voices = JsonElement.Parse(await Http.GetStringAsync(
            $"{app.BaseUrl}/api/projects/{folder}/characters/{aliceId}/voices"));
        Assert.Equal(0, voices.GetProperty("voices").GetArrayLength());

        var blank = await Http.PostAsJsonAsync(
            $"{app.BaseUrl}/api/projects/{folder}/characters/{aliceId}/design-prompt/generate", new { prompt = " " });
        Assert.Equal(HttpStatusCode.BadRequest, blank.StatusCode);

        var unknown = await Http.PostAsync(
            $"{app.BaseUrl}/api/projects/{folder}/characters/{Guid.NewGuid()}/design-prompt/render", null);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    /// <summary>
    /// One voice design prompt is a Throughput Run of one: the LLM stream sees it opened and closed
    /// around the completion, so the live hub's run total covers it and the next run starts clean.
    /// </summary>
    [Fact]
    public async Task Generating_a_design_prompt_is_bracketed_as_one_throughput_run()
    {
        var folder = $"api-voice-prompt-run-{Guid.NewGuid():N}";
        await app.SeedProjectAsync(folder, "Prompt Run Book", "P. Author");
        var aliceId = await CharacterIdAsync(folder, "Alice");
        app.FakeAi.LlmReply = _ => "A bright, quick soprano.";

        var runs = new List<LlmStreamEvent>();
        var stream = app.Services.GetRequiredService<EventBroadcaster<LlmStreamEvent>>();
        void Capture(LlmStreamEvent e) { if (e is RunStarted or RunEnded) lock (runs) runs.Add(e); }
        stream.Event += Capture;
        try
        {
            var generate = await Http.PostAsJsonAsync(
                $"{app.BaseUrl}/api/projects/{folder}/characters/{aliceId}/design-prompt/generate",
                new { prompt = "Describe Alice's voice." });
            Assert.Equal(HttpStatusCode.OK, generate.StatusCode);
        }
        finally
        {
            stream.Event -= Capture;
            app.FakeAi.Reset();
        }

        LlmStreamEvent[] captured;
        lock (runs) captured = [.. runs];
        Assert.Collection(captured,
            e => Assert.IsType<RunStarted>(e),
            e => Assert.IsType<RunEnded>(e));
    }
}
