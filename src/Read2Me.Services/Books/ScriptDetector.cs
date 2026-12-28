using System.Text.RegularExpressions;
using Read2Me.Core.Models;
using Read2Me.Services.Text;

namespace Read2Me.Services.Books;

/// <summary>
/// Finds the script sections of a chapter by fixed rules and turns their labelled paragraphs into speeches
/// (ADR 0020, #674). Pure: paragraphs in, paragraphs out. When unsure the answer is "not a script", and a chapter
/// without one comes back as it was.
/// </summary>
public static partial class ScriptDetector
{
    /// <summary>More unlabelled paragraphs in a row than this end a section.</summary>
    private const int MaxGap = 8;

    /// <summary>Labelled paragraphs a section needs.</summary>
    private const int MinSpeeches = 5;

    /// <summary>How often a label must come back after a different one.</summary>
    private const int MinReturns = 2;

    /// <summary>The percentage of a chapter that must be labelled when its labels look like ordinary words.</summary>
    private const int MinPlainShare = 75;

    /// <summary>A label used once, further than this from the next, is a heading or a cast-list line.</summary>
    private const int MaxEdgeGap = 3;

    private enum LabelKind
    {
        /// <summary><c>Q.</c> or <c>A.</c></summary>
        Initial,

        /// <summary><c>ALGERNON.</c>, <c>HIGGINS [chuckling]</c>, <c>JUDGE HUNT--</c></summary>
        Capitals,

        /// <summary><c>ALGERNON</c> on a line of its own, right above the speech.</summary>
        CapitalsAbove,

        /// <summary><c>Marta:</c>, which any text may hold.</summary>
        Plain,

        /// <summary><c>Marta</c> on a line of its own, right above the speech.</summary>
        PlainAbove,
    }

    /// <param name="Printed">The name with its punctuation, but without a bracket.</param>
    /// <param name="Key">The name in capitals, without its punctuation.</param>
    /// <param name="LabelLineDirections">Directions on the label's own line, above the speech.</param>
    /// <param name="Opening">The direction the speech opens with.</param>
    private sealed record Label(
        LabelKind Kind, string Printed, string Key, IReadOnlyList<string> LabelLineDirections, string? Opening, string Speech);

    /// <summary>One printed paragraph. In a text file that is every line up to the next blank one.</summary>
    /// <param name="Sources">The paragraphs it was read from.</param>
    private sealed record Block(List<ParagraphContent> Sources, List<string> Lines)
    {
        public Label? Label { get; set; }
        public string Text => string.Join(" ", Lines);
    }

    private readonly record struct Section(int From, int To);

    /// <summary>The Book with the script sections of each chapter found.</summary>
    public static BookContent Detect(BookContent book) => InChapters(book, c => [c with { Paragraphs = Detect(c.Paragraphs) }]);

    private static BookContent InChapters(BookContent book, Func<ChapterContent, List<ChapterContent>> read) =>
        new([.. book.Volumes.Select(v => v with
        {
            Parts = [.. v.Parts.Select(p => p with { Chapters = [.. p.Chapters.SelectMany(read)] })],
        })]);

    /// <summary>
    /// One chapter's paragraphs, or a whole text file's. In a section, each speech becomes one paragraph with a
    /// <see cref="ParagraphContent.Script"/>, and other lines with no blank line between them join. The rest stays
    /// as it is.
    /// </summary>
    public static List<ParagraphContent> Detect(List<ParagraphContent> paragraphs)
    {
        var (blocks, sections) = Find(paragraphs);
        if (sections.Count == 0) return paragraphs;
        return Convert(blocks, sections);
    }

    private static List<ParagraphContent> Convert(List<Block> blocks, List<Section> sections)
    {
        var result = new List<ParagraphContent>();
        var next = 0;
        foreach (var (from, to) in sections)
        {
            result.AddRange(blocks[next..from].SelectMany(b => b.Sources));
            var speeches = SplitAtLabels([.. blocks[from..(to + 1)].Where(b => b.Lines.Count > 0)]);
            var round = RoundBracketsAreDirections(speeches);
            result.AddRange(speeches.Select(b => ToParagraph(b, round)));
            next = to + 1;
        }
        result.AddRange(blocks[next..].SelectMany(b => b.Sources));
        return result;
    }

    /// <summary>The paragraphs <see cref="Detect(List{ParagraphContent})"/> would read as speeches, by reference.</summary>
    public static IReadOnlySet<ParagraphContent> SpeechParagraphs(List<ParagraphContent> paragraphs)
    {
        var (blocks, sections) = Find(paragraphs);
        return sections.SelectMany(s => blocks[s.From..(s.To + 1)])
            .Where(b => b.Label is not null)
            .SelectMany(b => b.Sources)
            .ToHashSet<ParagraphContent>(ReferenceEqualityComparer.Instance);
    }

    private static (List<Block> Blocks, List<Section> Sections) Find(
        List<ParagraphContent> paragraphs, HeadingLevel? headings = null)
    {
        var blocks = ToBlocks(paragraphs);
        if (headings is { } level) blocks = SeparateHeadings(blocks, level);
        var inTheBook = true;
        foreach (var block in blocks)
        {
            // Two books may stand in one file.
            if (block.Lines.Select(l => GutenbergMark().Match(l)).LastOrDefault(m => m.Success) is { } mark)
                inTheBook = mark.Groups["mark"].Value is "START";
            block.Label = inTheBook ? LabelOf(block.Lines) : null;
        }
        return (blocks, FindSections(blocks));
    }

    // Project Gutenberg's licence follows the END mark, and "START: FULL LICENSE" stands in it.
    [GeneratedRegex(@"^\*{3}\s*(?<mark>START|END) OF TH(?:E|IS) PROJECT GUTENBERG", RegexOptions.CultureInvariant)]
    private static partial Regex GutenbergMark();

    // ── printed paragraphs ───────────────────────────────────────────────

    private static List<Block> ToBlocks(List<ParagraphContent> paragraphs)
    {
        // A text file with no blank lines, or none but around its title, is read one line per paragraph.
        var starts = paragraphs.Where((p, i) => i == 0 || !p.ContinuesPrevious).Count();
        var noBlankLines = starts == 1 || (starts == 2 && paragraphs.Count > 10);

        var blocks = new List<Block>();
        foreach (var p in paragraphs)
        {
            IEnumerable<string> lines = p.Lines ?? [p.Text];
            if (blocks.Count == 0 || !p.ContinuesPrevious || noBlankLines)
            {
                blocks.Add(new Block([p], [.. lines]));
                continue;
            }
            blocks[^1].Sources.Add(p);
            blocks[^1].Lines.AddRange(lines);
        }
        return blocks;
    }

    // ── labels ───────────────────────────────────────────────────────────

    private const string CapitalWord = @"[\p{Lu}\p{N}](?:[\p{Lu}\p{N}’'-]*[\p{Lu}\p{N}])?";

    // A title's full stop is part of the name, and a title may be in small letters among capitals.
    private const string CapitalName =
        @"(?:(?:MRS?|MS|DR|ST|Mrs?|Ms|Dr|St|REV|Rev|HON|Hon|CAPT|Capt|SGT|Sgt)\.\s(?:and\s)?|Miss\s|" + CapitalWord + @"\s(?:and\s|of\s)?){0,6}" + CapitalWord;

    private const string PlainName = @"\p{Lu}[\p{L}’'-]*\.?(?:\s(?:\p{Lu}[\p{L}’'-]*\.?|of|the)){0,4}";

    private const string Direction = @"(?:\[[^\]]*\]|\((?:[^()]|\([^()]*\))*\))";

    // A line that holds only the name, with any brackets after it.
    private const string RestOfLabelLine = @"(?:\s*(?<dir>\([^()]*\)))*$";

    [GeneratedRegex(@"^(?<name>[QA])(?<end>[.:])\s+(?:(?<dir>" + Direction + @")\s*)?(?<speech>\S.*)$")]
    private static partial Regex InitialLabel();

    [GeneratedRegex(@"^(?<name>" + CapitalName + @")(?:(?<end>[.:]|--|—)\s*(?:(?<dir>" + Direction + @")[.:,]?\s*)?|\s(?<dir>" + Direction + @")[.:]?\s*)(?<speech>[^\s,;)].*)$")]
    private static partial Regex CapitalLabel();

    [GeneratedRegex(@"^(?<name>" + CapitalName + @")(?<end>[.:]?)" + RestOfLabelLine)]
    private static partial Regex CapitalLabelLine();

    [GeneratedRegex(@"^(?<name>" + PlainName + @")(?<end>:)\s+(?:(?<dir>" + Direction + @")\s*)?(?<speech>\S.*)$")]
    private static partial Regex PlainLabel();

    [GeneratedRegex(@"^(?<name>" + PlainName + @")(?<end>:?)" + RestOfLabelLine)]
    private static partial Regex PlainLabelLine();

    [GeneratedRegex(@"^(?<dir>" + Direction + @")[.,]?\s*(?<speech>.*)$")]
    private static partial Regex OpeningDirection();

    // Words that head a part of a book or a letter (also last: FIRST ACT), a title with no name, and numbers. VIC and LIL
    // are no numbers. Whole-word headers are in HeaderWords.
    [GeneratedRegex(@"^(?:(?:CHAPTER|BOOK|PART|VOLUME|VOL|ACT|SCENE|SECTION|CANTO|LETTER|STAVE|NOTE|FIG|FIGURE|PLATE|TABLE|APPENDIX)\b|(?:MY\s+)?DEAR\b|(?:.*\s)?(?:MRS?|MS|DR|ST|REV|HON|CAPT|SGT|ACT|SCENE)$|MISS$|BY\b|INT$|EXT$|[\p{N}\W]+$|C{0,3}(?:XC|XL|L?X{0,3})(?:IX|IV|V?I{0,3})$)", RegexOptions.IgnoreCase)]
    private static partial Regex NeverALabel();

    [GeneratedRegex(@"\s\p{Lu}$")]
    private static partial Regex EndsInAnInitial();

    private static Label? LabelOf(List<string> lines)
    {
        var text = Clean(string.Join(" ", lines));
        if (InitialLabel().Match(text) is { Success: true } initial) return Beside(LabelKind.Initial, initial);

        var first = Clean(lines[0]);
        var below = Clean(string.Join(" ", lines.Skip(1)));
        if (below.Length > 0 && CapitalLabelLine().Match(first) is { Success: true } above && IsName(above) && IsInCapitals(above))
            return Above(LabelKind.CapitalsAbove, above, below);
        if (CapitalLabel().Match(text) is { Success: true } beside && IsName(beside) && IsInCapitals(beside))
            return Beside(LabelKind.Capitals, beside);
        // After the one above, or the line "JACK. Miss Fairfax" would be a name.
        if (below.Length > 0 && PlainLabelLine().Match(first) is { Success: true } plainAbove && IsName(plainAbove))
            return Above(LabelKind.PlainAbove, plainAbove, below);
        if (PlainLabel().Match(text) is { Success: true } plainBeside && IsName(plainBeside))
            return Beside(LabelKind.Plain, plainBeside);
        return null;
    }

    // Gutenberg's text files mark italics with underscores.
    private static string Clean(string text) => text.Replace("_", "").Trim();

    // "SUSAN B." is a name cut at its middle initial.
    private static bool IsName(Match m) => !NeverALabel().IsMatch(m.Groups["name"].Value) && !IsHeader(m.Groups["name"].Value)
        && !(m.Groups["end"].Value == "." && EndsInAnInitial().IsMatch(m.Groups["name"].Value));

    private static bool IsInCapitals(Match m) => m.Groups["name"].Value.Count(char.IsUpper) >= 2;

    private static Label Beside(LabelKind kind, Match m) => new(
        kind, Printed(m), Key(m), [], m.Groups["dir"] is { Success: true } d ? d.Value : null, m.Groups["speech"].Value.Trim());

    private static Label Above(LabelKind kind, Match m, string speech)
    {
        var onTheLine = m.Groups["dir"].Captures.Select(c => c.Value).Where(d => !IsTechnical(d)).ToList();
        var opening = OpeningDirection().Match(speech);
        return opening.Success
            ? new(kind, Printed(m), Key(m), onTheLine, opening.Groups["dir"].Value, opening.Groups["speech"].Value.Trim())
            : new(kind, Printed(m), Key(m), onTheLine, null, speech);
    }

    private static string Printed(Match m) => m.Groups["name"].Value + m.Groups["end"].Value;
    private static string Key(Match m) => m.Groups["name"].Value.ToUpperInvariant();

    /// <summary>
    /// A screenplay's note to the crew (off screen, off camera, voice over, continued, more), not to the actor.
    /// </summary>
    internal static bool IsTechnical(string bracket) =>
        string.Concat(bracket.Where(char.IsLetter)).ToUpperInvariant() is "OS" or "OC" or "VO" or "CONTD" or "MORE";

    // ── sections ─────────────────────────────────────────────────────────

    /// <summary>Finds the sections, and takes the label off every block that turns out not to be a speech.</summary>
    private static List<Section> FindSections(List<Block> blocks)
    {
        var certain = Runs(blocks, l => l.Kind is LabelKind.Initial or LabelKind.Capitals or LabelKind.CapitalsAbove)
            .Select(run => WithoutLooseEdges(blocks, run))
            .Where(run => IsConversation(blocks, run))
            .ToList();

        // Plain names look like any other text, so on their own nearly the whole chapter must be a script.
        if (certain.Count == 0)
            return [.. Runs(blocks, _ => true)
                .Where(run => IsConversation(blocks, run) && run.Count * 100 >= blocks.Count * MinPlainShare)
                .Select(ToSection)];

        DropUncertainLabels(blocks, certain);
        return [.. Runs(blocks, _ => true).Select(ToSection)];

        static Section ToSection(List<int> run) => new(run[0], run[^1]);
    }

    /// <summary>
    /// Once a section is certain, a plain name counts inside it when used twice, and a name known from it counts
    /// anywhere in the chapter. <c>Q.</c> and <c>A.</c> count only inside.
    /// </summary>
    private static void DropUncertainLabels(List<Block> blocks, List<List<int>> certain)
    {
        var known = certain.SelectMany(run => run).Select(i => blocks[i].Label!).ToList();
        var knownNames = known.Where(l => l.Kind is not LabelKind.Initial).Select(l => l.Key).ToHashSet();
        var knownPrinted = known.Select(l => l.Printed.ToUpperInvariant()).ToHashSet();
        var inside = certain.SelectMany(run => Enumerable.Range(run[0], run[^1] - run[0] + 1)).ToHashSet();
        var plainUses = inside.Select(i => blocks[i].Label).Where(l => l?.Kind is LabelKind.Plain)
            .CountBy(l => l!.Key).ToDictionary();

        for (var i = 0; i < blocks.Count; i++)
        {
            if (blocks[i].Label is not { } label) continue;
            var keep = label.Kind switch
            {
                LabelKind.Initial => inside.Contains(i),
                LabelKind.Plain => knownPrinted.Contains(label.Printed.ToUpperInvariant()) || plainUses.GetValueOrDefault(label.Key) >= 2,
                LabelKind.PlainAbove => false,
                _ => inside.Contains(i) || knownNames.Contains(label.Key),
            };
            if (!keep) blocks[i].Label = null;
        }
    }

    /// <summary>Labelled blocks close enough to be one section, as indexes.</summary>
    private static List<List<int>> Runs(List<Block> blocks, Func<Label, bool> counts)
    {
        var runs = new List<List<int>>();
        for (var i = 0; i < blocks.Count; i++)
        {
            if (blocks[i].Label is not { } label || !counts(label)) continue;
            if (runs.Count > 0 && Between(runs[^1][^1], i) <= MaxGap) runs[^1].Add(i);
            else runs.Add([i]);
        }
        return runs;
    }

    private static int Between(int from, int to) => to - from - 1;

    /// <summary>The run without a cast-list line such as <c>TIME: The Present.</c> at either end.</summary>
    private static List<int> WithoutLooseEdges(List<Block> blocks, List<int> run)
    {
        var uses = run.CountBy(i => blocks[i].Label!.Key).ToDictionary();
        bool UsedOnce(int i) => uses[blocks[i].Label!.Key] == 1;

        int from = 0, to = run.Count - 1;
        for (var i = 0; i < to && UsedOnce(run[i]); i++)
            if (Between(run[i], run[i + 1]) > MaxEdgeGap) from = i + 1;
        for (var i = to; i > from && UsedOnce(run[i]); i--)
            if (Between(run[i - 1], run[i]) > MaxEdgeGap) to = i - 1;
        return run[from..(to + 1)];
    }

    private static bool IsConversation(List<Block> blocks, List<int> run)
    {
        var keys = Evidence([.. run.Select(i => blocks[i].Label!.Key)]);
        var seen = new HashSet<string>();
        string? last = null;
        var returns = 0;
        foreach (var key in keys)
        {
            if (key != last && !seen.Add(key)) returns++;
            last = key;
        }
        return keys.Count >= MinSpeeches && seen.Count >= 2 && returns >= MinReturns
            && !IsAWordList(keys) && !IsAForm(keys);
    }

    // ── speeches ─────────────────────────────────────────────────────────

    /// <summary>
    /// Starts a new block at each line that opens with a label the section already uses, printed the same way: two
    /// speakers may alternate line by line, while an ordinary wrapped line may start with a name.
    /// </summary>
    private static List<Block> SplitAtLabels(List<Block> section)
    {
        var known = section.Select(b => b.Label?.Printed).OfType<string>().ToHashSet();
        var result = new List<Block>();
        foreach (var block in section)
        {
            var parts = new List<Block> { new([], [block.Lines[0]]) };
            foreach (var line in block.Lines.Skip(1))
            {
                if (LabelOf([line]) is { } label && known.Contains(label.Printed)) parts.Add(new([], [line]) { Label = label });
                else parts[^1].Lines.Add(line);
            }
            if (parts.Count == 1)
            {
                result.Add(block);
                continue;
            }
            foreach (var part in parts.Where((p, i) => i > 0 || block.Label is not null)) part.Label = LabelOf(part.Lines);
            result.AddRange(parts);
        }
        return result;
    }

    /// <summary>
    /// Round brackets hold asides as often as directions, so they count only where enough speeches open with one and
    /// none has a square bracket.
    /// </summary>
    private static bool RoundBracketsAreDirections(List<Block> section)
    {
        var speeches = section.Where(b => b.Label is not null).ToList();
        var opened = speeches.Count(b => b.Label!.Opening is ['(', ..]);
        return opened >= 3 && opened * 10 >= speeches.Count && !speeches.Exists(b => b.Text.Contains('['));
    }

    private static ParagraphContent ToParagraph(Block block, bool roundBracketsAreDirections)
    {
        if (block.Label is { } label)
            return new ParagraphContent(block.Text)
            {
                Script = new ScriptSpeech(label.Printed, PartsOf(label, roundBracketsAreDirections)),
            };
        return block.Sources.Count == 1
            ? block.Sources[0]
            : new ParagraphContent(block.Text) { Lines = block.Lines.Count > 1 ? block.Lines : null };
    }

    private static List<ScriptPart> PartsOf(Label label, bool roundBracketsAreDirections)
    {
        var parts = label.LabelLineDirections.Concat(label.Opening is { } opening ? [opening] : [])
            .Select(d => new ScriptPart(ScriptPartKind.OpeningDirection, d)).ToList();

        var at = 0;
        var directions = (roundBracketsAreDirections ? AnyDirection() : SquareDirection()).Matches(label.Speech);
        foreach (Match direction in directions.Where(d => !IsPerformed(d)))
        {
            AddSpoken(label.Speech[at..direction.Index]);
            parts.Add(new(parts.Exists(p => p.Kind is ScriptPartKind.Spoken)
                ? ScriptPartKind.LaterDirection : ScriptPartKind.OpeningDirection, direction.Value));
            at = direction.Index + direction.Length;
        }
        AddSpoken(label.Speech[at..]);
        return parts;

        // A sound inside the speech stays in its text, and the TTS performs it (#684).
        bool IsPerformed(Match direction) =>
            SoundNote.IsOnlySound(direction.Value) && HasWords(label.Speech[..direction.Index]);

        // Whether anything but directions is in the text.
        bool HasWords(string text) =>
            (roundBracketsAreDirections ? AnyDirection() : SquareDirection()).Replace(text, "").Any(char.IsLetterOrDigit);

        void AddSpoken(string text)
        {
            if (text.Trim() is not { Length: > 0 } spoken) return;
            // Sounds with no words around them have no text to stay in.
            if (spoken.Any(char.IsLetterOrDigit) && !HasWords(spoken))
            {
                parts.AddRange(directions.Where(d => IsPerformed(d) && d.Index >= at && d.Index < at + text.Length)
                    .Select(d => new ScriptPart(ScriptPartKind.LaterDirection, d.Value)));
                return;
            }
            var last = parts.FindLastIndex(p => p.Kind is ScriptPartKind.Spoken);
            if (last < 0 || spoken.Any(char.IsLetterOrDigit))
                parts.Add(new(ScriptPartKind.Spoken, spoken));
            // The full stop of "all right [rising]." is no line to speak: it ends the words before the direction.
            else if (char.IsLetterOrDigit(parts[last].Text[^1]))
                parts[last] = parts[last] with { Text = parts[last].Text + spoken };
        }
    }

    [GeneratedRegex(@"\[[^\]]*\]")]
    private static partial Regex SquareDirection();

    [GeneratedRegex(Direction)]
    private static partial Regex AnyDirection();
}
