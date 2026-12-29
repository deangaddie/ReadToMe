using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Read2Me.Core.Models;
using Read2Me.Services.Books;
using Read2Me.TestUtils;
using Xunit;

namespace Read2Me.Tests.Services.UseCases;

/// <summary>
/// Scores the real import of the script test set against hand-checked expected files (#696). The set and its format
/// are described in <c>ScriptTestSet/README.md</c>.
/// </summary>
public sealed partial class ScriptImportScoreTests
{
    private static readonly string Folder = Path.Combine(SourceTree.Root, "Read2Me.Tests", "ScriptTestSet");

    /// <summary>One item as stored: the speaker's name, or "?" for nobody.</summary>
    private sealed record Item(string Speaker, string Text, string Values)
    {
        public string? Label => ScriptLabel().Match(Values) is { Success: true } m ? m.Groups[1].Value : null;
        public string? Cue => DeliveryCue().Match(Values) is { Success: true } m ? m.Groups[1].Value : null;
    }

    private sealed record Expected(
        string Kind, string? Text, string? Label, string? Speaker, string? Opening, string? OpeningKind, string? Spoken, string[]? Later);

    // round: the text's round brackets are directions. atLeast: what import finds today, never below #696's minimum.
    [Theory]
    [InlineData("earnest", "texts/pg844.epub", false, 879, 879)]
    [InlineData("earnest", "texts/pg844.txt", false, 879, 879)]
    [InlineData("pygmalion", "texts/pg3825.epub", false, 1025, 1022)]
    [InlineData("pygmalion", "texts/pg3825.txt", false, 1025, 1022)]
    [InlineData("anthony", "texts/pg18281.txt", false, 701, 701)]
    [InlineData("savannah", "texts/pg36306.txt", false, 1339, 1309)]
    [InlineData("moby-dick-40", "texts/pg2701.epub", true, 45, 45)]
    [InlineData("moby-dick-40", "texts/pg2701.txt", true, 45, 45)]
    [InlineData("paradise-debutante", "texts/pg805.epub", true, 368, 368)]
    [InlineData("paradise-debutante", "texts/pg805.txt", true, 368, 368)]
    [InlineData("lighthouse", "written/lighthouse.txt", false, 6, 6)]
    [InlineData("the-ferry-inquiry", "written/the-ferry-inquiry.txt", false, 14, 14)]
    public async Task AScript_ImportsAsItsExpectedFileSays(string id, string file, bool round, int speeches, int atLeast)
    {
        var expected = (await File.ReadAllLinesAsync(Path.Combine(Folder, "expected", id + ".jsonl")))
            .Where(l => l.Length > 0)
            .Select(l => JsonSerializer.Deserialize<Expected>(l, JsonSerializerOptions.Web)!).ToList();
        var path = Path.Combine(Folder, file);
        var dump = await ImportDump.OfFileAsync(path);
        var dumpPath = Path.Combine(AppContext.BaseDirectory, "ImportDumps", "scripts", Path.GetFileName(file) + ".dump");
        Directory.CreateDirectory(Path.GetDirectoryName(dumpPath)!);
        await File.WriteAllTextAsync(dumpPath, dump.FullText);

        var spoken = expected.Where(e => e.Kind == "speech").ToList();
        Assert.Equal(speeches, spoken.Count);
        var now = Paragraphs(dump.FullText);
        var imported = now.Where(p => p.Exists(i => i.Values.Contains("ScriptLabel="))).ToList();
        var pairs = Align(
            [.. spoken.Select(e => Letters(WithoutDirections(e.Spoken!, round)))],
            [.. imported.Select(p => Letters(WithoutDirections(string.Join(" ", p.Where(IsSpoken).Select(i => i.Text)), round)))]);

        var problems = new List<string>();
        var wrong = 0;
        foreach (var (e, i) in spoken.Select((e, i) => (e, i)))
        {
            if (!pairs.TryGetValue(i, out var at))
            {
                problems.Add($"missed: {e.Label} {e.Spoken}");
                continue;
            }
            var items = imported[at];
            var said = items.Where(IsSpoken).ToList();
            var speaker = e.Speaker ?? "?";
            if (!said.TrueForAll(x => x.Speaker.Equals(speaker, StringComparison.OrdinalIgnoreCase)
                    && x.Values.Contains("SpeakerProtected=True") == (e.Speaker is not null)))
            {
                wrong++;
                problems.Add($"speaker: {e.Label} got {string.Join(", ", said.Select(x => x.Speaker))}");
            }
            if (!OpeningIsSorted(e, items, said))
            {
                wrong++;
                problems.Add($"opening direction: {e.Label} {e.Opening} ({e.OpeningKind}) got the cue {said[0].Cue}");
            }
            var lost = WordsOf($"{e.Label} {e.Opening} {e.Spoken}").ToList();
            foreach (var word in WordsOf($"{said[0].Label} {string.Join(" ", items.Select(x => $"{x.Cue} {x.Text}"))}")) lost.Remove(word);
            if (lost.Count > 0)
            {
                wrong++;
                problems.Add($"words lost: {string.Join(" ", lost)} of {e.Label} {e.Opening} {e.Spoken}");
            }
        }

        // A missed speech is read aloud where it stands, label and all. Speeches printed side by side come out mixed.
        var all = Letters(string.Concat(now.SelectMany(p => p).Select(i => $"{i.Label} {i.Text} ")));
        foreach (var e in spoken.Where((_, i) => !pairs.ContainsKey(i))
                     .Where(e => !new[] { e.Label, e.Opening, e.Spoken }.OfType<string>().All(t => all.Contains(Letters(t)))))
        {
            wrong++;
            problems.Add($"words lost of a missed speech: {e.Label} {e.Opening} {e.Spoken}");
        }

        var found = pairs.Values.ToHashSet();
        var invented = imported.Where((_, i) => !found.Contains(i)).ToList();
        problems.AddRange(invented.Select(p => "not expected: " + string.Join(" | ", p.Select(i => i.Text))));
        // A missed speech keeps its line, which may have joined the lines around it.
        var missed = spoken.Where((_, i) => !pairs.ContainsKey(i)).Select(e => Letters(e.Spoken!)).ToList();
        var outside = await ChangedOutsideAsync(path, now, expected);
        outside.RemoveAll(text => missed.Exists(m => Letters(text).EndsWith(m, StringComparison.Ordinal)));
        problems.AddRange(outside.Select(text => "changed outside: " + text));

        TestContext.Current.TestOutputHelper?.WriteLine(
            $"{Path.GetFileName(file)}: found {pairs.Count} of {speeches}, wrong {wrong}, unmatched {invented.Count}, changed outside {outside.Count}\n"
            + string.Join("\n", problems));
        Assert.True(pairs.Count >= atLeast && wrong == 0 && outside.Count == 0 && invented.Count <= speeches - pairs.Count,
            $"{file}: found {pairs.Count} of {speeches}\n{string.Join("\n", problems.Take(20))}\nFull dump: {dumpPath}");
    }

    /// <summary>
    /// The digests in <c>ImportBaselines/scripts</c> were made by the import from before scripts were detected. Three
    /// chapters were redone since, for the text #681 put back.
    /// </summary>
    [Theory]
    [InlineData("pg2701.epub", "CHAPTER 40. Midnight, Forecastle.")]
    [InlineData("pg805.epub", "CHAPTER 1. The Debutante")]
    public async Task ANovelWithAScriptChapter_ChangesOnlyThere(string file, string chapter)
    {
        var before = await File.ReadAllLinesAsync(Path.Combine(
            SourceTree.Root, "Read2Me.Tests", "Services", "UseCases", "ImportBaselines", "scripts", file + ".txt"));

        var now = (await ImportDump.OfFileAsync(Path.Combine(Folder, "texts", file))).Digests(withTitles: true);

        Assert.Equal(before.Length, now.Count);
        // The first line is the book itself, which gained the Characters.
        Assert.Equal(["(the book itself)", chapter], now.Except(before).Select(l => l.Split('\t')[3]));
    }

    /// <summary>An EPUB keeps its contents list, and a novel's script section has no acts (#698).</summary>
    [Theory]
    [InlineData("pg844.txt", "<null>|FIRST ACT|SECOND ACT|THIRD ACT")]
    [InlineData("pg3825.txt", "<null>|ACT I|ACT II|ACT III|ACT IV|ACT V")]
    [InlineData("pg805.txt", "source")]
    public async Task ActHeadings_StartTheChaptersOfATextFile(string file, string chapters)
    {
        var dump = await ImportDump.OfFileAsync(Path.Combine(Folder, "texts", file));

        Assert.Equal(chapters.Split('|'), dump.Sections.Skip(1).Select(s => s.Title));
    }

    // ── scoring ──────────────────────────────────────────────────────────

    /// <summary>Only a direction about delivery may be a cue. Which of those are is ScriptDirectionTests'.</summary>
    private static bool OpeningIsSorted(Expected speech, List<Item> items, List<Item> said)
    {
        if (speech.Opening is null) return said.TrueForAll(i => i.Cue is null);
        var opening = Letters(speech.Opening);
        if (items.Exists(i => i.Speaker == "Narrator" && Letters(i.Text).Contains(opening))) return said.TrueForAll(i => i.Cue is null);
        return speech.OpeningKind == "delivery" && Letters(said[0].Cue ?? "") == opening
            && said[0].Values.Contains("CueProtected=True") && said.Skip(1).All(i => i.Cue is null);
    }

    private static IEnumerable<string> WordsOf(string text) =>
        Word().Matches(text.Normalize(NormalizationForm.FormKC).ToLowerInvariant()).Select(m => m.Value);

    private static bool IsSpoken(Item item) => item.Values.Contains("ScriptLabel=");

    /// <summary>
    /// Paragraphs the readers gave that the Book no longer holds, except those that hold words of a speech, and in a
    /// text file the lines of the script section that joined.
    /// </summary>
    private static async Task<List<string>> ChangedOutsideAsync(string path, List<List<Item>> now, List<Expected> expected)
    {
        var isEpub = path.EndsWith(".epub", StringComparison.Ordinal);
        var before = isEpub
            ? (await new EpubFileReader(Options.Create(new EpubImportOptions()), NullLogger<EpubFileReader>.Instance).ReadAsync(path)).Content
            : await new TextFileReader(NullLogger<TextFileReader>.Instance).ReadAsync(path);
        var ofScript = Letters(string.Join(" ", expected.Where(e => e.Kind == "speech" || !isEpub)
            .Select(e => e.Kind == "speech" ? $"{e.Label} {e.Opening} {e.Spoken}" : e.Text)));

        var left = now.Select(p => string.Concat(p.Select(i => i.Text))).CountBy(t => t).ToDictionary();
        var changed = new List<string>();
        foreach (var text in before.Volumes.SelectMany(v => v.Parts).SelectMany(p => p.Chapters)
                     .SelectMany(c => c.Paragraphs).Select(p => p.Text))
        {
            if (left.GetValueOrDefault(text) > 0) left[text]--;
            else if (!ofScript.Contains(Letters(text))) changed.Add(text);
        }
        return changed;
    }

    private static List<List<Item>> Paragraphs(string dump)
    {
        var paragraphs = new List<List<Item>>();
        foreach (var line in dump.Split('\n'))
        {
            if (line.StartsWith("paragraph", StringComparison.Ordinal)) paragraphs.Add([]);
            else if (line.Split('\t') is ["", _, var speaker, var text, .. var values])
                paragraphs[^1].Add(new(speaker, text, string.Concat(values)));
        }
        return paragraphs;
    }

    /// <summary>The longest run of equal texts in the same order, so one miss can't shift the rest.</summary>
    private static Dictionary<int, int> Align(string[] a, string[] b)
    {
        var longest = new ushort[a.Length + 1, b.Length + 1];
        for (var i = a.Length - 1; i >= 0; i--)
            for (var j = b.Length - 1; j >= 0; j--)
                longest[i, j] = a[i] == b[j]
                    ? (ushort)(longest[i + 1, j + 1] + 1)
                    : Math.Max(longest[i + 1, j], longest[i, j + 1]);

        var pairs = new Dictionary<int, int>();
        for (int i = 0, j = 0; i < a.Length && j < b.Length;)
        {
            if (a[i] == b[j]) pairs[i++] = j++;
            else if (longest[i + 1, j] >= longest[i, j + 1]) i++;
            else j++;
        }
        return pairs;
    }

    private static string WithoutDirections(string text, bool round)
    {
        text = SquareBrackets().Replace(text, " ");
        return round ? RoundBrackets().Replace(text, " ") : text;
    }

    /// <summary>The words without case, spaces and punctuation. A speech of only <c>!!!</c> is its punctuation.</summary>
    private static string Letters(string text)
    {
        var letters = string.Concat(text.Normalize(NormalizationForm.FormKC).Where(char.IsLetterOrDigit)).ToLowerInvariant();
        return letters.Length > 0 ? letters : text.Trim();
    }

    [GeneratedRegex(@"\[[^\]]*\]")]
    private static partial Regex SquareBrackets();

    [GeneratedRegex(@"\([^)]*\)")]
    private static partial Regex RoundBrackets();

    [GeneratedRegex(@"[\p{L}\p{N}]+")]
    private static partial Regex Word();

    // As the dump prints the values, in the order of their names.
    [GeneratedRegex(@"[{ ]ScriptLabel=(.*?)(?:; |\}$)")]
    private static partial Regex ScriptLabel();

    [GeneratedRegex(@"[{ ]VoiceInstructions=(.*?)\}$")]
    private static partial Regex DeliveryCue();
}
