using System.Text.Json;
using Read2Me.AppData.Entities;
using Read2Me.Services.Audio.AudioCpp;
using Read2Me.Services.Audio.ParagraphTts;
using Read2Me.Services.Audio.ParagraphTts.Settings;
using Read2Me.Services.Audio.VoiceDesign;
using Read2Me.Services.Audio.VoiceDesign.Settings;
using Xunit;

namespace Read2Me.Tests.Services.Audio
{
    /// <summary>
    /// <c>Infra/audiocpp/app-options.json</c> is what <c>Infra/scripts/audiocpp-options.ps1</c> compares
    /// with the running server, so it has to name exactly the options the clients send.
    /// </summary>
    public class AudioCppAppOptionsTests
    {
        private static readonly string Folder = Path.Combine(AppContext.BaseDirectory, "AudioCpp");

        private sealed class RecordingAudioCpp : IAudioCppClient
        {
            public List<AudioCppSpeechRequest> Requests { get; } = [];

            public Task<Stream> SpeakAsync(string baseUrl, AudioCppSpeechRequest request, CancellationToken ct)
            {
                Requests.Add(request);
                return Task.FromResult<Stream>(new MemoryStream());
            }
        }

        [Fact]
        public async Task It_names_every_model_in_server_json_and_exactly_the_options_the_clients_send()
        {
            var audioCpp = new RecordingAudioCpp();
            await new BreezeParagraphTtsClient(audioCpp).GenerateAsync("Hello.", "whispering", new MemoryStream([1]),
                new ParagraphTtsServiceConfig { SettingsJson = JsonSerializer.Serialize(BreezeParagraphTtsSettings.Recommended) },
                null, "the transcript");
            await new BreezeVoiceDesignClient(audioCpp).DesignVoiceAsync(
                new VoiceDesignServiceConfig { SettingsJson = JsonSerializer.Serialize(BreezeVoiceDesignSettings.Recommended) },
                "A calm narrator.", "Hello.", null);
            var sent = audioCpp.Requests.GroupBy(r => r.ModelId)
                .ToDictionary(g => g.Key, g => g.SelectMany(r => r.Options.Keys).Distinct().Order().ToArray());

            var listed = JsonSerializer.Deserialize<Dictionary<string, string[]>>(
                await File.ReadAllTextAsync(Path.Combine(Folder, "app-options.json")))!;
            using var server = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(Folder, "server.json")));
            var served = server.RootElement.GetProperty("models").EnumerateArray().Select(m => m.GetProperty("id").GetString()!);

            Assert.Equal(sent.Keys.Order(), listed.Keys.Order());
            Assert.All(sent, s => Assert.Equal(s.Value, listed[s.Key].Order()));
            Assert.Equal(served.Order(), listed.Keys.Order());
        }
    }
}
