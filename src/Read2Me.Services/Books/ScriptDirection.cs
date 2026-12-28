// PROTOTYPE (#675), never merged. Says whether an opening direction is only about delivery. When unsure: no.
using System.Text.RegularExpressions;

namespace Read2Me.Services.Books;

public static partial class ScriptDirection
{
    public const int MaxLength = 80;

    // How much, or how long: says nothing by itself.
    private static readonly HashSet<string> Degree = Words("""
        a little bit very rather quite so too still more most almost half again now then much deeply somewhat openly
        extremely suddenly slightly perfectly not un- all as ever even yet always at first last once only evidently
        """);
    // Sounds a voice makes. The only words in -ing or -s that count.
    private static readonly HashSet<string> Voiced = Words("""
        laughing whispering shouting calling crying weeping sobbing yelling screaming shrieking muttering murmuring mumbling
        stammering stuttering whimpering whining growling groaning moaning sighing chuckling giggling gasping panting choking
        thundering roaring bellowing bawling howling wailing hissing snarling snapping barking drawling
        crooning cooing purring jeering mocking teasing coaxing pleading begging imploring entreating protesting
        remonstrating complaining grumbling exclaiming declaiming reciting speaking talking whispers shouts laughs sighs sobs
        weeps cries groans mutters murmurs screams yells calls stammers exulting gushing blustering storming raging fuming
        """);
    // Single words that look like a mood but say where, who, when or what.
    private static readonly HashSet<string> NotManner = Words("""
        aside outside inside within without off offstage above below behind apart alone together both all exit exeunt enter rise
        seated kneeling masked disguised dressed undressed armed veiled left right centre center reading writing pause silence
        beat same back down up out in over here there everybody everyone omnes continued cont'd voice-over v.o o.s only
        as before red pale white crimson scarlet family reply july italy fly directly immediately presently finally instantly
        """);
    // What "in a ..." or "with ..." may be about.
    private static readonly HashSet<string> Voice = Words("""
        voice tone tones accent accents whisper undertone manner breath style pronunciation speech modulation emphasis note
        """);
    private static readonly HashSet<string> Feeling = Words("""
        anger rage fury wrath indignation scorn contempt disdain disgust horror terror fear alarm dread despair desperation
        anguish grief sorrow sadness melancholy misery bitterness resignation submission remorse shame embarrassment confusion
        surprise astonishment amazement wonder awe admiration delight joy glee triumph pride dignity grandeur solemnity
        gravity seriousness earnestness sincerity conviction confidence determination resolution decision firmness authority
        severity coldness warmth tenderness affection love sympathy pity compassion kindness gentleness politeness courtesy
        civility enthusiasm excitement eagerness ardor ardour passion fervor fervour emotion feeling intensity energy vehemence
        violence force impatience irritation annoyance exasperation petulance reproach remonstrance irony sarcasm satire mockery
        malice spite defiance suspicion interest curiosity indifference nonchalance composure calm calmness simplicity
        innocence effort difficulty hesitation relief regret reluctance disappointment laugh sob laughter tears groan sigh
        chuckle crow roguishness mischief humor humour insight spirits hysterics agony ecstasy rapture relish satisfaction
        vexation patience impertinence insolence superiority levity unction enjoyment deliberation goodhumor condescension abandon spirit
        """);
    // A body, a stage or a prop: then something is being done, whatever else the words say.
    private static readonly HashSet<string> Physical = Words("""
        hand hands head eyes eye face lips arm arms finger fingers shoulder shoulders knee knees foot feet hair smile smiles look
        looks glance gesture shudder shiver shrug nod bow kiss door table chair sofa window room fire stage hat book paper letter
        """);

    [GeneratedRegex(@"\s*(?:[,;:.—–]|--|\b(?:and|but|yet|or)\b)\s*", RegexOptions.IgnoreCase)] private static partial Regex Joint();
    [GeneratedRegex(@"^(?:in|with|between|under|on the verge of|as if|as though)\s", RegexOptions.IgnoreCase)] private static partial Regex Phrase();

    // "in a clear, cold voice": the comma does not start a new clause.
    [GeneratedRegex(@"^in (?:an? |the same )?(?:[\p{L}-]+,? (?:and |but )?){1,4}(?:voice|tone|tones|accents|whisper|undertone|manner|way)$", RegexOptions.IgnoreCase)] private static partial Regex WholeVoice();

    /// <summary>The delivery cue the direction gives, or null when the narrator should read it.</summary>
    public static string? CueOf(string direction)
    {
        var text = direction.Replace("_", "").Trim().Trim('[', ']', '(', ')').Trim().TrimEnd('.', ',', ':', ';').Trim();
        if (text.Length is 0 or > MaxLength) return null;
        if (WholeVoice().IsMatch(text)) return Cue(text);
        var clauses = Joint().Split(text).Where(c => c.Length > 0).ToList();
        if (clauses.Count == 0 || !clauses.All(IsDelivery) || clauses.All(c => Split(c).All(Degree.Contains))) return null;
        return Cue(text);
    }

    private static string Cue(string text) => char.ToLowerInvariant(text[0]) + text[1..];

    private static bool IsDelivery(string clause)
    {
        var words = Split(clause);
        if (words.Any(Physical.Contains)) return false;
        if (words.Any(Voice.Contains)) return Phrase().IsMatch(clause) || Voiced.Contains(words[0]);
        if (Phrase().IsMatch(clause)) return words.Any(w => Feeling.Contains(w) || Voiced.Contains(w));

        var rest = words.Where(w => !Degree.Contains(w)).ToList();
        if (rest.Count == 0) return true; // "still", "at last": the other clauses decide
        if (Voiced.Contains(rest[0])) return rest.Skip(1).All(IsAdverb) || rest.Skip(1).FirstOrDefault() is "in" or "with";
        if (rest is [.., "taken", "aback"] or ["carried", "away"]) return true;
        return rest.SkipLast(1).All(IsAdverb) && IsManner(rest[^1]);
    }

    private static bool IsAdverb(string w) => w.Length > 4 && w.EndsWith("ly") && !NotManner.Contains(w);
    // One word that is not a verb: "gravely", "furious", "astonished".
    private static bool IsManner(string w) => IsAdverb(w)
        || (w.Length > 2 && !NotManner.Contains(w) && !w.EndsWith("ing") && (!w.EndsWith('s') || w.EndsWith("ous") || w.EndsWith("less")));

    private static List<string> Split(string s) => [.. s.ToLowerInvariant().Replace('’', '\'').Split([' ', '-', '“', '”', '"'], StringSplitOptions.RemoveEmptyEntries)];
    private static HashSet<string> Words(string s) => [.. s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)];
}
