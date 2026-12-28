using System.Text;
using System.Text.RegularExpressions;
using Read2Me.Data.Entities;
using Read2Me.Services.Characters.ChapterPass;
using Read2Me.Services.Llm;

namespace Read2Me.Services.Characters.Exchanges
{
    /// <summary>
    /// The prompt for one chapter's exchanges: who is each label? Every question shows the chapter up
    /// to the exchange's first <see cref="ShownLines"/> paragraphs, with the speakers already known as
    /// <c>{Name}</c>, so the prompt prefix grows from one exchange to the next and llama reuses it.
    /// A chapter over <see cref="ChapterPassBudget"/> is trimmed from the front, as the chapter pass is.
    /// </summary>
    internal sealed partial class ExchangePrompt
    {
        /// <summary>How much of an exchange the model sees: enough to hear who is being asked.</summary>
        public const int ShownLines = 12;

        /// <summary>Passage lines <see cref="DisplayTail"/> shows.</summary>
        private const int TailLines = 5;

        private readonly IReadOnlyList<ChapterParagraph> _chapter;
        private readonly IReadOnlyList<string> _roster;
        private readonly IReadOnlySet<Guid> _replaced;
        private readonly string?[][] _speakers;
        private int _trimStart;

        /// <param name="bookTitle">The book's title, as the prompt names it.</param>
        /// <param name="author">The book's author.</param>
        /// <param name="characters">The roster as read; only <see cref="RosterGrammar.Answerable"/> ones are offered.</param>
        /// <param name="chapter">The chapter snapshot.</param>
        /// <param name="replaced">
        /// The paragraphs whose speakers this run replaces. Their stored speakers are hidden, protected
        /// ones aside: a stale speaker must not be shown as the answer to its own question.
        /// </param>
        public ExchangePrompt(
            string bookTitle, string author, IReadOnlyList<Character> characters,
            IReadOnlyList<ChapterParagraph> chapter, IReadOnlySet<Guid> replaced)
        {
            _chapter = chapter;
            _replaced = replaced;
            var roster = RosterGrammar.Answerable(characters).ToList();
            _roster = RosterGrammar.AnswerNames(roster.Select(c => c.Name));
            SystemText = BuildSystemText(bookTitle, author, roster);
            _speakers = [.. chapter.Select((p, k) => p.Items
                .Select(i => IsKnown(k, i) ? i.Speaker : null)
                .ToArray())];
        }

        /// <summary>The system message, identical for every exchange of the chapter.</summary>
        public string SystemText { get; }

        /// <summary>Whether <paramref name="item"/>, of paragraph <paramref name="k"/>, has a speaker this run takes as given.</summary>
        public bool IsKnown(int k, ContextItem item) =>
            _replaced.Contains(_chapter[k].ParagraphId) ? item.IsSettled : item.HasSpeaker;

        /// <summary>Item <paramref name="ii"/> of paragraph <paramref name="k"/> shows <c>{name}</c> from now on.</summary>
        public void SetSpeaker(int k, int ii, string name) => _speakers[k][ii] = name;

        /// <summary>The question for <paramref name="labels"/>, by key, printed as the text prints them.</summary>
        public string UserMessage(Exchange exchange, IReadOnlyDictionary<string, string> labels) =>
            "Passage:\n" + string.Join("\n", Lines(_trimStart, LastShown(exchange))) + "\n\n" + Question(exchange, labels);

        /// <summary>What the live stream shows instead of the whole chapter.</summary>
        public string DisplayTail(Exchange exchange, IReadOnlyDictionary<string, string> labels)
        {
            var last = LastShown(exchange);
            return "Passage (tail):\n" + string.Join("\n", Lines(Math.Max(_trimStart, last - TailLines + 1), last))
                + "\n\n" + Question(exchange, labels);
        }

        /// <summary>Trims the passage until the question about <paramref name="exchange"/> fits the budget.</summary>
        public void Fit(Exchange exchange, IReadOnlyDictionary<string, string> labels)
        {
            while (ChapterPassBudget.NeedsTrim(SystemText.Length, UserMessage(exchange, labels).Length, 0) && Trim(exchange))
            {
            }
        }

        /// <summary>
        /// Drops the oldest half of the lines before <paramref name="exchange"/>. False when none is left.
        /// </summary>
        public bool Trim(Exchange exchange)
        {
            var next = ChapterPassBudget.NextTrimStart(_trimStart, exchange.Paragraphs[0]);
            if (next == _trimStart)
                return false;
            _trimStart = next;
            return true;
        }

        /// <summary>
        /// The name check: whether the last word of <paramref name="name"/> stands in the text the
        /// question showed. The printed labels don't count, and nor does the list of choices.
        /// </summary>
        public bool Shows(Exchange exchange, string name)
        {
            if (Word().Matches(name) is not { Count: > 0 } words)
                return false;
            var last = words[^1].Value;
            for (var k = _trimStart; k <= LastShown(exchange); k++)
                for (var ii = 0; ii < _chapter[k].Items.Count; ii++)
                    if (HasWord(_chapter[k].Items[ii].Text, last) || HasWord(_speakers[k][ii], last))
                        return true;
            return false;
        }

        /// <summary>
        /// <c>Q = name</c>, one line per label. A name is a roster name, <c>Unknown</c>, or a name the
        /// text gives, which is what lets an exchange find a person the roster lacks.
        /// </summary>
        public string Grammar(IEnumerable<string> keys) =>
            $"root ::= {string.Join(" \"\\n\" ", keys.Select(k => $"{RosterGrammar.Literal($"{k} = ")} name"))}\n"
            + $"name ::= {string.Join(" | ", _roster.Append(RosterGrammar.UnknownAnswer).Select(RosterGrammar.Literal))}"
            + " | [A-ZÀ-ÖØ-Þ] [A-Za-zÀ-ÖØ-öø-ÿ.'’ -]{1,40}";

        /// <summary>Reads the answer: a name (or <see cref="AttributionWire.Unknown"/>) for each key, or false.</summary>
        public static TryParse<IReadOnlyDictionary<string, string>> Parser(IReadOnlyCollection<string> keys) =>
            (string raw, out IReadOnlyDictionary<string, string>? value, out string? error) =>
            {
                var names = new Dictionary<string, string>();
                foreach (var line in raw.Split('\n'))
                    if (line.Split('=', 2) is [var label, var name] && !string.IsNullOrWhiteSpace(name))
                        names.TryAdd(ScriptLabels.Key(label), name.Trim());

                var complete = keys.All(names.ContainsKey);
                value = complete ? names : null;
                error = complete ? null : "Could not parse the exchange answer.";
                return complete;
            };

        private int LastShown(Exchange exchange) =>
            exchange.Paragraphs[Math.Min(ShownLines, exchange.Paragraphs.Count) - 1];

        private static string Question(Exchange exchange, IReadOnlyDictionary<string, string> labels) =>
            $"In the run of lines from [{exchange.Paragraphs[0]}] to [{exchange.Paragraphs[^1]}], who is "
            + string.Join(" and who is ", labels.Values.Select(l => $"\"{l}\""))
            + "? Answer one line per label, as Label = Name.";

        private IEnumerable<string> Lines(int first, int last)
        {
            for (var k = first; k <= last; k++)
                yield return Line(k);
        }

        /// <summary>
        /// <c>[k] {Name} Q. text</c>. A script line reads as it was printed: its speaker and label
        /// stand before an opening direction, and once however many items the directions cut it into.
        /// </summary>
        private string Line(int k)
        {
            var items = _chapter[k].Items;
            var sb = new StringBuilder().Append('[').Append(k).Append(']');
            var shown = string.Empty;
            var first = items.TakeWhile(i => !i.IsDialog).Count();
            if (first < items.Count && items[first].ScriptLabel is not null)
                sb.Append(shown = Prefix(k, first));

            for (var ii = 0; ii < items.Count; ii++)
            {
                if (items[ii].IsDialog && Prefix(k, ii) is var prefix && (items[ii].ScriptLabel is null || prefix != shown))
                    sb.Append(shown = prefix);
                sb.Append(' ').Append(items[ii].Text);
            }
            return sb.ToString();
        }

        /// <summary><c> {Name} Q.</c>, or as much of it as there is. A label that is a name isn't repeated beside the name.</summary>
        private string Prefix(int k, int ii)
        {
            var label = _chapter[k].Items[ii].ScriptLabel;
            return (_speakers[k][ii] is { } name ? $" {{{name}}}" : string.Empty)
                + (ScriptLabels.IsNotAName(label) ? $" {label}" : string.Empty);
        }

        private static bool HasWord(string? text, string word) =>
            text is not null && Word().Matches(text).Any(m => m.Value.Equals(word, StringComparison.OrdinalIgnoreCase));

        [GeneratedRegex(@"[\p{L}\p{M}\p{N}]+")]
        private static partial Regex Word();

        /// <summary>
        /// The instructions as the prototype measured them (#676). Changing the wording changes the
        /// measured answers, so it needs a measured run of its own.
        /// </summary>
        private static string BuildSystemText(string bookTitle, string author, IReadOnlyList<Character> roster)
        {
            var choices = string.Concat(roster.Select(c => c.Aliases.Count == 0
                ? $"- {c.Name}\n"
                : $"- {c.Name} (also: {string.Join(", ", c.Aliases.Select(a => a.Name))})\n"));

            return $$"""
                You identify who speaks in a transcript or script inside the book "{{bookTitle}}" by {{author}}.

                Some lines carry a label that is not a name, such as "Q." and "A." (question and answer) or "HE:" and "SHE:". In a run of such lines with nothing between them, each label stands for one person. The same label may stand for someone else in another run. Lines already worked out show the speaker as {Name}.

                Choices (the whole book's cast, NOT a list of who is present):
                {{choices}}Unknown: not identified — the visible text has not yet named or uniquely described the speaker

                Rules:
                - Use the lines before the run: who was called or sworn, "Examined by X", "Cross-examined by X", "By X:". The latest of these wins. When nothing has changed since the previous run, the same people go on speaking.
                - An objection, a ruling or a stage direction between two runs does not change who is speaking.
                - Also use who is addressed by name inside the run (the other person, not the speaker).
                - If the person is not in the choices but the text names them, answer with the name as the text gives it.
                - Never pick a name by elimination or plausibility. A wrong name is worse than Unknown.
                """.ReplaceLineEndings("\n");
        }
    }
}
