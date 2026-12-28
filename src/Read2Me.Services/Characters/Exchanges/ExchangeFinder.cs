using System.Text.RegularExpressions;

namespace Read2Me.Services.Characters.Exchanges
{
    /// <summary>
    /// A stretch of script lines whose Script labels are not names, with no other paragraph between
    /// them. Within one, each label is one person.
    /// </summary>
    /// <param name="Paragraphs">Its paragraphs, as ascending indexes into the chapter snapshot.</param>
    internal sealed record Exchange(IReadOnlyList<int> Paragraphs);

    /// <summary>
    /// Finds a chapter's exchanges from the Script labels. Pure, and worked out again on every run:
    /// an exchange is not stored.
    /// </summary>
    internal static partial class ExchangeFinder
    {
        public static IReadOnlyList<Exchange> Find(IReadOnlyList<ChapterParagraph> chapter)
        {
            var exchanges = new List<Exchange>();
            var current = new List<int>();

            void End()
            {
                if (current.Count > 0)
                    exchanges.Add(new Exchange(current));
                current = [];
            }

            for (var k = 0; k < chapter.Count; k++)
            {
                var items = chapter[k].Items;
                if (items.Count == 0)
                    continue; // A pause: nothing is said, so it ends nothing.

                if (!IsExchangeParagraph(items))
                {
                    End();
                    continue;
                }

                if (NamesNewQuestioner(items))
                    End();
                current.Add(k);
            }

            End();
            return exchanges;
        }

        /// <summary>
        /// Whether every spoken line of the paragraph has a label that is not a name. A line the user
        /// gave to the narrator is still under its label, so it doesn't end the exchange.
        /// </summary>
        private static bool IsExchangeParagraph(IReadOnlyList<ContextItem> items) =>
            items.Any(i => ScriptLabels.IsNotAName(i.ScriptLabel))
            && items.All(i => ScriptLabels.IsNotAName(i.ScriptLabel) || (!i.IsDialog && i.ScriptLabel is null));

        /// <summary>
        /// A question that opens by naming who asks it, such as <c>Q. (By Mr. Smith)</c>. The bracket
        /// may be a direction of its own in front of the question.
        /// </summary>
        private static bool NamesNewQuestioner(IReadOnlyList<ContextItem> items) =>
            ScriptLabels.Key(items.First(i => i.ScriptLabel is not null).ScriptLabel!) == "Q"
            && QuestionerOpening().IsMatch(items[0].Text);

        [GeneratedRegex(@"^\s*[(\[]\s*(?i:by)\s+(?:the\s+)?\p{Lu}")]
        private static partial Regex QuestionerOpening();
    }
}
