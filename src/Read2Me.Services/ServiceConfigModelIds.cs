using Read2Me.AppData.Entities;
using Read2Me.Services.Audio;

namespace Read2Me.Services
{
    /// <summary>
    /// The model a config names: an LLM config's <c>Model</c> (a llama preset), or the audio.cpp model
    /// id (an entry in <c>server.json</c>) in a TTS or voice-design config's <c>SettingsJson</c>.
    /// Returns null when the JSON is malformed or the model is blank.
    /// </summary>
    public static class ServiceConfigModelIds
    {
        public static string? For(LlmServerConfig config) =>
            NullIfBlank(config.Model);

        public static string? For(ParagraphTtsServiceConfig config) =>
            NullIfBlank(SharedTtsSettings.Read(config.SettingsJson).ModelId);

        public static string? For(VoiceDesignServiceConfig config) =>
            NullIfBlank(SharedTtsSettings.Read(config.SettingsJson).ModelId);

        private static string? NullIfBlank(string? value) =>
            string.IsNullOrWhiteSpace(value) ? null : value;
    }
}
