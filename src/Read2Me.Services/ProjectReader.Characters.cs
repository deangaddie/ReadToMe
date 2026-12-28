using Microsoft.EntityFrameworkCore;
using Read2Me.Core.Models;
using Read2Me.Data;
using Read2Me.Data.Entities;
using Read2Me.Data.Enums;
using Read2Me.Services.Characters;
using Read2Me.Services.Voice;
using VoiceEntity = Read2Me.Data.Entities.Voice;

namespace Read2Me.Services
{
    // ICharacterReader — characters, aliases, voices, voice rules, attribution queries.
    public partial class ProjectReader
    {
        public async Task<List<Character>> GetCharactersAsync(ProjectFolderId folderId)
        {
            var db = await _session.OpenAsync(folderId);
            return await db.Characters.OrderBy(c => c.IsNarrator ? 0 : 1).ThenBy(c => c.Name).ToListAsync();
        }

        public async Task<List<Character>> GetCharactersWithAliasesAsync(ProjectFolderId folderId)
        {
            var db = await _session.OpenAsync(folderId);
            return await db.Characters
                .Include(c => c.Aliases)
                .Include(c => c.Voices)
                .OrderBy(c => c.IsNarrator ? 0 : 1)
                .ThenBy(c => c.Name)
                .ToListAsync();
        }

        public async Task<List<VoiceEntity>> GetCharacterVoicesAsync(ProjectFolderId folderId, Guid characterId)
        {
            var db = await _session.OpenAsync(folderId);
            return await db.Voices
                .Where(v => v.CharacterId == characterId)
                .OrderBy(v => v.CreatedUtc)
                .ToListAsync();
        }

        public async Task<VoiceEntity?> GetVoiceAsync(ProjectFolderId folderId, Guid voiceId)
        {
            var db = await _session.OpenAsync(folderId);
            return await db.Voices.FirstOrDefaultAsync(v => v.Id == voiceId);
        }

        public async Task<Guid?> GetDefaultVoiceIdAsync(ProjectFolderId folderId, Guid characterId)
        {
            var db = await _session.OpenAsync(folderId);
            return await db.VoiceRules
                .Where(r => r.CharacterId == characterId && r.IsDefault)
                .Select(r => (Guid?)r.VoiceId)
                .FirstOrDefaultAsync();
        }

        public async Task<List<VoiceRuleRow>> GetCharacterVoiceRulesAsync(ProjectFolderId folderId, Guid characterId)
        {
            var db = await _session.OpenAsync(folderId);

            var rules = await db.VoiceRules
                .AsNoTracking()
                .Where(r => r.CharacterId == characterId)
                .OrderBy(r => r.Rank)
                .ToListAsync();

            if (rules.Count == 0) return [];

            // Collect anchor node ids for batch lookup.
            var volumeIds    = new HashSet<Guid>();
            var partIds      = new HashSet<Guid>();
            var chapterIds   = new HashSet<Guid>();
            var paragraphIds = new HashSet<Guid>();
            var itemIds      = new HashSet<Guid>();
            var voiceIds     = new HashSet<Guid>();

            foreach (var r in rules)
            {
                voiceIds.Add(r.VoiceId);
                CollectId(r.FromLevel, r.FromNodeId, volumeIds, partIds, chapterIds, paragraphIds, itemIds);
                CollectId(r.ToLevel,   r.ToNodeId,   volumeIds, partIds, chapterIds, paragraphIds, itemIds);
            }

            // Load voice names.
            var voiceNames = await db.Voices
                .AsNoTracking()
                .Where(v => voiceIds.Contains(v.Id))
                .Select(v => new { v.Id, v.Name })
                .ToDictionaryAsync(v => v.Id, v => v.Name ?? "");

            // Load node display names by level.
            Dictionary<Guid, string> volumeNames    = new();
            Dictionary<Guid, string> partNames      = new();
            Dictionary<Guid, string> chapterNames   = new();
            Dictionary<Guid, string> paragraphNames = new();
            Dictionary<Guid, string> itemNames      = new();

            if (volumeIds.Count > 0)
            {
                var rows = await db.Volumes.AsNoTracking()
                    .Where(v => volumeIds.Contains(v.Id))
                    .Select(v => new { v.Id, Name = v.Title ?? "Untitled" })
                    .ToListAsync();
                foreach (var r in rows) volumeNames[r.Id] = r.Name;
            }
            if (partIds.Count > 0)
            {
                var rows = await db.Parts.AsNoTracking()
                    .Where(p => partIds.Contains(p.Id))
                    .Select(p => new { p.Id, Name = p.Title ?? "Untitled" })
                    .ToListAsync();
                foreach (var r in rows) partNames[r.Id] = r.Name;
            }
            if (chapterIds.Count > 0)
            {
                var rows = await db.Chapters.AsNoTracking()
                    .Where(c => chapterIds.Contains(c.Id))
                    .Select(c => new { c.Id, Name = c.Title ?? "Untitled" })
                    .ToListAsync();
                foreach (var r in rows) chapterNames[r.Id] = r.Name;
            }
            if (paragraphIds.Count > 0)
            {
                var rows = await db.Paragraphs.AsNoTracking()
                    .Where(p => paragraphIds.Contains(p.Id))
                    .Select(p => new { p.Id, Name = "#" + (p.Order ?? "") })
                    .ToListAsync();
                foreach (var r in rows) paragraphNames[r.Id] = r.Name;
            }
            if (itemIds.Count > 0)
            {
                var rows = await db.ParagraphItems.AsNoTracking()
                    .Where(pi => itemIds.Contains(pi.Id))
                    .Select(pi => new { pi.Id, Name = pi.Text != null ? pi.Text.Substring(0, Math.Min(pi.Text.Length, 30)) : "" })
                    .ToListAsync();
                foreach (var r in rows) itemNames[r.Id] = "\"" + r.Name + (r.Name.Length == 30 ? "…" : "") + "\"";
            }

            string? ResolveDisplayName(VoiceAnchorLevel? level, Guid? nodeId, out bool dangling)
            {
                dangling = false;
                if (level is null || nodeId is null) return null;
                var id = nodeId.Value;
                bool found;
                string? name;
                switch (level.Value)
                {
                    case VoiceAnchorLevel.Volume:
                        found = volumeNames.TryGetValue(id, out name);
                        break;
                    case VoiceAnchorLevel.Part:
                        found = partNames.TryGetValue(id, out name);
                        break;
                    case VoiceAnchorLevel.Chapter:
                        found = chapterNames.TryGetValue(id, out name);
                        break;
                    case VoiceAnchorLevel.Paragraph:
                        found = paragraphNames.TryGetValue(id, out name);
                        break;
                    case VoiceAnchorLevel.ParagraphItem:
                        found = itemNames.TryGetValue(id, out name);
                        break;
                    default:
                        found = false; name = null;
                        break;
                }
                if (!found) { dangling = true; return null; }
                return name;
            }

            var result = new List<VoiceRuleRow>(rules.Count);
            foreach (var r in rules)
            {
                voiceNames.TryGetValue(r.VoiceId, out var voiceName);
                var fromDisplay = ResolveDisplayName(r.FromLevel, r.FromNodeId, out var fromDangling);
                var toDisplay   = ResolveDisplayName(r.ToLevel,   r.ToNodeId,   out var toDangling);
                result.Add(new VoiceRuleRow(
                    r.Id, r.IsDefault, r.Rank,
                    r.VoiceId, voiceName ?? "",
                    r.FromLevel, r.FromNodeId, fromDisplay, fromDangling,
                    r.ToLevel, r.ToNodeId, toDisplay, toDangling));
            }
            return result;
        }

        private static void CollectId(
            VoiceAnchorLevel? level, Guid? nodeId,
            HashSet<Guid> volumeIds, HashSet<Guid> partIds, HashSet<Guid> chapterIds,
            HashSet<Guid> paragraphIds, HashSet<Guid> itemIds)
        {
            if (level is null || nodeId is null) return;
            switch (level.Value)
            {
                case VoiceAnchorLevel.Volume:       volumeIds.Add(nodeId.Value);    break;
                case VoiceAnchorLevel.Part:         partIds.Add(nodeId.Value);      break;
                case VoiceAnchorLevel.Chapter:      chapterIds.Add(nodeId.Value);   break;
                case VoiceAnchorLevel.Paragraph:    paragraphIds.Add(nodeId.Value); break;
                case VoiceAnchorLevel.ParagraphItem: itemIds.Add(nodeId.Value);     break;
            }
        }

        public async Task<List<CharacterLine>> GetCharacterLinesAsync(ProjectFolderId folderId, Guid characterId)
        {
            var db = await _session.OpenAsync(folderId);
            return await db.ParagraphItems
                // The speaker alone says whose line this is; a narration item the user gave to a
                // character is that character's line now (ADR-0006).
                .Where(i => i.CharacterId == characterId)
                .OrderBy(i => i.Paragraph.Chapter.Part.Volume.Order)
                .ThenBy(i => i.Paragraph.Chapter.Part.Order)
                .ThenBy(i => i.Paragraph.Chapter.Order)
                .ThenBy(i => i.Paragraph.Order)
                .ThenBy(i => i.Order)
                .Select(i => new CharacterLine(i.Id, i.ParagraphId, i.Paragraph.ChapterId, i.Text ?? string.Empty))
                .ToListAsync();
        }

        public async Task<List<CharacterSummary>> GetCharacterSummariesAsync(ProjectFolderId folderId)
        {
            var db = await _session.OpenAsync(folderId);
            return await db.Characters
                .OrderBy(c => c.IsNarrator ? 0 : 1)
                .ThenBy(c => c.Name)
                .Select(c => new CharacterSummary(
                    c.Id,
                    c.Name,
                    c.Aliases.OrderBy(a => a.Name).Select(a => new CharacterAliasRef(a.Id, a.Name)).ToList(),
                    // The speaker alone says whose line this is (ADR-0006) — same rule as
                    // GetCharacterLinesAsync, so the count and the list agree.
                    db.ParagraphItems.Count(i => i.CharacterId == c.Id),
                    c.Voices.Count,
                    // VoiceReadiness.IsReady, spelled out for the query translator.
                    c.Voices.Count(v => v.AudioFileName != null && v.AudioFileName != ""),
                    c.IsNarrator))
                .ToListAsync();
        }

        public async Task<List<CharacterParagraphRef>> GetCharacterParagraphsAsync(
            ProjectFolderId folderId, BookNodeLevel level, Guid nodeId, bool unprocessedOnly = false)
        {
            var db = await _session.OpenAsync(folderId);

            var q = DialogUnder(db, level, nodeId);
            if (unprocessedOnly)
                q = q.Where(i => i.CharacterId == null);

            return await q
                .Select(i => new CharacterParagraphRef(
                    i.ParagraphId,
                    i.Paragraph.ChapterId,
                    i.Paragraph.Chapter.PartId,
                    i.Paragraph.Chapter.Part.VolumeId))
                .Distinct()
                .ToListAsync();
        }

        private static IQueryable<Data.Entities.ParagraphItem> DialogUnder(
            ProjectDbContext db, BookNodeLevel level, Guid nodeId)
        {
            var q = db.ParagraphItems.Where(NarrationRule.IsDialogExpression);
            return level switch
            {
                BookNodeLevel.Volume  => q.Where(i => i.Paragraph.Chapter.Part.VolumeId == nodeId),
                BookNodeLevel.Part    => q.Where(i => i.Paragraph.Chapter.PartId == nodeId),
                _                     => q.Where(i => i.Paragraph.ChapterId == nodeId),
            };
        }

        public async Task<List<CharacterParagraphRef>> GetUnprocessedParagraphsAsync(
            ProjectFolderId folderId, BookNodeLevel level, Guid nodeId)
        {
            var db = await _session.OpenAsync(folderId);

            var waiting = await DialogUnder(db, level, nodeId)
                .Where(WaitingCue.IsLineExpression)
                .Where(WaitingCue.HasScriptLabelExpression)
                .Select(i => new CharacterParagraphRef(
                    i.ParagraphId,
                    i.Paragraph.ChapterId,
                    i.Paragraph.Chapter.PartId,
                    i.Paragraph.Chapter.Part.VolumeId,
                    true))
                .Distinct()
                .ToListAsync();

            // An unattributed line decides for its paragraph: it is asked who speaks, as ever.
            var unattributed = await GetCharacterParagraphsAsync(folderId, level, nodeId, unprocessedOnly: true);
            var taken = unattributed.Select(r => r.ParagraphId).ToHashSet();
            return [.. unattributed, .. waiting.Where(r => !taken.Contains(r.ParagraphId))];
        }

        public async Task<List<CueParagraphRef>> GetCueParagraphsAsync(
            ProjectFolderId folderId, CueRunScope scope, CancellationToken ct = default)
        {
            var db = await _session.OpenAsync(folderId);
            var dialog = scope switch
            {
                CueRunScope.Node node => DialogUnder(db, node.Level, node.NodeId),
                // One parameter at any length, as in GetCharacterParagraphRefsAsync.
                CueRunScope.Paragraphs selection => db.ParagraphItems
                    .Where(NarrationRule.IsDialogExpression)
                    .Where(i => selection.Ids.Contains(i.ParagraphId)),
                _ => db.ParagraphItems.Where(NarrationRule.IsDialogExpression),
            };
            var taken = scope is CueRunScope.Paragraphs
                ? dialog.Where(i => i.CharacterId != null)
                : dialog.Where(WaitingCue.IsLineExpression);

            var lines = await taken
                .Where(i => !i.CueProtected)
                .Select(i => new CueLineRow(i.ParagraphId, i.Paragraph.ChapterId, i.Paragraph.Chapter.PartId,
                    i.Paragraph.Chapter.Part.VolumeId, true, i.AudioFileName != null))
                .ToListAsync(ct);
            var noSpeaker = await dialog
                .Where(i => i.CharacterId == null)
                .Select(i => new CueLineRow(i.ParagraphId, i.Paragraph.ChapterId, i.Paragraph.Chapter.PartId,
                    i.Paragraph.Chapter.Part.VolumeId, false, false))
                .ToListAsync(ct);

            return [.. lines.Concat(noSpeaker)
                .GroupBy(l => (l.ParagraphId, l.ChapterId, l.PartId, l.VolumeId))
                .Select(g => new CueParagraphRef(
                    g.Key.ParagraphId, g.Key.ChapterId, g.Key.PartId, g.Key.VolumeId,
                    Lines: g.Count(l => l.HasSpeaker),
                    LinesWithAudio: g.Count(l => l.HasAudio),
                    NoSpeaker: g.Count(l => !l.HasSpeaker)))];
        }

        private sealed record CueLineRow(
            Guid ParagraphId, Guid ChapterId, Guid PartId, Guid VolumeId, bool HasSpeaker, bool HasAudio);

        public async Task<WaitingCueCounts> GetWaitingCueCountsAsync(ProjectFolderId folderId, CancellationToken ct = default)
        {
            var db = await _session.OpenAsync(folderId);
            var waiting = db.ParagraphItems.Where(NarrationRule.IsDialogExpression).Where(WaitingCue.IsLineExpression);
            return new WaitingCueCounts(
                await waiting.CountAsync(ct),
                await waiting.CountAsync(WaitingCue.HasScriptLabelExpression, ct));
        }

        public async Task<List<CharacterParagraphRef>> GetCharacterParagraphRefsAsync(
            ProjectFolderId folderId, IReadOnlyList<Guid> paragraphIds)
        {
            if (paragraphIds.Count == 0) return [];

            var db = await _session.OpenAsync(folderId);

            // Same IN (SELECT value FROM json_each(@ids)) rendering as the bulk preview: one
            // parameter at any length.
            return await db.ParagraphItems
                .Where(i => paragraphIds.Contains(i.ParagraphId))
                .Where(NarrationRule.IsDialogExpression)
                .Select(i => new CharacterParagraphRef(
                    i.ParagraphId,
                    i.Paragraph.ChapterId,
                    i.Paragraph.Chapter.PartId,
                    i.Paragraph.Chapter.Part.VolumeId))
                .Distinct()
                .ToListAsync();
        }

        public async Task<int> CountUnattributedCharacterItemsAsync(ProjectFolderId folderId, Guid paragraphId)
        {
            var db = await _session.OpenAsync(folderId);
            // Unattributed is "no speaker at all", with no type qualifier left — but a pause has no
            // speaker either and is not work, so the speech filter stays.
            return await db.ParagraphItems
                .Where(ParagraphItemKinds.IsSpeechExpression)
                .CountAsync(i => i.ParagraphId == paragraphId && i.CharacterId == null);
        }

        public async Task<BulkAssignPreview> GetBulkAssignPreviewAsync(
            ProjectFolderId folderId, IReadOnlyList<Guid> paragraphIds, CancellationToken ct = default)
        {
            if (paragraphIds.Count == 0) return new BulkAssignPreview(0, 0);

            var db = await _session.OpenAsync(folderId);

            // One round trip: item count per paragraph that has at least one Character item.
            // EF renders Contains as IN (SELECT value FROM json_each(@ids)) — one parameter at any length.
            var perParagraph = await db.ParagraphItems
                .Where(i => paragraphIds.Contains(i.ParagraphId))
                .Where(NarrationRule.IsDialogExpression)
                .GroupBy(i => i.ParagraphId)
                .Select(g => g.Count())
                .ToListAsync(ct);

            return new BulkAssignPreview(perParagraph.Count, perParagraph.Sum());
        }

        public async Task<NarrationReleasePreview> GetNarrationReleasePreviewAsync(
            ProjectFolderId folderId, NarrationReleaseScope scope, Guid nodeId, CancellationToken ct = default)
        {
            var db = await _session.OpenAsync(folderId);
            var selection = await NarrationRelease.SelectAsync(db, scope, nodeId, ct);

            return new NarrationReleasePreview(
                selection.Paragraphs.Count, selection.Items.Count(i => i.HasAudio), selection.Markers);
        }

        public async Task<CastCounts> GetCastCountsAsync(ProjectFolderId folderId, CancellationToken ct = default)
        {
            var db = await _session.OpenAsync(folderId);

            var characters = await db.Characters.CountAsync(c => !c.IsNarrator, ct);
            var speakerIds = await db.ParagraphItems
                .Where(ParagraphItemKinds.IsSpeechExpression)
                .Where(i => i.CharacterId != null)
                .Select(i => i.CharacterId!.Value)
                .Distinct()
                .ToListAsync(ct);

            // Narration belongs to whoever narrates: the linked character speaks it with their voice.
            var narrator = await NarratorIdentity.LoadAsync(db, ct);
            var speakers = speakerIds
                .Select(id => id == ProjectDbContext.NarratorId ? narrator.CharacterId : id)
                .ToHashSet();

            var withAudio = await db.Voices
                .Where(v => v.AudioFileName != null && v.AudioFileName != "")
                .Select(v => v.CharacterId)
                .Distinct()
                .ToListAsync(ct);

            return new CastCounts(characters, speakers.Count, withAudio.Count(speakers.Contains));
        }

        public async Task<HashSet<Guid>> GetNodesWithCharacterParagraphsAsync(ProjectFolderId folderId)
        {
            var db = await _session.OpenAsync(folderId);

            // Chapter/Part/Volume ids of every character-bearing paragraph, in one round trip.
            var rows = await db.ParagraphItems
                .Where(NarrationRule.IsDialogExpression)
                .Select(i => new
                {
                    ChapterId = i.Paragraph.ChapterId,
                    PartId = i.Paragraph.Chapter.PartId,
                    VolumeId = i.Paragraph.Chapter.Part.VolumeId,
                })
                .Distinct()
                .ToListAsync();

            var nodes = new HashSet<Guid>();
            foreach (var r in rows)
            {
                nodes.Add(r.ChapterId);
                nodes.Add(r.PartId);
                nodes.Add(r.VolumeId);
            }
            return nodes;
        }
    }
}
