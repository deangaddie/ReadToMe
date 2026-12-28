using Microsoft.EntityFrameworkCore;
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
            // PROTOTYPE (#678), never merged: what import found, by real id, for the web prototype to show.
            var protoFolder = Path.GetDirectoryName(db.Database.GetDbConnection().DataSource)!;
            var protoOff = File.Exists(Path.Combine(protoFolder, "proto-no-scripts"));
            var protoChapters = new List<object>();
            var protoLabels = new Dictionary<Guid, string>();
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

                        var protoSections = 0;
                        var found = protoOff ? ch.Paragraphs : ScriptDetector.Apply(ch.Paragraphs, _ => protoSections++);
                        if (protoSections > 0)
                        {
                            var lines = found.Where(x => x.Script is not null).Select(x => x.Script!).ToList();
                            protoChapters.Add(new
                            {
                                id = chapter.Id, title = part.Title is { Length: > 0 } pt && pt != ch.Title ? $"{pt}: {ch.Title}" : ch.Title, sections = protoSections, speeches = lines.Count, paragraphs = found.Count,
                                cues = lines.Sum(l => l.Parts.Count(x => x.Cue is not null)), directions = lines.Sum(l => l.Parts.Count(x => x.IsDirection)),
                                labels = lines.GroupBy(l => l.Label.ToUpperInvariant()).OrderByDescending(g => g.Count())
                                    .Select(g => new { label = g.First().Label, count = g.Count(), speaker = g.First().Speaker }),
                            });
                        }
                        foreach (var para in found)
                        {
                            var paragraph = new Paragraph { Id = Guid.NewGuid(), ChapterId = chapter.Id, Order = NextKey() };
                            db.Paragraphs.Add(paragraph);
                            added++;

                            if (para.Script is { } script)
                            {
                                foreach (var bit in script.Parts)
                                {
                                    var protoId = Guid.NewGuid();
                                    if (!bit.IsDirection) protoLabels[protoId] = script.Label;
                                    db.ParagraphItems.Add(new ParagraphItem
                                    {
                                        Id = protoId, ParagraphId = paragraph.Id, Order = NextKey(), ItemType = Read2Me.Data.Enums.ParagraphItemType.Speech,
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

            File.WriteAllText(Path.Combine(protoFolder, "proto-script-report.json"),
                System.Text.Json.JsonSerializer.Serialize(new { off = protoOff, chapters = protoChapters, labels = protoLabels }));
            return Task.FromResult(added);
        }
    }
}
