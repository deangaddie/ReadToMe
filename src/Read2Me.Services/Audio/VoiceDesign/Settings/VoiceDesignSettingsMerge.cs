using System.Text.Json;
using System.Text.Json.Nodes;

namespace Read2Me.Services.Audio.VoiceDesign.Settings
{
    /// <summary>
    /// Merges a per-voice settings override (partial JSON) over a config's default
    /// settings JSON, then deserializes the result into the typed settings record.
    /// Only keys present in the override replace the defaults, and the model is never one of them: it
    /// belongs to the config, and a stored override may still name a removed model (ADR 0021).
    /// </summary>
    public static class VoiceDesignSettingsMerge
    {
        public static T Merge<T>(string defaultsJson, string? overrideJson)
        {
            var baseObj = string.IsNullOrWhiteSpace(defaultsJson)
                ? new JsonObject()
                : (JsonNode.Parse(defaultsJson) as JsonObject ?? new JsonObject());

            if (!string.IsNullOrWhiteSpace(overrideJson)
                && JsonNode.Parse(overrideJson) is JsonObject overrideObj)
            {
                foreach (var kvp in overrideObj)
                {
                    if (string.Equals(kvp.Key, nameof(SharedTtsSettings.ModelId), StringComparison.OrdinalIgnoreCase))
                        continue;

                    // Keys match case-insensitively, as the read below does: a record without JSON
                    // names is stored PascalCase ("TopK") while overrides use the schema's camelCase.
                    foreach (var stale in baseObj.Select(p => p.Key)
                                 .Where(k => string.Equals(k, kvp.Key, StringComparison.OrdinalIgnoreCase)).ToList())
                        baseObj.Remove(stale);
                    baseObj[kvp.Key] = kvp.Value?.DeepClone();
                }
            }

            return baseObj.Deserialize<T>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        }
    }
}
