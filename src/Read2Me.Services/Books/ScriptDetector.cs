// PROTOTYPE (#674), never merged. Finds script sections in one chapter and turns their labelled blocks into speeches.
// Pure: paragraphs in, paragraphs out. A chapter with no script section comes back untouched, same instance.
using System.Text.RegularExpressions;
using Read2Me.Core.Models;

namespace Read2Me.Services.Books;

public static partial class ScriptDetector
{
    // The numbers under test. Settable for sweeps.
    public static int MaxGap = 8;      // unlabelled blocks in a row that end a section
    public static int MinSpeeches = 5; // labelled blocks a section needs
    public static int MinReturns = 2;  // times a label comes back after a different one
    public static int WeakShare = 75;  // % of the chapter's blocks, when no label is in capitals or Q/A

    private enum Kind { Initial, Capitals, Above, Weak, WeakAbove }

    private sealed record Label(Kind Kind, string Printed, string Key, string? Opening, string Speech);

    /// <summary>One printed paragraph: its lines, and the paragraphs it came from.</summary>
    private sealed class Block(int first, int count, List<string> lines)
    {
        public int First = first;
        public int Count = count;
        public List<string> Lines = lines;
        public Label? Label;
        public string Text => string.Join(" ", Lines);
    }

    public static List<ParagraphContent> Apply(List<ParagraphContent> paragraphs, Action<string>? log = null)
    {
        var blocks = Blocks(paragraphs);
        foreach (var b in blocks) b.Label = LabelOf(b.Lines);

        var sections = Sections(blocks);
        if (sections.Count == 0) return paragraphs;

        var result = new List<ParagraphContent>();
        var next = 0;
        foreach (var (from, to) in sections)
        {
            for (; next < from; next++) result.AddRange(paragraphs.GetRange(blocks[next].First, blocks[next].Count));

            var section = Speeches(blocks.GetRange(from, to - from + 1));
            var labels = section.Where(b => b.Label is not null).ToList();
            var round = RoundIsDirection(labels);
            log?.Invoke($"{labels.Count} speeches in {section.Count} of {blocks.Count} blocks, round={round}: " +
                string.Join(", ", labels.GroupBy(b => b.Label!.Printed).OrderByDescending(g => g.Count()).Take(12).Select(g => $"{g.Key} {g.Count()}")));
            result.AddRange(section.Select(b => b.Label is { } l
                ? new ParagraphContent(b.Text) { Script = Line(l, round) }
                : new ParagraphContent(b.Text)));
            next = to + 1;
        }
        for (; next < blocks.Count; next++) result.AddRange(paragraphs.GetRange(blocks[next].First, blocks[next].Count));
        return result;
    }

    // ---- 1. Blocks. A text file's paragraphs are single lines; BlankBefore says where a printed paragraph starts.
    private static List<Block> Blocks(List<ParagraphContent> paragraphs)
    {
        var blocks = new List<Block>();
        for (var i = 0; i < paragraphs.Count; i++)
        {
            var p = paragraphs[i];
            if (blocks.Count == 0 || p.BlankBefore) blocks.Add(new Block(i, 1, [.. p.Lines ?? [p.Text]]));
            else
            {
                blocks[^1].Lines.AddRange(p.Lines ?? [p.Text]);
                blocks[^1].Count++;
            }
        }
        // No blank lines to go by: every line is its own block.
        if (blocks.Count <= 2 && paragraphs.Count > 10)
            return [.. paragraphs.Select((p, i) => new Block(i, 1, [p.Text]))];
        return blocks;
    }

    // ---- 2. Labels.
    private const string Word = @"[\p{Lu}\p{N}](?:[\p{Lu}\p{N}’'-]*[\p{Lu}\p{N}])?";
    // Capitals, with "Miss"/"Mrs." and "and"/"of" allowed among them. A title's full stop is part of the name.
    private const string CapsName = @"(?:(?:MRS?|MS|DR|ST|Mrs?|Ms|Dr|St|REV|Rev|HON|Hon|CAPT|Capt|SGT|Sgt)\.\s|Miss\s|" + Word + @"\s(?:and\s|of\s)?){0,6}" + Word;
    private const string Direction = @"(?:\[[^\]]*\]|\((?:[^()]|\([^()]*\))*\))";
    private const string MixedName = @"\p{Lu}[\p{L}’'-]*\.?(?:\s(?:\p{Lu}[\p{L}’'-]*\.?|of|the)){0,4}";

    [GeneratedRegex(@"^(?<name>[QA])(?<end>[.:])\s+(?:(?<dir>" + Direction + @")\s*)?(?<speech>\S.*)$")]
    private static partial Regex InitialLabel();
    [GeneratedRegex(@"^(?<name>" + CapsName + @")(?:(?<end>[.:]|--|—)\s*(?:(?<dir>" + Direction + @")[.:,]?\s*)?|\s(?<dir>" + Direction + @")[.:]?\s*)(?<speech>[^\s,;)].*)$")]
    private static partial Regex CapsLabel();
    [GeneratedRegex(@"^(?<name>" + CapsName + @")(?<end>[.:]?)(?:\s*(?<ext>\([^()]*\)))?$")]
    private static partial Regex CapsAlone();
    [GeneratedRegex(@"^(?<name>" + MixedName + @")(?<end>:)\s+(?:(?<dir>" + Direction + @")\s*)?(?<speech>\S.*)$")]
    private static partial Regex MixedLabel();
    [GeneratedRegex(@"^(?<name>" + MixedName + @")(?<end>:?)$")]
    private static partial Regex MixedAlone();
    [GeneratedRegex(@"^(?<dir>" + Direction + @")[.,]?\s*(?<speech>\S.*)$")]
    private static partial Regex OpeningDirection();
    // Words that number or head a part of a book, and names that are only a title.
    [GeneratedRegex(@"^(?:(?:CHAPTER|BOOK|PART|VOLUME|VOL|ACT|SCENE|SECTION|CANTO|LETTER|STAVE|NOTE|FIG|FIGURE|PLATE|TABLE|APPENDIX)\b|(?:MRS?|MS|DR|ST|MISS|REV|HON|CAPT|SGT)$|BY\b|INT$|EXT$|.*\s(?:MRS?|MS|DR|ST|REV|HON|CAPT|SGT)$|[\p{N}\W]+$|[IVXLC]+$)", RegexOptions.IgnoreCase)]
    private static partial Regex NotALabel();

    [GeneratedRegex(@"\s\p{Lu}$")]
    private static partial Regex MiddleInitial();

    private static Label? LabelOf(List<string> lines)
    {
        var first = Clean(lines[0]);
        var text = Clean(string.Join(" ", lines));

        if (InitialLabel().Match(text) is { Success: true } q) return Make(Kind.Initial, q);
        if (lines.Count > 1)
        {
            var rest = Clean(string.Join(" ", lines.Skip(1)));
            if (CapsAlone().Match(first) is { Success: true } above && IsName(above, capitals: true)) return MakeAbove(Kind.Above, above, rest);
            if (MixedAlone().Match(first) is { Success: true } mixed && IsName(mixed, capitals: false)) return MakeAbove(Kind.WeakAbove, mixed, rest);
        }
        if (CapsLabel().Match(text) is { Success: true } caps && IsName(caps, capitals: true)) return Make(Kind.Capitals, caps);
        if (MixedLabel().Match(text) is { Success: true } weak && IsName(weak, capitals: false)) return Make(Kind.Weak, weak);
        return null;

        static string Clean(string s) => s.Replace("_", "").Trim();
        static bool IsName(Match m, bool capitals) => !NotALabel().IsMatch(m.Groups["name"].Value)
            && !(m.Groups["end"].Value == "." && MiddleInitial().IsMatch(m.Groups["name"].Value))
            && (!capitals || m.Groups["name"].Value.Count(char.IsUpper) >= 2);
        static string KeyOf(Match m) => m.Groups["name"].Value.ToUpperInvariant();
        static Label Make(Kind kind, Match m) => new(kind, m.Groups["name"].Value + m.Groups["end"].Value, KeyOf(m),
            m.Groups["dir"] is { Success: true } d ? d.Value : null, m.Groups["speech"].Value.Trim());
        static Label MakeAbove(Kind kind, Match m, string rest)
        {
            var d = OpeningDirection().Match(rest);
            return new(kind, m.Groups["name"].Value + m.Groups["end"].Value, KeyOf(m), d.Success ? d.Groups["dir"].Value : null,
                d.Success ? d.Groups["speech"].Value : rest);
        }
    }

    // ---- 3. Sections: runs of labelled blocks that read like a conversation.
    private static List<(int From, int To)> Sections(List<Block> blocks)
    {
        var strong = Runs(blocks, b => b.Label is { Kind: Kind.Initial or Kind.Capitals or Kind.Above })
            .Select(run => TrimEdges(blocks, run)).Where(run => IsConversation(run.Select(i => blocks[i].Label!))).ToList();

        if (strong.Count == 0)
        {
            // Labels like "Marta:" or a bare "Marta" look like any other text, so the whole chapter has to be a script.
            var weak = Runs(blocks, b => b.Label is not null)
                .Where(run => IsConversation(run.Select(i => blocks[i].Label!)) && run.Count * 100 >= blocks.Count * WeakShare).ToList();
            return [.. weak.Select(r => (r[0], r[^1]))];
        }

        // Other labels are accepted inside a section once the section is certain, and known names anywhere in the chapter.
        var known = strong.SelectMany(r => r).Select(i => blocks[i].Label!).Where(l => l.Kind is not Kind.Initial).Select(l => l.Key).ToHashSet();
        var knownPrinted = strong.SelectMany(r => r).Select(i => blocks[i].Label!.Printed.ToUpperInvariant()).ToHashSet();
        var inStrong = strong.SelectMany(r => Enumerable.Range(r[0], r[^1] - r[0] + 1)).ToHashSet();
        var weakCounts = blocks.Where((b, i) => b.Label?.Kind is Kind.Weak && inStrong.Contains(i)).GroupBy(b => b.Label!.Key).ToDictionary(g => g.Key, g => g.Count());
        for (var i = 0; i < blocks.Count; i++)
        {
            if (blocks[i].Label is not { } l) continue;
            var keep = l.Kind switch
            {
                Kind.Weak => knownPrinted.Contains(l.Printed.ToUpperInvariant()) || weakCounts.GetValueOrDefault(l.Key) >= 2,
                Kind.Initial => inStrong.Contains(i),
                Kind.WeakAbove => false,
                _ => inStrong.Contains(i) || known.Contains(l.Key),
            };
            if (!keep) blocks[i].Label = null;
        }
        return [.. Runs(blocks, b => b.Label is not null).Select(r => (r[0], r[^1]))];
    }

    // A label used once, set apart from the rest at either end, is a heading or a cast-list line ("TIME: The Present.").
    private static List<int> TrimEdges(List<Block> blocks, List<int> run)
    {
        var uses = run.GroupBy(i => blocks[i].Label!.Key).ToDictionary(g => g.Key, g => g.Count());
        bool Once(int i) => uses[blocks[i].Label!.Key] == 1;
        int from = 0, to = run.Count - 1;
        for (var i = 0; i < to && Once(run[i]); i++) if (run[i + 1] - run[i] > 4) from = i + 1;
        for (var i = run.Count - 1; i > from && Once(run[i]); i--) if (run[i] - run[i - 1] > 4) to = i - 1;
        return run.GetRange(from, to - from + 1);
    }

    private static List<List<int>> Runs(List<Block> blocks, Func<Block, bool> labelled)
    {
        var runs = new List<List<int>>();
        for (var i = 0; i < blocks.Count; i++)
        {
            if (!labelled(blocks[i])) continue;
            if (runs.Count > 0 && i - runs[^1][^1] - 1 <= MaxGap) runs[^1].Add(i);
            else runs.Add([i]);
        }
        return runs;
    }

    private static bool IsConversation(IEnumerable<Label> labels)
    {
        var seen = new HashSet<string>();
        string? last = null;
        int count = 0, returns = 0;
        foreach (var l in labels)
        {
            count++;
            if (l.Key != last && !seen.Add(l.Key)) returns++;
            last = l.Key;
        }
        return count >= MinSpeeches && seen.Count >= 2 && returns >= MinReturns;
    }

    // ---- 4. Speeches: a block whose lines carry several labels is several speeches.
    private static List<Block> Speeches(List<Block> section)
    {
        var known = section.Where(b => b.Label is not null).Select(b => b.Label!.Printed).ToHashSet(); // as printed: a wrapped line may start with a name
        var result = new List<Block>();
        foreach (var block in section)
        {
            var parts = new List<Block> { new(block.First, 0, [block.Lines[0]]) { Label = block.Label } };
            foreach (var line in block.Lines.Skip(1))
            {
                if (LabelOf([line]) is { } l && known.Contains(l.Printed)) parts.Add(new Block(block.First, 0, [line]) { Label = l });
                else parts[^1].Lines.Add(line);
            }
            if (parts.Count > 1)
                foreach (var part in parts.Where(p => p.Label is not null)) part.Label = LabelOf(part.Lines);
            result.AddRange(parts);
        }
        return result;
    }

    // ---- 5. Round brackets are directions only where speeches open with them and square ones are not used.
    private static bool RoundIsDirection(List<Block> labels)
    {
        int round = labels.Count(b => b.Label!.Opening?[0] == '('), square = labels.Count(b => b.Text.Contains('['));
        return round >= 3 && square == 0 && round * 10 >= labels.Count;
    }

    private static ScriptLine Line(Label l, bool round)
    {
        var parts = new List<ScriptPart>();
        var cue = l.Opening is { } o ? ScriptDirection.CueOf(o) : null; // #675: a cue is not read aloud
        if (l.Opening is not null && cue is null) parts.Add(new(l.Opening, true));
        var at = 0;
        foreach (Match m in (round ? AnyDirection() : SquareDirection()).Matches(l.Speech))
        {
            if (l.Speech[at..m.Index].Trim() is { Length: > 0 } before) parts.Add(new(before, false));
            parts.Add(new(m.Value, true));
            at = m.Index + m.Length;
        }
        if (l.Speech[at..].Trim() is { Length: > 0 } rest) parts.Add(new(rest, false));
        if (cue is not null && parts.FindIndex(p => !p.IsDirection) is >= 0 and var first) parts[first] = parts[first] with { Cue = cue };
        return new ScriptLine(l.Printed, SpeakerOf(l), parts);
    }

    [GeneratedRegex(@"\[[^\]]*\]")] private static partial Regex SquareDirection();
    [GeneratedRegex(Direction)] private static partial Regex AnyDirection();
    [GeneratedRegex(@"^(?:HE|SHE|THEY|IT|ALL|BOTH|OMNES|EVERYONE|EVERYBODY)$|\sAND\s|^SEVERAL\s")] private static partial Regex NotAName();

    private static string? SpeakerOf(Label l) => l.Kind is Kind.Initial || NotAName().IsMatch(l.Key) ? null
        : string.Join(" ", l.Key.Split(' ').Select(w => w.Length < 2 ? w : w[0] + w[1..].ToLowerInvariant()));
}
