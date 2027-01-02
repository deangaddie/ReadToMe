using Read2Me.AppData.Entities;
using Read2Me.Services.Audio.ParagraphTts.Settings;
using Read2Me.Services.Audio.SemanticSimilarity.Settings;
using Read2Me.Services.Audio.VoiceDesign.Settings;
using static Read2Me.App.Api.SettingsFieldDto;

namespace Read2Me.App.Api
{
    /// <summary>One choice of an <c>enum</c> field; a null <see cref="Label"/> shows the value.</summary>
    public sealed record SettingsOptionDto(string Value, string? Label);

    /// <summary>
    /// One editable field of a provider's settings record. <see cref="Key"/> is the JSON property
    /// name the provider's <c>*Settings</c> record serialises to, so a sparse patch of these keys
    /// merges straight over the config's <c>settingsJson</c> (<see cref="VoiceDesignSettingsMerge"/>).
    /// A number with both <see cref="Min"/> and <see cref="Max"/> renders as a slider. A
    /// <see cref="Nullable"/> number may be left blank, meaning "use the server's default".
    /// </summary>
    /// <remarks>
    /// Positional with no defaults, so the document reads every field required, as every answer writes
    /// them all (#168). <see cref="Field"/> builds one naming only the parts it sets.
    /// </remarks>
    /// <param name="Kind">One of <c>number</c> | <c>boolean</c> | <c>enum</c> | <c>string</c> | <c>text</c> (a string on the host, not an enum).</param>
    public sealed record SettingsFieldDto(
        string Key,
        string Label,
        string Kind,
        double? Min,
        double? Max,
        double? Step,
        IReadOnlyList<SettingsOptionDto>? Options,
        object? Default,
        string? Help,
        bool Nullable)
    {
        /// <summary>A field with only the parts it names; the rest are null, and it isn't nullable.</summary>
        public static SettingsFieldDto Field(
            string key, string label, string kind, double? Min = null, double? Max = null, double? Step = null,
            IReadOnlyList<SettingsOptionDto>? Options = null, object? Default = null, string? Help = null,
            bool Nullable = false) =>
            new(key, label, kind, Min, Max, Step, Options, Default, Help, Nullable);
    }

    // The fields a provider type exposes, with the recommended default per field: one named record per
    // area, so each document component reads as its area (a generic record would be SettingsSchemaDtoOfX).

    /// <summary>The fields a TTS provider type exposes, with the recommended default per field.</summary>
    public sealed record ParagraphTtsSettingsSchema(ParagraphTtsServiceType Type, IReadOnlyList<SettingsFieldDto> Fields);

    /// <summary>The fields a voice-design provider type exposes, with the recommended default per field.</summary>
    public sealed record VoiceDesignSettingsSchema(VoiceDesignServiceType Type, IReadOnlyList<SettingsFieldDto> Fields);

    /// <summary>The fields a transcription provider type exposes beyond its base URL.</summary>
    public sealed record TranscriptionSettingsSchema(TranscriptionServiceType Type, IReadOnlyList<SettingsFieldDto> Fields);

    /// <summary>The fields a semantic-similarity provider type exposes beyond its base URL.</summary>
    public sealed record SemanticSimilaritySettingsSchema(SemanticSimilarityServiceType Type, IReadOnlyList<SettingsFieldDto> Fields);

    /// <summary>
    /// One static descriptor per TTS / voice-design provider (Angular ticket 16): the tunable fields
    /// of the provider's settings record, each with its allowed range and the <c>Recommended</c>
    /// record's default. Connection settings (<c>baseUrl</c>) and the app-level chunk size are not here —
    /// they are per-config, never per-voice. <c>modelId</c> is here for the config form, but is
    /// per-config too: a per-voice override that carries it is ignored.
    /// </summary>
    public static class ProviderSettingsSchema
    {
        /// <summary>
        /// What one TTS or voice-design type stores: its settings record with nothing set, and the
        /// fields a form shows for it. A new provider type is one more of these.
        /// </summary>
        internal sealed record ProviderShape(object Blank, IReadOnlyList<SettingsFieldDto> Fields);

        /// <exception cref="NotSupportedException">No provider has this type.</exception>
        internal static ProviderShape ShapeOf(ParagraphTtsServiceType type) => type switch
        {
            ParagraphTtsServiceType.Breeze => new(BreezeParagraphTtsSettings.Recommended, BreezeFields()),
            _ => throw new NotSupportedException($"'{type}' is not a paragraph-TTS provider type."),
        };

        /// <inheritdoc cref="ShapeOf(ParagraphTtsServiceType)"/>
        internal static ProviderShape ShapeOf(VoiceDesignServiceType type) => type switch
        {
            VoiceDesignServiceType.Breeze => new(BreezeVoiceDesignSettings.Recommended, BreezeVoiceDesignFields()),
            _ => throw new NotSupportedException($"'{type}' is not a voice-design provider type."),
        };

        public static ParagraphTtsSettingsSchema ParagraphTts(ParagraphTtsServiceType type) => new(type, ShapeOf(type).Fields);

        public static VoiceDesignSettingsSchema VoiceDesign(VoiceDesignServiceType type) => new(type, ShapeOf(type).Fields);

        /// <summary>A Whisper server is its base URL and nothing else.</summary>
        public static TranscriptionSettingsSchema Transcription(TranscriptionServiceType type) => new(type, []);

        /// <summary>Both similarity models share one record; the key is its (unnamed, so PascalCase) JSON property.</summary>
        public static SemanticSimilaritySettingsSchema SemanticSimilarity(SemanticSimilarityServiceType type) => new(type,
        [
            Field(nameof(SemanticSimilaritySettings.PassThreshold), "Pass Threshold", "number", Min: 0.0, Max: 1.0, Step: 0.01,
                Default: new SemanticSimilaritySettings().PassThreshold,
                Help: "Similarity at or above this passes the semantic accuracy check. (0–1, exclusive)"),
        ]);

        /// <summary>Breeze TTS 2 on audio.cpp: camelCase JSON names; a blank seed draws a random one per request.</summary>
        private static IReadOnlyList<SettingsFieldDto> BreezeFields()
        {
            var r = BreezeParagraphTtsSettings.Recommended;
            return
            [
                Field("modelId", "Model", "string", Default: r.ModelId,
                    Help: "The audio.cpp server.json model entry."),
                Field("instructedGuidanceScale", "Instructed Guidance Scale", "number", Min: 1.0, Max: 5.0, Step: 0.1,
                    Default: r.InstructedGuidanceScale,
                    Help: "Guidance scale when the item has voice instructions — higher follows them harder. (1.0–5.0)"),
                Field("plainGuidanceScale", "Plain Guidance Scale", "number", Min: 1.0, Max: 5.0, Step: 0.1,
                    Default: r.PlainGuidanceScale,
                    Help: "Guidance scale when the item has no voice instructions. 1 is fastest. (1.0–5.0)"),
                Field("temperature", "Temperature", "number", Min: 0.0, Max: 2.0, Step: 0.05, Default: r.Temperature,
                    Help: "Sampling randomness. (0.0–2.0)"),
                Field("topK", "Top K", "number", Min: 1, Step: 1, Default: r.TopK,
                    Help: "Top-K sampling cutoff."),
                Field("topP", "Top P", "number", Min: 0.0, Max: 1.0, Step: 0.01, Default: r.TopP,
                    Help: "Nucleus sampling ceiling."),
                Field("seed", "Seed", "number", Min: 0, Step: 1, Default: r.Seed, Nullable: true,
                    Help: "Pin a seed for repeatable output. Leave blank for a random seed per request, so retries differ."),
            ];
        }

        /// <summary>Breeze TTS 2 voice design on audio.cpp: camelCase JSON names; a blank seed draws a random one per request.</summary>
        private static IReadOnlyList<SettingsFieldDto> BreezeVoiceDesignFields()
        {
            var r = BreezeVoiceDesignSettings.Recommended;
            return
            [
                Field("modelId", "Model", "string", Default: r.ModelId,
                    Help: "The audio.cpp server.json model entry."),
                Field("guidanceScale", "Guidance Scale", "number", Min: 1.0, Max: 5.0, Step: 0.1, Default: r.GuidanceScale,
                    Help: "How closely the voice follows the design prompt. (1.0–5.0)"),
                Field("seed", "Seed", "number", Min: 0, Step: 1, Default: r.Seed, Nullable: true,
                    Help: "Pin a seed for repeatable output. Leave blank for a random seed per request, so regenerating differs."),
            ];
        }
    }
}
