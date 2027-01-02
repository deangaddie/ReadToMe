using System.Text.Json;
using Read2Me.AppData.Entities;
using Read2Me.Services.Audio;
using Read2Me.Services.Audio.SemanticSimilarity.Settings;
using Read2Me.Services.Audio.Transcription.Settings;

namespace Read2Me.Services
{
    /// <summary>
    /// Extracts the backend base URL from a service config. Non-LLM configs keep their URL inside
    /// <c>SettingsJson</c>. TTS and voice design configs are read through <see cref="SharedTtsSettings"/>.
    /// Returns null when the config has no URL-bearing settings or the JSON is malformed.
    /// </summary>
    public static class ServiceConfigBaseUrls
    {
        public static string? For(LlmServerConfig config) =>
            NullIfBlank(config.BaseUrl);

        public static string? For(ParagraphTtsServiceConfig config) =>
            NullIfBlank(SharedTtsSettings.Read(config.SettingsJson).BaseUrl);

        public static string? For(TranscriptionServiceConfig config) =>
            config.Type switch
            {
                TranscriptionServiceType.LocalWhisper => NullIfBlank(Parse<LocalWhisperSettings>(config.SettingsJson)?.BaseUrl),
                _ => null,
            };

        public static string? For(VoiceDesignServiceConfig config) =>
            NullIfBlank(SharedTtsSettings.Read(config.SettingsJson).BaseUrl);

        public static string? For(SemanticSimilarityServiceConfig config) =>
            NullIfBlank(Parse<SemanticSimilaritySettings>(config.SettingsJson)?.BaseUrl);

        // Web defaults (case-insensitive, camelCase): SettingsJson blobs are written by different
        // forms — some serialize PascalCase (plain Serialize), some camelCase (Web options). A
        // case-sensitive parse silently misses one of them, making pre-flight treat the endpoint as
        // unmanaged (no GPU-swap dialog).
        private static readonly JsonSerializerOptions ParseOptions = new(JsonSerializerDefaults.Web);

        private static T? Parse<T>(string json) where T : class
        {
            try
            {
                return JsonSerializer.Deserialize<T>(json, ParseOptions);
            }
            catch
            {
                return null;
            }
        }

        private static string? NullIfBlank(string? value) =>
            string.IsNullOrWhiteSpace(value) ? null : value;
    }
}
