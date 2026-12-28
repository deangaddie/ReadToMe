using System.Collections.Frozen;
using System.Text.RegularExpressions;

namespace Read2Me.Services.Books;

/// <summary>
/// Headers that repeat in ordinary prose and look just like speaker labels: those of emails, memos, diaries, logs,
/// forms, reference works. A book must never become a script because of them, so when unsure they aren't labels.
/// </summary>
public static partial class ScriptDetector
{
    /// <summary>Header words that are nobody's name. One is never a label, not even inside a script.</summary>
    private static readonly FrozenSet<string> HeaderWords = Words("""
        from to cc bcc subject subj re sent received date dated attn attention ref reference encl enclosure enclosures
        attachment attachments priority via
        weather wind course position location place setting temperature status log entry name sex height weight occupation address
        ingredients method serves receipts expenditure expenditures debit credit
        note notes nb ps postscript warning caution example examples summary introduction preface contents argument conclusion
        proof theorem lemma corollary definition proposition axiom exercise observation remark rule problem solution hint step
        item question answer objection reply obj ans moral application lesson text
        first second third fourth fifth firstly secondly thirdly fourthly lastly finally next
        epistle gospel collect psalm hymn prayer
        verse refrain stanza yes no ok stop wanted lost found ayes noes yeas nays
        """);

    /// <summary>
    /// Header words that are people too: the character May, Defoe's Friday, the part called Sir. One of them in a
    /// section is a person. Two or more are headers, unless other labels already make it a script.
    /// </summary>
    private static readonly FrozenSet<string> HeaderOrName = Words("""
        monday tuesday wednesday thursday friday saturday sunday
        january february march april may june july august september october november december
        morning noon afternoon evening night midnight dawn dusk today tomorrow yesterday later now then
        spring summer autumn winter time age
        sir sirs madam gentlemen ladies
        """);

    [GeneratedRegex(@"^\p{N}+(?:ST|ND|RD|TH)?$")]
    private static partial Regex DayOfMonth();

    private static bool IsHeader(string name) => HeaderWords.Contains(WithoutThe(name)) || IsClockTime(name);

    /// <summary><c>0800 HOURS</c>. The parts of a date are left to <see cref="IsHeaderOrName"/>.</summary>
    private static bool IsClockTime(string name) =>
        name.Split(' ') is [var hour, var unit] && hour.All(char.IsDigit)
        && unit.ToUpperInvariant() is "HOURS" or "HRS" or "AM" or "PM";

    /// <summary><c>MONDAY</c>, <c>MONDAY MORNING</c>, <c>4TH JULY</c>: nothing but such words and numbers.</summary>
    private static bool IsHeaderOrName(string key)
    {
        var words = WithoutThe(key).Split(' ');
        return words.Any(HeaderOrName.Contains) && words.All(w => HeaderOrName.Contains(w) || DayOfMonth().IsMatch(w));
    }

    private static string WithoutThe(string name) =>
        name.StartsWith("THE ", StringComparison.OrdinalIgnoreCase) ? name[4..] : name;

    /// <summary>The labels that say something about whether people talk here.</summary>
    private static List<string> Evidence(List<string> keys)
    {
        var doubtful = keys.Where(IsHeaderOrName).ToHashSet();
        return doubtful.Count < 2 ? keys : [.. keys.Where(k => !doubtful.Contains(k))];
    }

    /// <summary>The percentage of labels that must be used more than once. Moby Dick's forecastle, with its 31 speakers, has 56.</summary>
    private const int MinUsedAgain = 33;

    /// <summary>A dictionary's entries look like speeches, but hardly any word has two.</summary>
    private static bool IsAWordList(List<string> keys)
    {
        var uses = keys.CountBy(k => k).ToDictionary();
        return keys.Count(k => uses[k] > 1) * 100 < keys.Count * MinUsedAgain;
    }

    /// <summary>
    /// Three or more labels that always follow each other in the same order are the fields of a form, whatever
    /// they are called. With two, people may be taking turns. A form filled in three times may miss a few fields.
    /// </summary>
    private static bool IsAForm(List<string> keys)
    {
        var order = keys.Distinct().Select((k, at) => (k, at)).ToDictionary(x => x.k, x => x.at);
        var rounds = 1 + keys.Zip(keys.Skip(1)).Count(p => order[p.Second] <= order[p.First]);
        if (order.Count >= 3 && rounds >= 3 && keys.Count * 10 >= order.Count * rounds * 9) return true;

        var fields = keys.Count - 1 - keys.FindLastIndex(keys.Count - 2, k => k == keys[^1]);
        var after = new Dictionary<string, string>();
        return fields >= 3 && keys.Zip(keys.Skip(1)).All(p => after.TryAdd(p.First, p.Second) || after[p.First] == p.Second);
    }

    private static FrozenSet<string> Words(string list) =>
        list.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ToFrozenSet(StringComparer.OrdinalIgnoreCase);
}
