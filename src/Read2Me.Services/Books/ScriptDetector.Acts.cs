using System.Text.RegularExpressions;
using Read2Me.Core.Models;

namespace Read2Me.Services.Books;

/// <summary>In a text file with a script, each act heading starts a chapter (#686).</summary>
public static partial class ScriptDetector
{
    private enum HeadingLevel { Act, Scene }

    /// <summary>The Book of a text file with its scripts found and split into acts.</summary>
    public static BookContent DetectInTextFile(BookContent book) => InChapters(book, DetectInTextFile);

    /// <summary>
    /// A text file's one chapter with its scripts found, split at the act headings, or at the numbered scenes when
    /// it has no acts. A heading becomes the chapter title and leaves the text, and what stands before the first
    /// one is an untitled chapter. Without headings it stays one chapter.
    /// </summary>
    private static List<ChapterContent> DetectInTextFile(ChapterContent file)
    {
        var (wholeFile, scripts) = Find(file.Paragraphs);
        if (scripts.Count == 0) return [file];

        // Over the whole file each time, so a short act can't fall below the limits of a section.
        foreach (var level in Enum.GetValues<HeadingLevel>())
        {
            var (blocks, sections) = Find(file.Paragraphs, level);
            var headings = HeadingsOf(blocks, sections, level);
            if (headings.Count > 0)
            {
                UnwrapTitles(headings, blocks);
                return SplitAt([.. headings.Select(i => blocks[i].Sources[0])], Convert(blocks, StartAt(headings, blocks, sections)));
            }
        }
        return [file with { Paragraphs = Convert(wholeFile, scripts) }];
    }

    /// <summary>
    /// The headings with a real run of speeches before the next one, as block indexes. A contents list has none,
    /// except that speeches before the first act (an induction) follow its last entry. So a heading with no speech
    /// between it and the one above doesn't count either when the acts start again after it and reach it once more.
    /// </summary>
    private static List<int> HeadingsOf(List<Block> blocks, List<Section> sections, HeadingLevel level)
    {
        var speeches = sections.SelectMany(s => Enumerable.Range(s.From, s.To - s.From + 1))
            .Where(i => blocks[i].Label is not null).ToList();
        var all = Enumerable.Range(0, blocks.Count).Where(i => IsHeading(blocks[i].Lines[0], level)).ToList();
        return [.. all.Where((from, i) =>
        {
            var next = i + 1 < all.Count ? all[i + 1] : blocks.Count;
            if (speeches.Count(s => s > from && s < next) < MinSpeeches) return false;
            var isInAList = i > 0 && !speeches.Exists(s => s > all[i - 1] && s < from);
            return !isInAList || next == blocks.Count || NumberOf(next) > NumberOf(from)
                || !all.Skip(i + 1).Any(later => NumberOf(later) == NumberOf(from));
        })];

        int NumberOf(int block) => NumberIn(Heading().Match(Clean(blocks[block].Lines[0])));
    }

    private static readonly string[] Ones = ["ONE", "TWO", "THREE", "FOUR", "FIVE", "SIX", "SEVEN", "EIGHT", "NINE", "TEN"];

    private static readonly string[] Firsts =
        ["FIRST", "SECOND", "THIRD", "FOURTH", "FIFTH", "SIXTH", "SEVENTH", "EIGHTH", "NINTH", "TENTH"];

    private static int NumberIn(Match heading)
    {
        var number = heading.Groups["number"].Value.ToUpperInvariant();
        if (int.TryParse(number, out var digits)) return digits;
        if (Array.IndexOf(Ones, number) is >= 0 and var one) return one + 1;
        if (Array.IndexOf(Firsts, number) is >= 0 and var first) return first + 1;
        // A Roman numeral: a smaller letter before a greater one is taken away.
        int[] values = [.. number.Select(c => c switch { 'I' => 1, 'V' => 5, _ => 10 })];
        return values.Select((v, at) => at + 1 < values.Length && v < values[at + 1] ? -v : v).Sum();
    }

    /// <summary>
    /// Reads a heading that runs on into the next lines up to its first full stop, or to the end of its paragraph.
    /// The rest of those lines is the text after it.
    /// </summary>
    private static void UnwrapTitles(List<int> headings, List<Block> blocks)
    {
        foreach (var at in headings.Where(h => h + 1 < blocks.Count))
        {
            var (heading, below) = (blocks[at], blocks[at + 1]);
            if (below.Label is not null || !below.Sources[0].ContinuesPrevious || !RunsOn(heading.Lines[0], below.Lines[0])) continue;

            var lines = below.Lines.TakeWhile(l => LabelOf([l]) is null).ToList();
            var text = string.Join(" ", [heading.Lines[0], .. lines]);
            var after = Heading().Match(Clean(heading.Lines[0])).Groups["after"].Index;
            var end = SentenceEnd().Matches(text).FirstOrDefault(m => m.Index > after + 1) is { } stop ? stop.Index + 1 : text.Length;
            var rest = text[end..].Trim();

            // The number of blocks stays, so the sections still fit.
            blocks[at] = Of(text[..end]);
            blocks[at + 1] = rest.Length == 0 && lines.Count == below.Lines.Count ? new([], [])
                : new([], [.. rest.Length > 0 ? [rest] : Array.Empty<string>(), .. below.Lines.Skip(lines.Count)]);
        }

        static Block Of(string line) => new([new(line)], [line]);
    }

    /// <summary>Whether a heading with a description beside its number was cut off by the end of the line.</summary>
    private static bool RunsOn(string heading, string below)
    {
        var after = Heading().Match(Clean(heading)).Groups["after"].Value.Trim(' ', '.', ':', '-', '—');
        return after.Length > 0 && Clean(heading)[^1] is not ('.' or '!' or '?' or ':')
            && (heading.Length >= WrappedLength || below.Length > 0 && char.IsLower(Clean(below).FirstOrDefault()));
    }

    /// <summary>A heading line at least this long may have been wrapped before a capital.</summary>
    private const int WrappedLength = 55;

    // Not the full stop of "Mr." or an initial.
    [GeneratedRegex(@"(?<!\b(?:Mrs?|Ms|Dr|St|\p{L}))[.!?](?=\s|$)", RegexOptions.IgnoreCase)]
    private static partial Regex SentenceEnd();

    /// <summary>
    /// The sections, each starting at the heading above it instead of at its first label, so the lines of the
    /// opening scene description join.
    /// </summary>
    private static List<Section> StartAt(List<int> headings, List<Block> blocks, List<Section> sections)
    {
        var result = sections.ToList();
        foreach (var heading in headings.Where(h => !sections.Exists(s => s.From <= h && h <= s.To)))
        {
            var at = result.FindIndex(s => s.From > heading);
            // A label out here was in no section, so it is no label.
            foreach (var block in blocks[heading..result[at].From]) block.Label = null;
            result[at] = result[at] with { From = heading };
        }
        return result;
    }

    private static List<ChapterContent> SplitAt(List<ParagraphContent> headings, List<ParagraphContent> paragraphs)
    {
        var chapters = new List<ChapterContent> { new(null, []) };
        foreach (var p in paragraphs)
        {
            if (headings.Exists(h => ReferenceEquals(h, p))) chapters.Add(new(Clean(p.Text), []));
            else chapters[^1].Paragraphs.Add(p);
        }
        if (chapters[0].Paragraphs.Count == 0) chapters.RemoveAt(0);
        return chapters;
    }

    /// <summary>
    /// A heading needs no blank line after it, so it becomes a block of its own. The lines after it are read as if
    /// one stood there.
    /// </summary>
    private static List<Block> SeparateHeadings(List<Block> blocks, HeadingLevel level)
    {
        var result = new List<Block>();
        foreach (var block in blocks)
        {
            // A text file has one paragraph per line.
            var rest = block;
            while (rest.Sources.Count > 1 && IsHeading(rest.Lines[0], level))
            {
                result.Add(new Block(rest.Sources[..1], rest.Lines[..1]));
                rest = new Block(rest.Sources[1..], rest.Lines[1..]);
            }
            result.Add(rest);
        }
        return result;
    }

    private static bool IsHeading(string line, HeadingLevel level)
    {
        var heading = Heading().Match(Clean(line));
        if (!heading.Success || !Enum.TryParse<HeadingLevel>(heading.Groups["level"].Value, ignoreCase: true, out var found) || found != level)
            return false;
        // "Act I saw" is a sentence, while capitals are only ever a heading.
        var after = heading.Groups["after"].Value.TrimStart();
        return heading.Groups["level"].Value.All(char.IsUpper) || after.Length == 0 || char.IsPunctuation(after[0]);
    }

    private const string Level = "(?<level>ACT|Act|SCENE|Scene)";

    private const string Ordinal =
        "(?i:FIRST|SECOND|THIRD|FOURTH|FIFTH|SIXTH|SEVENTH|EIGHTH|NINTH|TENTH)";

    private const string Number =
        @"(?i:\d{1,2}|X{0,3}(?:IX|IV|VI{0,3}|I{1,3})|X{1,3}|ONE|TWO|THREE|FOUR|FIVE|SIX|SEVEN|EIGHT|NINE|TEN)";

    // ACT I, ACT ONE, ACT THE FIRST, FIRST ACT, THE FIRST ACT
    [GeneratedRegex(@"^(?:" + Level + @"\s+(?:(?<number>" + Number + @")|(?:(?i:THE)\s+)?(?<number>" + Ordinal + @"))|(?:(?i:THE)\s+)?(?<number>" + Ordinal + @")\s+" + Level + @")(?<after>(?:[^\w’'].*)?)$")]
    private static partial Regex Heading();
}
