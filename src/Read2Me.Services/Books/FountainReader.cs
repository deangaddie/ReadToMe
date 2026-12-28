using System.Text.RegularExpressions;
using Read2Me.Core.Models;
using Read2Me.Services.Text;

namespace Read2Me.Services.Books;

/// <summary>
/// Reads a screenplay in Fountain (https://fountain.io/syntax/), whose marks say what each line is, so nothing is
/// detected (ADR 0020, #683). Pure: text in, the same paragraphs out that <see cref="ScriptDetector"/> gives for a
/// script. A line that fits no other element is action.
/// </summary>
public static partial class FountainReader
{
    /// <param name="SectionLevel">The number of <c>#</c> marks before a section's name, or 0 for a paragraph.</param>
    private readonly record struct Element(int SectionLevel, ParagraphContent Paragraph);

    /// <summary>
    /// The Book with a chapter for each of the highest sections in the file, after an untitled one for what stands
    /// before the first. Deeper sections are left out.
    /// </summary>
    /// <param name="title">The title of the one chapter of a file without sections.</param>
    public static BookContent Read(string text, string title)
    {
        var elements = ElementsOf(text);
        var highest = elements.Where(e => e.SectionLevel > 0).Select(e => e.SectionLevel).DefaultIfEmpty().Min();
        var chapters = new List<ChapterContent> { new(highest > 0 ? null : title, []) };
        foreach (var element in elements)
        {
            if (element.SectionLevel == 0) chapters[^1].Paragraphs.Add(element.Paragraph);
            else if (element.SectionLevel == highest) chapters.Add(new(element.Paragraph.Text, []));
        }
        if (highest > 0 && chapters[0].Paragraphs.Count == 0) chapters.RemoveAt(0);
        return new([new("Volume 1", [new(null, chapters)])]);
    }

    /// <summary>
    /// The Book split by hand-chosen rules instead of by its sections. They are checked against section names, headings
    /// and action, never against a speech. A section that matches none is left out.
    /// </summary>
    public static BookContent Read(string text, ManualReadOptions options) => ManualBookReader.Read(
        ManualBookReader.SeparateHeadings(
            [.. ElementsOf(text)
                .Where(e => e.SectionLevel == 0 || ManualBookReader.StartsSection(e.Paragraph.Text, options))
                .Select(e => e.Paragraph)],
            options),
        options);

    private static List<Element> ElementsOf(string text)
    {
        var lines = LinesOf(text);
        var elements = new List<Element>();
        var action = new List<string>();
        var afterBlank = true;

        for (var i = AfterTitlePage(lines); i < lines.Length; i++)
        {
            var raw = lines[i].Trim();
            if (raw.Length == 0 || IsStructure(raw))
            {
                EndAction();
                if (Section().Match(raw) is { Success: true } section && Clean(section.Groups["name"].Value) is { Length: > 0 } name)
                    elements.Add(new(section.Groups["level"].Length, Narration([name])));
                afterBlank = true;
                continue;
            }

            var line = Clean(raw);
            // Those that need a blank line after them too count one of the lines above as such.
            var alone = afterBlank && (i + 1 == lines.Length || string.IsNullOrWhiteSpace(lines[i + 1]) || IsStructure(lines[i + 1].Trim()));
            if (raw[0] is '>' && raw[^1] is not '<')
            {
                EndAction(); // a forced transition
            }
            else if (raw[0] is '!' or '~' or '>')
            {
                action.Add(Clean(raw.Trim('>', '<').TrimStart('!', '~')));
            }
            else if (afterBlank && ForcedHeading().IsMatch(raw))
            {
                elements.Add(new(0, Narration([WithoutNumber(line[1..])])));
            }
            else if (alone && SceneHeading().IsMatch(line))
            {
                elements.Add(new(0, Narration([WithoutNumber(line)])));
            }
            else if (alone && IsTransition(line))
            {
                // not read
            }
            else if (afterBlank && SpeechAt(lines, i) is var (speech, end))
            {
                if (speech.Parts.Count > 0)
                    elements.Add(new(0, new ParagraphContent(string.Join(" ", [speech.Label, .. speech.Parts.Select(p => p.Text)])) { Script = speech }));
                i = end - 1;
            }
            else
            {
                action.Add(line);
            }
            afterBlank = false;
        }
        EndAction();
        return elements;

        void EndAction()
        {
            action.RemoveAll(l => l.Length == 0);
            if (action.Count > 0) elements.Add(new(0, Narration([.. action])));
            action.Clear();
        }
    }

    private static ParagraphContent Narration(List<string> lines) =>
        new(string.Join(" ", lines)) { Lines = lines.Count > 1 ? lines : null, IsNarration = true };

    // ── lines ────────────────────────────────────────────────────────────

    // Not characters, so no text holds them.
    private const char Cut = '\uFDD0', Star = '\uFDD1', Underscore = '\uFDD2';

    /// <summary>
    /// The lines without notes and cut text. One that held nothing else is gone, because a blank line would end the
    /// speech it stands in.
    /// </summary>
    private static string[] LinesOf(string text) =>
        [.. NoteOrCutText().Replace(text.ReplaceLineEndings("\n"), Cut.ToString()).Split('\n')
            .Where(l => !l.Contains(Cut) || l.Replace(Cut, ' ').Trim().Length > 0)
            .Select(l => l.Replace($" {Cut} ", " ").Replace(Cut.ToString(), ""))];

    /// <summary>
    /// The first line after the title page: <c>Key: value</c> lines at the very top. An ordinary first line may hold a
    /// colon too (<c>FADE IN:</c>), so one of the keys must be known.
    /// </summary>
    private static int AfterTitlePage(string[] lines)
    {
        var start = Array.FindIndex(lines, l => !string.IsNullOrWhiteSpace(l));
        if (start < 0 || !TitleKey().IsMatch(lines[start])) return 0;
        var end = Array.FindIndex(lines, start, string.IsNullOrWhiteSpace);
        if (end < 0) end = lines.Length;
        return lines[start..end].Any(l => TitleKey().Match(l).Groups["known"].Success) ? end : 0;
    }

    /// <summary>A section, a synopsis or a page break.</summary>
    private static bool IsStructure(string line) => line is ['#' or '=', ..];

    /// <summary>The line without its emphasis marks. A mark with a backslash before it stays, without the backslash.</summary>
    private static string Clean(string line)
    {
        line = line.Replace(@"\*", Star.ToString()).Replace(@"\_", Underscore.ToString());
        line = ThreeStars().Replace(line, "${words}");
        line = TwoStars().Replace(line, "${words}");
        line = OneStar().Replace(line, "${words}");
        line = Underlined().Replace(line, "${words}");
        return line.Replace(Star, '*').Replace(Underscore, '_').Trim();
    }

    private static string WithoutNumber(string heading) => SceneNumber().Replace(heading, "").Trim();

    private static bool IsInCapitals(string text) => text.Any(char.IsLetter) && !text.Any(char.IsLower);

    private static bool IsTransition(string line) => line.EndsWith("TO:", StringComparison.Ordinal) && IsInCapitals(line);

    // ── speeches ─────────────────────────────────────────────────────────

    /// <summary>The speech whose character stands on line <paramref name="at"/>, and the line after it, or null.</summary>
    private static (ScriptSpeech Speech, int End)? SpeechAt(string[] lines, int at)
    {
        var raw = lines[at].Trim();
        var forced = raw[0] is '@';
        var label = Clean((forced ? raw[1..] : raw).TrimEnd('^'));
        var character = Character().Match(label);
        if (!character.Success) return null;
        var name = character.Groups["name"].Value;
        if (!forced && (!IsInCapitals(name) || IsTransition(name) || SceneHeading().IsMatch(name))) return null;

        var end = at + 1;
        while (end < lines.Length && !EndsSpeech(lines[end])) end++;
        var dialogue = lines[(at + 1)..end].Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        if (dialogue.Count == 0) return null;

        var extensions = character.Groups["extension"].Captures.Select(c => c.Value).Where(e => !ScriptDetector.IsTechnical(e));
        return (new(label, PartsOf(extensions, dialogue)), end);
    }

    /// <summary>A line of two spaces is the writer's way to keep a gap inside a speech.</summary>
    private static bool EndsSpeech(string line) => string.IsNullOrWhiteSpace(line) && !line.StartsWith("  ", StringComparison.Ordinal);

    private static List<ScriptPart> PartsOf(IEnumerable<string> extensions, List<string> dialogue)
    {
        var parts = extensions.Select(e => new ScriptPart(ScriptPartKind.OpeningDirection, e)).ToList();
        var spoken = new List<string>();
        var begun = false;
        foreach (var line in dialogue.Select(l => Clean(l.TrimStart('~'))).Where(l => l.Length > 0))
        {
            if (!Parenthetical().IsMatch(line))
            {
                spoken.Add(line);
                begun = true;
            }
            else if (ScriptDetector.IsTechnical(line))
            {
                // not read
            }
            else if (!begun)
            {
                parts.Add(new(ScriptPartKind.OpeningDirection, line));
            }
            else if (SoundNote.IsOnlySound(line))
            {
                spoken.Add(line); // the TTS performs it (#684)
            }
            else
            {
                EndSpoken();
                parts.Add(new(ScriptPartKind.LaterDirection, line));
            }
        }
        EndSpoken();
        return parts;

        void EndSpoken()
        {
            // Sounds with no words beside them have no text to stay in.
            if (spoken.TrueForAll(l => Parenthetical().IsMatch(l)))
                parts.AddRange(spoken.Select(l => new ScriptPart(ScriptPartKind.LaterDirection, l)));
            else
                parts.Add(new(ScriptPartKind.Spoken, string.Join(" ", spoken)));
            spoken.Clear();
        }
    }

    // ── syntax ───────────────────────────────────────────────────────────

    // Cut text may hold blank lines. A note may only hold lines of two spaces, so one left open can't take the rest.
    [GeneratedRegex(@"/\*.*?\*/|\[\[(?:(?!\n\n).)*?\]\](?!\])", RegexOptions.Singleline)]
    private static partial Regex NoteOrCutText();

    [GeneratedRegex(@"^(?:(?<known>title|credit|authors?|source|draft date|date|contact|copyright|notes|revision)|[^\s:][^:]*):", RegexOptions.IgnoreCase)]
    private static partial Regex TitleKey();

    [GeneratedRegex(@"^(?<level>#+)(?<name>.*)$")]
    private static partial Regex Section();

    [GeneratedRegex(@"^(?:INT\.?/EXT|INT|EXT|EST|I/E)[. ]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SceneHeading();

    [GeneratedRegex(@"^\.[\p{L}\p{N}]")]
    private static partial Regex ForcedHeading();

    [GeneratedRegex(@"\s*#[\p{L}\p{N}.-]+#$")]
    private static partial Regex SceneNumber();

    [GeneratedRegex(@"^(?<name>[^()]*[^()\s])(?:\s*(?<extension>\([^()]*\)))*$")]
    private static partial Regex Character();

    // Not "(a) or (b)".
    [GeneratedRegex(@"^\((?:[^()]|\([^()]*\))*\)$")]
    private static partial Regex Parenthetical();

    // A mark counts only right beside the words, so "2 * 3 * 4" keeps its own.
    [GeneratedRegex(@"\*\*\*(?=\S)(?<words>.+?)(?<=\S)\*\*\*")]
    private static partial Regex ThreeStars();

    [GeneratedRegex(@"\*\*(?=\S)(?<words>.+?)(?<=\S)\*\*")]
    private static partial Regex TwoStars();

    [GeneratedRegex(@"\*(?=[^\s*])(?<words>.+?)(?<=[^\s*])\*")]
    private static partial Regex OneStar();

    [GeneratedRegex(@"(?<![\p{L}\p{N}])_(?=[^\s_])(?<words>.+?)(?<=[^\s_])_(?![\p{L}\p{N}])")]
    private static partial Regex Underlined();
}
