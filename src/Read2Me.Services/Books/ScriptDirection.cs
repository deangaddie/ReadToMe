using System.Text.RegularExpressions;

namespace Read2Me.Services.Books;

/// <summary>
/// Whether the direction a speech opens with is only about delivery, by fixed rules (#675). Every part of it must be a
/// manner word, a sound of the voice, or a phrase about the voice or a feeling. When unsure the answer is no, and the
/// narrator reads it. A sound inside a speech has its own, shorter list: <see cref="Text.SoundNote"/>.
/// </summary>
public static partial class ScriptDirection
{
    /// <summary>The longest direction that can be a cue, without its brackets and final full stop.</summary>
    public const int MaxCueLength = 80;

    /// <summary>How much or how long. Says nothing about delivery by itself.</summary>
    private static readonly HashSet<string> Degree = Words("""
        a little bit very rather quite so too still more most almost half again now then much deeply somewhat openly
        extremely suddenly slightly perfectly not un- all as ever even yet always at first last once only evidently
        """);

    /// <summary>Sounds a voice makes. The only words in -ing or -s that count.</summary>
    private static readonly HashSet<string> Voiced = Words("""
        laughing whispering shouting calling crying weeping sobbing yelling screaming shrieking muttering murmuring mumbling
        stammering stuttering whimpering whining growling groaning moaning sighing chuckling giggling gasping panting choking
        thundering roaring bellowing bawling howling wailing hissing snarling snapping barking drawling
        crooning cooing purring jeering mocking teasing coaxing pleading begging imploring entreating protesting
        remonstrating complaining grumbling exclaiming declaiming reciting speaking talking whispers shouts laughs sighs sobs
        weeps cries groans mutters murmurs screams yells calls stammers exulting gushing blustering storming raging fuming
        """);

    /// <summary>Single words that look like a mood but say where, who, when or what.</summary>
    private static readonly HashSet<string> NotManner = Words("""
        aside outside inside within without off offstage above below behind apart alone together both all exit exeunt enter rise
        seated kneeling masked disguised dressed undressed armed veiled left right centre center reading writing pause silence
        beat same back down up out in over here there everybody everyone omnes continued cont'd voice-over v.o o.s only
        as before red pale white crimson scarlet family reply july italy fly directly immediately presently finally instantly
        beneath underneath overhead aloft yonder upstairs downstairs upstage downstage backstage offscreen onstage elsewhere anywhere
        somewhere nowhere everywhere nearby near opposite indoors outdoors abroad aboard ashore away ahead onward
        forward backward forwards backwards hence thither hither around across between beyond
        later earlier afterwards afterward after soon meanwhile tomorrow today tonight yesterday morning noon afternoon evening
        night midnight dawn dusk ago since until
        music song solo duet dance tableau thunder lightning rain wind bell telephone knock applause curtain blackout
        lights light dark darkness spotlight fade chorus interval intermission entrance prologue epilogue ditto end finis
        asleep awake unseen hidden invisible concealed dead unconscious naked bareheaded barefoot
        """);

    /// <summary>Words for the voice itself, which "in a ..." or "with ..." may be about.</summary>
    private static readonly HashSet<string> Voice = Words("""
        voice tone tones accent accents whisper undertone manner breath style pronunciation speech modulation emphasis note
        """);

    /// <summary>What else "in a ..." or "with ..." may be about.</summary>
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

    /// <summary>A body, the stage or a prop: then something is being done, whatever else the words say.</summary>
    private static readonly HashSet<string> Physical = Words("""
        hand hands head eyes eye face lips arm arms finger fingers shoulder shoulders knee knees foot feet hair smile smiles look
        looks glance gesture shudder shiver shrug nod bow kiss door table chair sofa window room fire stage hat book paper letter
        """);

    [GeneratedRegex(@"\s*(?:[,;:.—–]|--|\b(?:and|but|yet|or)\b)\s*", RegexOptions.IgnoreCase)]
    private static partial Regex Joint();

    [GeneratedRegex(@"^(?:in|with|between|under|on the verge of|as if|as though)\s", RegexOptions.IgnoreCase)]
    private static partial Regex Phrase();

    // "in a clear, cold voice": the comma starts no new part.
    [GeneratedRegex(@"^in (?:an? |the same )?(?:[\p{L}-]+,? (?:and |but )?){1,4}(?:voice|tone|tones|accents|whisper|undertone|manner|way)$", RegexOptions.IgnoreCase)]
    private static partial Regex WholeVoice();

    /// <summary>
    /// The delivery cue in <paramref name="direction"/>, worded as printed without its brackets and final full stop,
    /// or null when the narrator should read it.
    /// </summary>
    public static string? CueOf(string direction)
    {
        var text = direction.Trim(' ', '[', ']', '(', ')').TrimEnd('.', ',', ':', ';', ' ');
        if (text.Length is 0 or > MaxCueLength) return null;
        if (WholeVoice().IsMatch(text)) return text;

        var parts = Joint().Split(text).Where(p => p.Length > 0).ToList();
        return parts.TrueForAll(IsDelivery) && parts.Exists(p => !WordsOf(p).TrueForAll(Degree.Contains)) ? text : null;
    }

    private static bool IsDelivery(string part)
    {
        var words = WordsOf(part);
        if (words.Exists(Physical.Contains)) return false;
        if (words.Exists(Voice.Contains)) return Phrase().IsMatch(part) || Voiced.Contains(words[0]);
        if (Phrase().IsMatch(part)) return words.Exists(w => Feeling.Contains(w) || Voiced.Contains(w));

        var rest = words.Where(w => !Degree.Contains(w)).ToList();
        if (rest.Count == 0) return true; // "still", "at last": the other parts decide
        if (Voiced.Contains(rest[0])) return rest.Skip(1).All(IsAdverb) || rest.Skip(1).FirstOrDefault() is "in" or "with";
        if (rest is [.., "taken", "aback"] or ["carried", "away"]) return true;
        return rest.SkipLast(1).All(IsAdverb) && IsManner(rest[^1]);
    }

    private static bool IsAdverb(string word) =>
        word.Length > 4 && word.EndsWith("ly", StringComparison.Ordinal) && !NotManner.Contains(word);

    /// <summary>One word that is not a verb: "gravely", "furious", "astonished".</summary>
    private static bool IsManner(string word) => IsAdverb(word)
        || (word.Length > 2 && !NotManner.Contains(word) && !word.EndsWith("ing", StringComparison.Ordinal)
            && (!word.EndsWith('s') || word.EndsWith("ous", StringComparison.Ordinal) || word.EndsWith("less", StringComparison.Ordinal)));

    private static List<string> WordsOf(string text) =>
        [.. text.ToLowerInvariant().Replace('’', '\'').Split([' ', '-', '“', '”', '"'], StringSplitOptions.RemoveEmptyEntries)];

    private static HashSet<string> Words(string list) =>
        [.. list.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)];
}
