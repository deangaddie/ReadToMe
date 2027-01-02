using System.Text.Json;
using Read2Me.AppData.Entities;
using Read2Me.Services;
using Read2Me.Services.Audio.ParagraphTts.Settings;
using Read2Me.Services.Audio.VoiceDesign.Settings;
using Xunit;

namespace Read2Me.Tests.Services
{
    public class ServiceConfigBaseUrlsTests
    {
        [Fact]
        public void Llm_ReturnsDirectBaseUrl()
        {
            var config = new LlmServerConfig { BaseUrl = "http://localhost:8080" };
            Assert.Equal("http://localhost:8080", ServiceConfigBaseUrls.For(config));
        }

        [Fact]
        public void Llm_BlankBaseUrl_ReturnsNull()
        {
            Assert.Null(ServiceConfigBaseUrls.For(new LlmServerConfig { BaseUrl = " " }));
        }

        [Theory]
        [InlineData("""{"BaseUrl":"http://localhost:8004","ModelId":"m"}""")]
        [InlineData("""{"baseUrl":"http://localhost:8004","modelId":"m"}""")]
        public void Tts_and_voice_design_read_the_url_and_model_whatever_the_keys_case(string settingsJson)
        {
            // Config forms have stored both cases. A case-sensitive read made pre-flight treat the
            // endpoint as unmanaged, so the GPU-swap dialog never appeared.
            var tts = new ParagraphTtsServiceConfig { Type = ParagraphTtsServiceType.Breeze, SettingsJson = settingsJson };
            var design = new VoiceDesignServiceConfig { Type = VoiceDesignServiceType.Breeze, SettingsJson = settingsJson };

            Assert.Equal("http://localhost:8004", ServiceConfigBaseUrls.For(tts));
            Assert.Equal("http://localhost:8004", ServiceConfigBaseUrls.For(design));
            Assert.Equal("m", ServiceConfigModelIds.For(tts));
            Assert.Equal("m", ServiceConfigModelIds.For(design));
        }

        [Fact]
        public void ParagraphTts_Breeze_ReadsBaseUrlFromItsSettingsRecord()
        {
            var config = new ParagraphTtsServiceConfig
            {
                Type = ParagraphTtsServiceType.Breeze,
                SettingsJson = JsonSerializer.Serialize(BreezeParagraphTtsSettings.Recommended with { BaseUrl = "http://localhost:8004" }),
            };
            Assert.Equal("http://localhost:8004", ServiceConfigBaseUrls.For(config));
        }

        [Fact]
        public void VoiceDesign_Breeze_ReadsBaseUrlFromItsSettingsRecord()
        {
            var config = new VoiceDesignServiceConfig
            {
                Type = VoiceDesignServiceType.Breeze,
                SettingsJson = JsonSerializer.Serialize(BreezeVoiceDesignSettings.Recommended with { BaseUrl = "http://localhost:8004" }),
            };
            Assert.Equal("http://localhost:8004", ServiceConfigBaseUrls.For(config));
        }

        [Fact]
        public void Transcription_LocalWhisper_ReadsBaseUrlFromSettingsJson()
        {
            var config = new TranscriptionServiceConfig
            {
                Type = TranscriptionServiceType.LocalWhisper,
                SettingsJson = """{"BaseUrl":"http://localhost:9000"}""",
            };
            Assert.Equal("http://localhost:9000", ServiceConfigBaseUrls.For(config));
        }

        [Fact]
        public void SemanticSimilarity_ReadsBaseUrlFromSettingsJson()
        {
            var config = new SemanticSimilarityServiceConfig
            {
                SettingsJson = """{"BaseUrl":"http://localhost:8200"}""",
            };
            Assert.Equal("http://localhost:8200", ServiceConfigBaseUrls.For(config));
        }

        [Fact]
        public void MalformedJson_ReturnsNull()
        {
            var config = new ParagraphTtsServiceConfig
            {
                Type = ParagraphTtsServiceType.Breeze,
                SettingsJson = "{not json",
            };
            Assert.Null(ServiceConfigBaseUrls.For(config));
        }

        [Fact]
        public void EmptyJsonObject_ReturnsNull()
        {
            var config = new TranscriptionServiceConfig
            {
                Type = TranscriptionServiceType.LocalWhisper,
                SettingsJson = "{}",
            };
            Assert.Null(ServiceConfigBaseUrls.For(config));
        }
    }
}
