using System.Text;
using System.Text.Json;
using Read2Me.AppData.Entities;
using Read2Me.Services.Characters.ChapterPass;
using Read2Me.Services.Llm;

namespace Read2Me.Services.Characters.Cues
{
    /// <summary>
    /// The cue-only question of the Full and Simple styles: how is this line spoken? It shows the
    /// paragraphs around the line as a script, each item on a row of its own, so a direction the
    /// narrator reads stands just before the line it belongs to. The rules for the cue are the chapter
    /// pass's (<see cref="ChapterPassPrompt"/>), since its cues are judged from how a line sounds rather
    /// than from what the text says about it.
    /// </summary>
    internal sealed class CuePrompt(
        string bookTitle, string author, IReadOnlyList<ChapterParagraph> chapter, int before, int after) : ICuePrompt
    {
        /// <summary>Room for a cue and its JSON, and to see that a cue ran over the limit.</summary>
        private const int MaxTokens = 64;

        private const string NarratorRow = "NARRATOR";

        private const string JsonSchema =
            """{"type":"object","properties":{"cue":{"type":"string"}},"required":["cue"],"additionalProperties":false}""";

        private int _before = before;
        private int _after = after;

        private readonly string _system = BuildSystemText(bookTitle, author);

        /// <inheritdoc/>
        public LlmRunRequest Request(int k, int ii, QueuedParagraph item, LlmServerConfig config, double temperature) =>
            new(config, UserMessage(k, ii), $"[{k}.{ii}] {item.Preview}", JsonSchema, CompletionShape.Object,
                DisableThinking: true, Overrides: new LlmRunOverrides(MaxTokens, temperature), SystemPrompt: _system);

        /// <inheritdoc/>
        public TryParse<string> Parser => TryParseCue;

        /// <inheritdoc/>
        public bool NeedsTrim(int k, int ii) =>
            ChapterPassBudget.NeedsTrim(_system.Length, UserMessage(k, ii).Length, 0);

        /// <inheritdoc/>
        public bool Trim(int k)
        {
            if (_before == 0 && _after == 0)
                return false;
            _before /= 2;
            _after /= 2;
            return true;
        }

        private string UserMessage(int k, int ii)
        {
            var sb = new StringBuilder("Passage:\n");
            for (var p = Math.Max(0, k - _before); p <= Math.Min(chapter.Count - 1, k + _after); p++)
                for (var i = 0; i < chapter[p].Items.Count; i++)
                    sb.Append(Row(chapter[p].Items[i], asked: p == k && i == ii)).Append('\n');
            return sb.Append($"\nHow does {chapter[k].Items[ii].Speaker} say the line marked ⟦ ⟧?").ToString();
        }

        /// <summary>
        /// One row of the passage. A spoken line nobody is stored as speaking shows its printed label
        /// when that label is not a name (<see cref="ContextItem.PromptText"/>), so a question can be
        /// told from its answer (#718). A line with a speaker keeps just its text: the name says more.
        /// </summary>
        private static string Row(ContextItem item, bool asked)
        {
            if (!item.IsDialog)
                return $"{NarratorRow}: {item.Text}";
            if (!item.HasSpeaker)
                return $"(unknown): {item.PromptText}";
            return asked ? $"{item.Speaker}: ⟦{item.Text}⟧" : $"{item.Speaker}: {item.Text}";
        }

        /// <summary>
        /// <c>{"cue": "…"}</c>. "plain" and an empty cue are both the neutral line, so null. A missing
        /// cue, or one over <see cref="DeliveryCue.MaxAnswerLength"/>, is no answer.
        /// </summary>
        private static bool TryParseCue(string raw, out string? cue, out string? error)
        {
            cue = null;
            try
            {
                using var answer = JsonDocument.Parse(raw);
                if (answer.RootElement.ValueKind == JsonValueKind.Object
                    && answer.RootElement.TryGetProperty("cue", out var value) && value.ValueKind == JsonValueKind.String)
                {
                    const int max = DeliveryCue.MaxAnswerLength;
                    var answered = DeliveryCue.FromAnswer(value.GetString());
                    error = answered?.Length > max ? $"The delivery cue is over {max} characters." : null;
                    cue = error is null ? answered : null;
                    return error is null;
                }
            }
            catch (JsonException)
            {
            }
            error = "Could not read a delivery cue in the answer.";
            return false;
        }

        /// <summary>
        /// The instructions as measured for #693. Changing the wording changes the measured cues, so it
        /// needs a measured run of its own.
        /// </summary>
        private static string BuildSystemText(string bookTitle, string author) =>
            $$"""
            You direct the voice actors of the audiobook "{{bookTitle}}" by {{author}}. Who speaks each line is already settled. You decide only how one line is spoken.

            The passage has one row per piece of text: the speaker's name, or {{NarratorRow}} for text the narrator reads, then the words. A stage direction read by the narrator just before a line usually says how that line is spoken, or what the speaker does meanwhile. The line to judge is marked ⟦ ⟧.

            Answer with a short cue for the voice actor on how the marked line sounds: its emotion or tone in one or two adjectives (e.g. "dry, amused", "soft, hesitant").
            - Add one volume or pace word only when the line is clearly louder, quieter, faster or slower than ordinary speech ("angry, shouting", "frightened, whispered"). Never fill in with "moderate", "measured", "steady" or "even".
            - Judge how the line sounds from its words and the scene, even when nothing says it outright.
            - If the narrator's text says how the line is spoken ("softly", "whispered", "shouted"), the cue must agree with it.
            - Describe only the voice. Never sounds or actions other than speech ("chuckling", "laughing", "sighing", "smiling"), gestures, or what the line is about. Never speech verbs ("said", "replied", "asked").
            - Many lines are neutral: a routine question, a short factual answer, a statement of fact with no feeling behind it. For those the cue is exactly "plain", with no other word. Do not describe neutrality ("formal", "matter-of-fact", "calm", "brief").
            - At most {{DeliveryCue.MaxAnswerLength}} characters.
            - Return only JSON: {"cue": "..."}
            """.ReplaceLineEndings("\n");
    }
}
