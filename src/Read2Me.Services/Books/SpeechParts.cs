using Read2Me.Core.Models;

namespace Read2Me.Services.Books;

/// <summary>
/// The rules by which any script's speech becomes <see cref="ScriptPart"/>s, whatever its syntax: which
/// side of the words a direction stands on, and what becomes of a sound with no words beside it.
/// </summary>
internal static class SpeechParts
{
    /// <summary>Adds a direction: an opening one until something is spoken.</summary>
    public static void AddDirection(this List<ScriptPart> parts, string direction) =>
        parts.Add(new(parts.Exists(p => p.Kind is ScriptPartKind.Spoken)
            ? ScriptPartKind.LaterDirection : ScriptPartKind.OpeningDirection, direction));

    /// <summary>
    /// Adds the text between two directions. The sounds in it stay there for the TTS to perform (#684),
    /// but with no words beside them they have no text to stay in, so each becomes a direction.
    /// </summary>
    public static void AddSpoken(this List<ScriptPart> parts, string text, IReadOnlyCollection<string> sounds, bool hasWords)
    {
        if (sounds.Count > 0 && !hasWords)
            parts.AddRange(sounds.Select(s => new ScriptPart(ScriptPartKind.LaterDirection, s)));
        else
            parts.Add(new(ScriptPartKind.Spoken, text));
    }
}
