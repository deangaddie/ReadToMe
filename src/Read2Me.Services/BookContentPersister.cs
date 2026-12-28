using Read2Me.Core.Models;
using Read2Me.Core.Utils;
using Read2Me.Data;
using Read2Me.Data.Entities;
using Read2Me.Services.Books;

namespace Read2Me.Services
{
    public class BookContentPersister : IBookContentPersister
    {
        public Task<int> PersistAsync(ProjectDbContext db, BookContent content, CancellationToken cancellationToken = default)
        {
            var added = 0;
            string? prev = null;
            var characters = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
            Guid? SpeakerId(string? name)
            {
                if (name is null) return null;
                if (characters.TryGetValue(name, out var id)) return id;
                db.Characters.Add(new Character { Id = characters[name] = Guid.NewGuid(), Name = name });
                return characters[name];
            }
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

                        foreach (var para in ScriptDetector.Apply(ch.Paragraphs, m => Console.WriteLine($"  SCRIPT [{ch.Title}] {m}")))
                        {
                            var paragraph = new Paragraph { Id = Guid.NewGuid(), ChapterId = chapter.Id, Order = NextKey() };
                            db.Paragraphs.Add(paragraph);
                            added++;

                            if (para.Script is { } script)
                            {
                                foreach (var bit in script.Parts)
                                {
                                    db.ParagraphItems.Add(new ParagraphItem
                                    {
                                        Id = Guid.NewGuid(), ParagraphId = paragraph.Id, Order = NextKey(), ItemType = Read2Me.Data.Enums.ParagraphItemType.Speech,
                                        CharacterId = bit.IsDirection ? ProjectDbContext.NarratorId : SpeakerId(script.Speaker),
                                        Text = bit.Text, VoiceInstructions = bit.Cue,
                                    });
                                    added++;
                                }
                                continue;
                            }

                            var segments = ParagraphSplitter.Split(para.Text);
                            var attributed = NarrationClassifier.Classify(segments, ProjectDbContext.NarratorId);
                            foreach (var seg in attributed)
                            {
                                db.ParagraphItems.Add(new ParagraphItem
                                {
                                    Id = Guid.NewGuid(),
                                    ParagraphId = paragraph.Id,
                                    Order = NextKey(),
                                    ItemType = seg.ItemType,
                                    CharacterId = seg.CharacterId,
                                    Text = seg.Text
                                });
                                added++;
                            }
                        }
                    }
                }
            }

            return Task.FromResult(added);
        }
    }
}
