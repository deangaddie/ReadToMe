namespace Read2Me.AppData.Entities
{
    public class LlmServerConfig
    {
        public int Id { get; set; }

        /// <summary>User-facing name for this configuration.</summary>
        public string Name { get; set; } = string.Empty;

        public LlmApiType ApiType { get; set; } = LlmApiType.OpenAiCompatible;

        /// <summary>Server base URL, e.g. http://localhost:8080.</summary>
        public string BaseUrl { get; set; } = string.Empty;

        /// <summary>
        /// Optional bearer token sent as Authorization header. Stored unencrypted, and never answered
        /// by the API (ADR 0019): <c>LlmConfigResponse</c> says only whether one is saved.
        /// </summary>
        public string? ApiKey { get; set; }

        /// <summary>Optional model id. Omitted from the request when null/blank.</summary>
        public string? Model { get; set; }

        // Optional request parameters. Null => not sent, server default applies.
        public double? Temperature { get; set; }
        public double? TopP { get; set; }
        public int? MaxTokens { get; set; }
        public double? FrequencyPenalty { get; set; }
        public double? PresencePenalty { get; set; }

        /// <summary>
        /// Character paragraphs sent per attribution request. 1 = one paragraph per request;
        /// greater values batch consecutive unassigned character paragraphs into a single prompt.
        /// </summary>
        public int AttributionBatchSize { get; set; } = 1;

        /// <summary>
        /// Which attribution prompt tier this server uses. Simple = explicit-tag-only prompt,
        /// for small models that would otherwise guess a speaker instead of escalating.
        /// </summary>
        public AttributionPromptStyle PromptStyle { get; set; } = AttributionPromptStyle.Full;

        /// <summary>
        /// True when this endpoint can switch the loaded model on demand (llama.cpp router with
        /// <c>--models-max 1</c> autoload). Gates the switch-and-wait model-load path; non-switchable
        /// endpoints (remote OpenAI-compatible servers) leave this false.
        /// </summary>
        public bool SupportsModelSwitch { get; set; }
    }
}
