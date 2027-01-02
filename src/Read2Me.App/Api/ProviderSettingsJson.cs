using System.Text.Json;
using Read2Me.AppData.Entities;
using Read2Me.Services.Audio.SemanticSimilarity.Settings;
using Read2Me.Services.Audio.Transcription.Settings;

namespace Read2Me.App.Api
{
    /// <summary>
    /// Rewrites a provider config's <c>settingsJson</c> into one canonical stored text (Angular
    /// ticket 22): read leniently into the provider's <c>*Settings</c> record, written with the
    /// serializer options that provider's blobs have always been stored with. Whatever key case or
    /// order a client sends, the same string is left behind — and the services that read these
    /// blobs case-sensitively always find their keys.
    /// </summary>
    public static class ProviderSettingsJson
    {
        private static readonly JsonSerializerOptions Lenient = new() { PropertyNameCaseInsensitive = true };

        /// <exception cref="JsonException">The text is not a JSON object of the provider's shape.</exception>
        /// <exception cref="NotSupportedException">No provider has the config's type.</exception>
        public static void Canonicalize(ParagraphTtsServiceConfig config) =>
            config.SettingsJson = Rewrite(config.SettingsJson, ProviderSettingsSchema.ShapeOf(config.Type).Blank);

        /// <inheritdoc cref="Canonicalize(ParagraphTtsServiceConfig)"/>
        public static void Canonicalize(VoiceDesignServiceConfig config) =>
            config.SettingsJson = Rewrite(config.SettingsJson, ProviderSettingsSchema.ShapeOf(config.Type).Blank);

        /// <inheritdoc cref="Canonicalize(ParagraphTtsServiceConfig)"/>
        public static void Canonicalize(TranscriptionServiceConfig config) => config.SettingsJson = config.Type switch
        {
            TranscriptionServiceType.LocalWhisper => Rewrite(config.SettingsJson, new LocalWhisperSettings()),
            _ => config.SettingsJson,
        };

        /// <inheritdoc cref="Canonicalize(ParagraphTtsServiceConfig)"/>
        public static void Canonicalize(SemanticSimilarityServiceConfig config) =>
            config.SettingsJson = Rewrite(config.SettingsJson, new SemanticSimilaritySettings());

        /// <summary>The similarity settings of a stored config; the record's defaults when the blob is blank.</summary>
        public static SemanticSimilaritySettings ReadSimilarity(SemanticSimilarityServiceConfig config) =>
            Read(config.SettingsJson, new SemanticSimilaritySettings());

        /// <param name="blank">What a blank blob means — the provider's settings record with nothing set.</param>
        private static string Rewrite(string json, object blank) =>
            JsonSerializer.Serialize(Read(json, blank));

        private static TSettings Read<TSettings>(string json, TSettings blank) where TSettings : class =>
            string.IsNullOrWhiteSpace(json)
                ? blank
                : (TSettings?)JsonSerializer.Deserialize(json, blank.GetType(), Lenient) ?? blank;
    }
}
