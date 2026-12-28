using System.Collections.Frozen;

namespace Read2Me.Services.Characters.Exchanges
{
    /// <summary>
    /// The Script labels that are not names: <c>Q.</c>, <c>A.</c> and the pronouns. Import leaves a
    /// line under one unattributed, and attribution works it out with the rest of its exchange.
    /// </summary>
    internal static class ScriptLabels
    {
        private static readonly FrozenSet<string> NotNames =
            FrozenSet.ToFrozenSet(["Q", "A", "HE", "SHE", "THEY", "IT"], StringComparer.Ordinal);

        /// <summary>True for a Script label that names nobody. Every other label, a group's included, is a name.</summary>
        public static bool IsNotAName(string? label) => label is not null && NotNames.Contains(Key(label));

        /// <summary>The label without case or punctuation, so <c>Q.</c> and <c>Q:</c> are one label.</summary>
        public static string Key(string label) =>
            string.Concat(label.Where(char.IsLetterOrDigit)).ToUpperInvariant();
    }
}
