using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http;
using Read2Me.AppData.Entities;

namespace Read2Me.App.Api
{
    /// <summary>
    /// An LLM config as the API answers it: everything but its key, which no route returns (ADR 0019).
    /// </summary>
    /// <param name="HasApiKey">A key is saved.</param>
    public sealed record LlmConfigResponse(
        int Id,
        string Name,
        LlmApiType ApiType,
        string BaseUrl,
        bool HasApiKey,
        string? Model,
        double? Temperature,
        double? TopP,
        int? MaxTokens,
        double? FrequencyPenalty,
        double? PresencePenalty,
        int AttributionBatchSize,
        AttributionPromptStyle PromptStyle,
        bool SupportsModelSwitch)
    {
        public static LlmConfigResponse From(LlmServerConfig c) => new(
            c.Id, c.Name, c.ApiType, c.BaseUrl, !string.IsNullOrWhiteSpace(c.ApiKey), c.Model, c.Temperature, c.TopP,
            c.MaxTokens, c.FrequencyPenalty, c.PresencePenalty, c.AttributionBatchSize, c.PromptStyle,
            c.SupportsModelSwitch);
    }

    /// <summary>An LLM config as a client sends it, to save it or to ask its server for models.</summary>
    public sealed class LlmConfigRequest
    {
        private static readonly LlmServerConfig Defaults = new();

        /// <summary>Names the saved config whose key an absent <c>apiKey</c> keeps; a PUT takes it from the route.</summary>
        public int Id { get; set; }
        public string Name { get; set; } = Defaults.Name;
        public LlmApiType ApiType { get; set; } = Defaults.ApiType;
        public string BaseUrl { get; set; } = Defaults.BaseUrl;

        /// <summary>
        /// Absent keeps the saved key, null (or blank) clears it, a value replaces it. Absent is refused
        /// when a key is saved and <c>baseUrl</c> names another server.
        /// </summary>
        // The ignore condition is what makes the document mark the property optional.
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? ApiKey
        {
            get;
            set
            {
                field = value;
                ApiKeySent = true;
            }
        }

        /// <summary>The body named <c>apiKey</c>, null included.</summary>
        [JsonIgnore]
        public bool ApiKeySent { get; private set; }

        public string? Model { get; set; }
        public double? Temperature { get; set; }
        public double? TopP { get; set; }
        public int? MaxTokens { get; set; }
        public double? FrequencyPenalty { get; set; }
        public double? PresencePenalty { get; set; }
        public int AttributionBatchSize { get; set; } = Defaults.AttributionBatchSize;
        public AttributionPromptStyle PromptStyle { get; set; } = Defaults.PromptStyle;
        public bool SupportsModelSwitch { get; set; }

        /// <summary>
        /// The config this body describes, its key settled against <paramref name="saved"/> (null when
        /// nothing is saved under the id), or the 422 to answer: a saved key goes only to the server it
        /// was entered for.
        /// </summary>
        public BodyRead<LlmServerConfig> ToConfig(LlmServerConfig? saved)
        {
            var key = string.IsNullOrWhiteSpace(ApiKey) ? null : ApiKey.Trim();
            if (!ApiKeySent && !string.IsNullOrWhiteSpace(saved?.ApiKey))
            {
                if (!IsSameServer(saved.BaseUrl, BaseUrl))
                    return new(null, TypedResults.Problem(
                        "The base URL names a different server, and the saved API key was entered for the old one. Enter the API key again, or remove it.",
                        statusCode: StatusCodes.Status422UnprocessableEntity));
                key = saved.ApiKey;
            }

            return new(new LlmServerConfig
            {
                Id = Id,
                Name = Name,
                ApiType = ApiType,
                BaseUrl = BaseUrl,
                ApiKey = key,
                Model = Model,
                Temperature = Temperature,
                TopP = TopP,
                MaxTokens = MaxTokens,
                FrequencyPenalty = FrequencyPenalty,
                PresencePenalty = PresencePenalty,
                AttributionBatchSize = AttributionBatchSize,
                PromptStyle = PromptStyle,
                SupportsModelSwitch = SupportsModelSwitch,
            }, null);
        }

        /// <summary>Same scheme, host and port. A URL that doesn't parse is the same server only as itself.</summary>
        private static bool IsSameServer(string saved, string sent) =>
            Uri.TryCreate(saved, UriKind.Absolute, out var a) && Uri.TryCreate(sent, UriKind.Absolute, out var b)
                ? Uri.Compare(a, b, UriComponents.SchemeAndServer, UriFormat.SafeUnescaped, StringComparison.OrdinalIgnoreCase) == 0
                : string.Equals(saved, sent, StringComparison.Ordinal);
    }
}
