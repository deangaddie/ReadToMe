using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Read2Me.AppData.Entities;
using Read2Me.Services.Text;

namespace Read2Me.Services.Audio.ParagraphTts
{
    public sealed class TextPreprocessingTtsClient(
        IParagraphTtsClient inner,
        IServiceProvider services,
        ILogger<TextPreprocessingTtsClient> logger) : IParagraphTtsClient
    {
        public Task<Stream> GenerateAsync(
            string text,
            string? voiceInstructions,
            Stream referenceAudioStream,
            ParagraphTtsServiceConfig config,
            string? settingsOverrideJson,
            string? referenceTranscript = null,
            CancellationToken ct = default)
        {
            logger.LogDebug("TextPreprocessing: {StepCount} enabled steps [{Steps}], input {Chars} chars",
                config.EnabledStepIds.Count,
                string.Join(", ", config.EnabledStepIds),
                text.Length);

            var (processed, sounds) = SetAside(text);
            using var scope = services.CreateScope();
            var builtInSource = scope.ServiceProvider.GetRequiredService<IBuiltInStepSource>();
            var subSource = scope.ServiceProvider.GetRequiredService<ITextSubstitutionStepSource>();
            foreach (var id in config.EnabledStepIds)
            {
                var step = services.GetKeyedService<ITextProcessingStep>(id)
                    ?? builtInSource.Resolve(id, config.Id)
                    ?? subSource.Resolve(id);
                if (step is null)
                {
                    logger.LogWarning("Unknown text processing step ID '{StepId}' — skipping", id);
                    continue;
                }
                var before = processed;
                processed = step.Process(processed);
                if (processed != before)
                    logger.LogDebug("Step '{StepId}': changed {Before} -> {After}",
                        id, before, processed);
                else
                    logger.LogDebug("Step '{StepId}': no change", id);
            }

            processed = PutBack(processed, sounds);
            if (processed != text)
                logger.LogDebug("TextPreprocessing complete: output {Chars} chars", processed.Length);

            return inner.GenerateAsync(processed, voiceInstructions, referenceAudioStream, config, settingsOverrideJson, referenceTranscript, ct);
        }

        /// <summary>Stands in for a sound while the steps run. A private-use character, so no step has a rule for it.</summary>
        private const char Placeholder = '\uE000';

        /// <summary>
        /// The text without its bracketed sounds (<see cref="SoundNote"/>), which must reach the TTS as printed: a
        /// step that turns brackets into commas would have the word read out.
        /// </summary>
        private static (string Text, List<string> Sounds) SetAside(string text)
        {
            var notes = SoundNote.NotesIn(text);
            if (notes.Count == 0 || text.Contains(Placeholder))
                return (text, []);

            var rest = new StringBuilder();
            var at = 0;
            foreach (var note in notes)
            {
                rest.Append(text, at, note.Start.Value - at).Append(Placeholder);
                at = note.End.Value;
            }
            return (rest.Append(text, at, text.Length - at).ToString(), [.. notes.Select(n => text[n])]);
        }

        private static string PutBack(string text, List<string> sounds)
        {
            foreach (var sound in sounds)
                if (text.IndexOf(Placeholder) is >= 0 and var at)
                    text = string.Concat(text.AsSpan(0, at), sound, text.AsSpan(at + 1));
            return text;
        }
    }
}
