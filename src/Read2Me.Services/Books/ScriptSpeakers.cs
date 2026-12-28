using System.Text.RegularExpressions;
using Read2Me.Data;
using Read2Me.Data.Entities;
using Read2Me.Services.Characters;
using Read2Me.Services.Characters.Exchanges;

namespace Read2Me.Services.Books;

/// <summary>
/// Who speaks under each Script label of a book (#685), worked out over all of its labels at once, so the order of
/// the lines doesn't matter.
/// </summary>
/// <param name="ByLabel">The Character of each printed label. A label that is not a name is absent.</param>
/// <param name="Created">The Characters the roster didn't have, in the order the script names them.</param>
internal sealed partial record ScriptSpeakers(IReadOnlyDictionary<string, Guid> ByLabel, IReadOnlyList<Character> Created)
{
    /// <param name="labels">Every label of the book as printed, repeats included, in book order.</param>
    /// <param name="roster">The book's Characters with their aliases.</param>
    public static ScriptSpeakers Resolve(IEnumerable<string> labels, IReadOnlyList<Character> roster)
    {
        // The seed Narrator is a Character of that name, so NARRATOR: needs no rule of its own.
        var known = new Dictionary<string, Guid> { [Key("Narrator")] = ProjectDbContext.NarratorId };
        foreach (var character in roster) known.TryAdd(Key(character.Name), character.Id);
        foreach (var character in roster)
            foreach (var alias in character.Aliases) known.TryAdd(Key(alias.Name), character.Id);

        var printings = labels.Distinct().Where(l => !ScriptLabels.IsNotAName(l))
            .GroupBy(l => Key(ScriptLabels.WithoutExtension(l))).Where(g => g.Key.Length > 0).ToList();
        var single = printings.Where(g => Several().Split(g.Key).Length == 1).Select(g => g.Key).ToHashSet();

        var created = new List<Character>();
        var byLabel = new Dictionary<string, Guid>();
        foreach (var printed in printings)
            foreach (var label in printed) byLabel[label] = SpeakerOf(printed.Key);
        return new(byLabel, created);

        Guid SpeakerOf(string key)
        {
            if (known.TryGetValue(key, out var id)) return id;

            var people = Several().Split(key);
            if (people.Length > 1 && people.All(p => known.ContainsKey(p) || single.Contains(p))) return SpeakerOf(people[0]);

            var character = new Character { Id = Guid.NewGuid(), Name = NameOf(printings.First(g => g.Key == key)) };
            created.Add(character);
            return known[key] = character.Id;
        }
    }

    /// <summary>
    /// One name for all the ways it is printed: a normal one (<c>McKay:</c>) if there is one, else one all in
    /// capitals, which says how <c>MISS PRISM.</c> is written better than <c>Miss PRISM.</c> does.
    /// </summary>
    private static string NameOf(IEnumerable<string> printings) => printings
        .Select(label => WithoutPunctuation(ScriptLabels.WithoutExtension(label)))
        .OrderBy(name => !name.Any(char.IsLower) ? 1 : name.Split(' ').Any(IsCapitalWord) ? 2 : 0)
        .Select(CharacterNames.NormalCase)
        .First();

    private static bool IsCapitalWord(string word) => word.Count(char.IsUpper) >= 2 && !word.Any(char.IsLower);

    /// <summary>The name without case or final punctuation, and with one kind of apostrophe and space.</summary>
    private static string Key(string name) =>
        Spaces().Replace(WithoutPunctuation(name).Replace('’', '\''), " ").ToUpperInvariant();

    private static string WithoutPunctuation(string name) => name.Trim().TrimEnd('.', ':', '-', '—', '–', ' ');

    [GeneratedRegex(" AND ")]
    private static partial Regex Several();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
