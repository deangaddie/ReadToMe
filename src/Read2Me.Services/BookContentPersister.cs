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
        public async Task<int> PersistAsync(ProjectDbContext db, BookContent content, CancellationToken cancellationToken = default)
        {
            var added = 0;
            string? prev = null;
            var speakers = await StageSpeakersAsync(db, content, cancellationToken);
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

                        foreach (var para in ch.Paragraphs)
                        {
                            var paragraph = new Paragraph { Id = Guid.NewGuid(), ChapterId = chapter.Id, Order = NextKey() };
                            db.Paragraphs.Add(paragraph);
                            added++;

                            var items = para.Script is { } speech ? SpeechItems(speech, speakers) : SplitItems(para.Text);
                            foreach (var item in items)
                            {
                                item.Id = Guid.NewGuid();
                                item.ParagraphId = paragraph.Id;
                                item.Order = NextKey();
                                db.ParagraphItems.Add(item);
                                added++;
                            }
                        }
                    }
                }
            }

            return added;
        }

        /// <summary>Stages a Character for each named Script label nobody in the book answers to yet.</summary>
        private static async Task<IReadOnlyDictionary<string, Guid>> StageSpeakersAsync(
            ProjectDbContext db, BookContent content, CancellationToken cancellationToken)
        {
            var labels = content.Volumes.SelectMany(v => v.Parts).SelectMany(p => p.Chapters)
                .SelectMany(c => c.Paragraphs).Select(p => p.Script?.Label).OfType<string>().ToList();
            if (labels.Count == 0)
                return new Dictionary<string, Guid>();

            var roster = await db.Characters.Include(c => c.Aliases).ToListAsync(cancellationToken);
            var speakers = ScriptSpeakers.Resolve(labels, roster);
            db.Characters.AddRange(speakers.Created);
            return speakers.ByLabel;
        }

        private static IEnumerable<ParagraphItem> SplitItems(string text) =>
            NarrationClassifier.Classify(ParagraphSplitter.Split(text), ProjectDbContext.NarratorId)
                .Select(seg => new ParagraphItem { ItemType = seg.ItemType, CharacterId = seg.CharacterId, Text = seg.Text });

        /// <summary>
        /// A speech isn't split on quotes: its directions are what split it, and the narrator reads them. A
        /// speaker the label names is protected; one it doesn't (<c>Q.</c>) is left for attribution (ADR 0020).
        /// </summary>
        private static IEnumerable<ParagraphItem> SpeechItems(ScriptSpeech speech, IReadOnlyDictionary<string, Guid> speakers)
        {
            Guid? speaker = speakers.TryGetValue(speech.Label, out var id) ? id : null;
            return speech.Parts.Select(part => part.Kind is ScriptPartKind.Spoken
                ? new ParagraphItem
                {
                    ItemType = ParagraphItemType.Speech, Text = part.Text,
                    CharacterId = speaker, ScriptLabel = speech.Label, SpeakerProtected = speaker is not null,
                }
                : new ParagraphItem
                {
                    ItemType = ParagraphItemType.Speech, Text = part.Text, CharacterId = ProjectDbContext.NarratorId,
                });
        }
    }
}
