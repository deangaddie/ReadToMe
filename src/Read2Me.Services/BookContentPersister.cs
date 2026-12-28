using Microsoft.EntityFrameworkCore;
using Read2Me.Core.Models;
using Read2Me.Core.Utils;
using Read2Me.Data;
using Read2Me.Data.Entities;
using Read2Me.Data.Enums;
using Read2Me.Services.Books;

namespace Read2Me.Services
{
    public class BookContentPersister : IBookContentPersister
    {
        public async Task<PersistedContent> PersistAsync(ProjectDbContext db, BookContent content, CancellationToken cancellationToken = default)
        {
            var added = 0;
            string? prev = null;
            var speakers = await StageSpeakersAsync(db, content, cancellationToken);
            var scripts = new List<ScriptChapter>();
            string NextKey() => prev = OrderHelper.GetNextOrder(prev);

            foreach (var vol in content.Volumes)
            {
                var volume = new Volume { Id = Guid.NewGuid(), Title = vol.Title, Order = NextKey() };
                db.Volumes.Add(volume);
                added++;

                foreach (var part in vol.Parts)
                {
                    var partEntity = new Part { Id = Guid.NewGuid(), VolumeId = volume.Id, Title = part.Title, Order = NextKey() };
                    db.Parts.Add(partEntity);
                    added++;

                    foreach (var ch in part.Chapters)
                    {
                        var chapter = new Chapter { Id = Guid.NewGuid(), PartId = partEntity.Id, Title = ch.Title, Order = NextKey() };
                        db.Chapters.Add(chapter);
                        added++;

                        var tally = new ScriptTally();
                        foreach (var para in ch.Paragraphs)
                        {
                            var paragraph = new Paragraph { Id = Guid.NewGuid(), ChapterId = chapter.Id, Order = NextKey() };
                            db.Paragraphs.Add(paragraph);
                            added++;

                            var items = para switch
                            {
                                { Script: { } speech } => SpeechItems(speech, speakers, tally),
                                { IsNarration: true } => [Narration(para.Text)],
                                _ => SplitItems(para.Text),
                            };
                            foreach (var item in items)
                            {
                                item.Id = Guid.NewGuid();
                                item.ParagraphId = paragraph.Id;
                                item.Order = NextKey();
                                db.ParagraphItems.Add(item);
                                added++;
                            }
                        }
                        if (tally.ToChapter(chapter, partEntity) is { } found) scripts.Add(found);
                    }
                }
            }

            return new(added, scripts.Count > 0 ? new ScriptFound(scripts) : null);
        }

        /// <summary>Stages a Character for each named Script label nobody in the book answers to yet.</summary>
        /// <returns>The Character of each label that names one.</returns>
        private static async Task<IReadOnlyDictionary<string, Character>> StageSpeakersAsync(
            ProjectDbContext db, BookContent content, CancellationToken cancellationToken)
        {
            var labels = content.Volumes.SelectMany(v => v.Parts).SelectMany(p => p.Chapters)
                .SelectMany(c => c.Paragraphs).Select(p => p.Script?.Label).OfType<string>().ToList();
            if (labels.Count == 0)
                return new Dictionary<string, Character>();

            var roster = await db.Characters.Include(c => c.Aliases).ToListAsync(cancellationToken);
            var speakers = ScriptSpeakers.Resolve(labels, roster);
            db.Characters.AddRange(speakers.Created);
            var byId = roster.Concat(speakers.Created).ToDictionary(c => c.Id);
            return speakers.ByLabel.ToDictionary(l => l.Key, l => byId[l.Value]);
        }

        private static ParagraphItem Narration(string text) =>
            new() { ItemType = ParagraphItemType.Speech, Text = text, CharacterId = ProjectDbContext.NarratorId };

        private static IEnumerable<ParagraphItem> SplitItems(string text) =>
            NarrationClassifier.Classify(ParagraphSplitter.Split(text), ProjectDbContext.NarratorId)
                .Select(seg => new ParagraphItem { ItemType = seg.ItemType, CharacterId = seg.CharacterId, Text = seg.Text });

        /// <summary>
        /// A speech isn't split on quotes: its directions are what split it. An opening one about delivery becomes the
        /// protected cue of the first spoken item, and the narrator reads the others. A speaker the label names is
        /// protected; one it doesn't (<c>Q.</c>) is left for attribution (ADR 0020).
        /// </summary>
        private static IEnumerable<ParagraphItem> SpeechItems(
            ScriptSpeech speech, IReadOnlyDictionary<string, Character> speakers, ScriptTally tally)
        {
            var speaker = speakers.GetValueOrDefault(speech.Label);
            var (cue, parts) = TakeCue(speech.Parts, speakers.Values);
            tally.Add(speech, speaker, parts);
            foreach (var part in parts)
            {
                if (part.Kind is not ScriptPartKind.Spoken)
                {
                    yield return Narration(part.Text);
                    continue;
                }
                yield return new()
                {
                    ItemType = ParagraphItemType.Speech, Text = part.Text,
                    CharacterId = speaker?.Id, ScriptLabel = speech.Label, SpeakerProtected = speaker is not null,
                    VoiceInstructions = cue, CueProtected = cue is not null,
                };
                cue = null;
            }
        }

        /// <summary>
        /// Takes the opening directions that are about delivery out of the parts. Several make one cue, as long as it
        /// fits the limit for one direction. A speaker's name (<c>[Jack.]</c>) says whom the line is for.
        /// </summary>
        private static (string? Cue, List<ScriptPart> Parts) TakeCue(
            IReadOnlyList<ScriptPart> parts, IEnumerable<Character> speakers)
        {
            if (!parts.Any(p => p.Kind is ScriptPartKind.Spoken)) return (null, [.. parts]);

            string? cue = null;
            var rest = new List<ScriptPart>();
            foreach (var part in parts)
            {
                var own = part.Kind is ScriptPartKind.OpeningDirection ? ScriptDirection.CueOf(part.Text) : null;
                if (own is not null && speakers.Any(s => own.Equals(s.Name, StringComparison.OrdinalIgnoreCase))) own = null;
                var both = cue is null || own is null ? own : $"{cue}, {own}";
                if (both is { Length: <= ScriptDirection.MaxCueLength }) cue = both;
                else rest.Add(part);
            }
            return (cue, rest);
        }
    }
}
