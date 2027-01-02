using System.Text.Json;

namespace Read2Me.Services.Audio
{
    /// <summary>
    /// The settings every paragraph-TTS and voice-design provider stores under the same names,
    /// whatever its type. The one place they are read without knowing the provider; each client reads
    /// its own record for the rest.
    /// </summary>
    public sealed record SharedTtsSettings
    {
        public const int DefaultMaxChunkChars = 500;

        /// <summary>The audio.cpp server; null when the config has none.</summary>
        public string? BaseUrl { get; init; }

        /// <summary>The audio.cpp <c>server.json</c> model entry; null when the config names none.</summary>
        public string? ModelId { get; init; }

        /// <summary>Max characters per TTS chunk (soft cap). Paragraph TTS only.</summary>
        public int MaxChunkChars { get; init; } = DefaultMaxChunkChars;

        // Web defaults match keys case-insensitively: stored settings have used both "baseUrl" and "BaseUrl".
        private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

        /// <summary>The shared settings in <paramref name="settingsJson"/>, or the defaults when it is blank or malformed.</summary>
        public static SharedTtsSettings Read(string settingsJson)
        {
            try
            {
                return JsonSerializer.Deserialize<SharedTtsSettings>(settingsJson, Options) ?? new();
            }
            catch (JsonException)
            {
                return new();
            }
        }
    }
}
