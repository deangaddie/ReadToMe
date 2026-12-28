using Read2Me.Core.Models;
using Read2Me.Data.Entities;

namespace Read2Me.Services.Books;

/// <summary>Counts the speeches of one chapter as import stores them, for <see cref="ScriptFound"/>.</summary>
internal sealed class ScriptTally
{
    private readonly List<(string Label, string? Speaker)> _speeches = [];
    private int _unattributed;
    private int _cues;
    private int _narrated;

    /// <param name="speaker">Whom the label names, or null when it is not a name.</param>
    /// <param name="stored">The parts that became items: the speech's own, without the directions its cue took.</param>
    public void Add(ScriptSpeech speech, Character? speaker, IReadOnlyCollection<ScriptPart> stored)
    {
        _speeches.Add((speech.Label, speaker?.Name));
        if (speaker is null && stored.Any(p => p.Kind is ScriptPartKind.Spoken)) _unattributed++;
        _cues += speech.Parts.Count - stored.Count;
        _narrated += stored.Count(p => p.Kind is not ScriptPartKind.Spoken);
    }

    /// <summary>What was found in the chapter, or null when it holds no speech.</summary>
    public ScriptChapter? ToChapter(Chapter chapter, Part part) => _speeches.Count == 0 ? null : new(
        chapter.Id, chapter.Title, part.Title, _speeches.Count, _unattributed, _cues, _narrated,
        [.. _speeches.GroupBy(s => s).OrderByDescending(g => g.Count())
            .Select(g => new ScriptLabelCount(g.Key.Label, g.Count(), g.Key.Speaker))]);
}
