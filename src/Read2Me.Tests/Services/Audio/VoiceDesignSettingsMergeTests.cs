using Read2Me.Services.Audio.ParagraphTts.Settings;
using Read2Me.Services.Audio.VoiceDesign.Settings;
using Xunit;

namespace Read2Me.Tests.Services.Audio
{
    public class VoiceDesignSettingsMergeTests
    {
        private static BreezeParagraphTtsSettings Merge(string defaults, string? overrideJson)
            => VoiceDesignSettingsMerge.Merge<BreezeParagraphTtsSettings>(defaults, overrideJson);

        private const string Defaults =
            """{"baseUrl":"http://localhost:8004","modelId":"breeze-q8","temperature":0.7,"topK":40,"maxChunkChars":350}""";

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("{}")]
        public void Without_an_override_the_config_stands(string? overrideJson)
        {
            var r = Merge(Defaults, overrideJson);

            Assert.Equal("http://localhost:8004", r.BaseUrl);
            Assert.Equal("breeze-q8", r.ModelId);
            Assert.Equal(0.7, r.Temperature);
            Assert.Equal(40, r.TopK);
            Assert.Equal(350, r.MaxChunkChars);
        }

        [Fact]
        public void An_override_replaces_only_its_own_keys()
        {
            var r = Merge(Defaults, """{"temperature":1.1}""");

            Assert.Equal(1.1, r.Temperature);
            Assert.Equal(40, r.TopK);
            Assert.Equal("http://localhost:8004", r.BaseUrl);
        }

        [Fact]
        public void A_camel_case_override_replaces_a_pascal_case_stored_key()
        {
            // Config forms have stored PascalCase; per-voice overrides use the schema's camelCase keys.
            var r = Merge("""{"BaseUrl":"http://localhost:8004","TopK":50,"Temperature":0.9}""", """{"topK":20}""");

            Assert.Equal(20, r.TopK);
            Assert.Equal(0.9, r.Temperature);
        }

        [Theory]
        [InlineData("modelId")]
        [InlineData("ModelId")]
        public void An_override_cannot_change_the_model(string key)
        {
            var r = Merge(Defaults, $$"""{"{{key}}":"voxcpm2","temperature":1.1}""");

            Assert.Equal("breeze-q8", r.ModelId);
            Assert.Equal(1.1, r.Temperature);
        }

        [Fact]
        public void Keys_the_settings_dont_know_are_ignored()
        {
            // What a voice tuned for a removed model still stores.
            var r = Merge(
                """{"baseUrl":"http://localhost:8004","carrierPrefixEnabled":true}""",
                """{"cfg_value":3.5,"retry_badcase":false,"language":"en"}""");

            Assert.Equal(new BreezeParagraphTtsSettings { BaseUrl = "http://localhost:8004" }, r);
        }

        [Fact]
        public void A_malformed_override_throws()
        {
            Assert.ThrowsAny<System.Text.Json.JsonException>(() => Merge(Defaults, "not json"));
        }
    }
}
