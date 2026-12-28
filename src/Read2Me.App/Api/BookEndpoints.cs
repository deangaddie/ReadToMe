using Read2Me.Data.Enums;
using System.Threading;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Read2Me.Core.IO;
using Read2Me.Core.Models;
using Read2Me.Data;
using Read2Me.Data.Entities;
using Read2Me.Services;
using Read2Me.Services.Books;
using Read2Me.Services.Characters;
using Read2Me.Services.Mutations;
using Read2Me.Services.Voice;

namespace Read2Me.App.Api
{
    public sealed record NodeDto(Guid Id, string? Title);

    /// <summary>
    /// An item's type as the API reports it: <see cref="Narration"/> or <see cref="Character"/>
    /// for speech (the speaker decides, ADR-0006), a pause kind by name otherwise.
    /// </summary>
    public enum ApiItemType { Narration, Character, Pause, ParagraphPause, ChapterPause, PartPause, VolumePause }

    /// <summary>
    /// <see cref="OrderKey"/> is the item's fractional position key within its paragraph (items
    /// arrive already in that order). <see cref="ItemType"/> stays for older clients; new ones read
    /// <see cref="IsPause"/> and the speaker. The last four are what a script line remembers (ADR 0020),
    /// read-only: <see cref="ScriptLabel"/> is the label as printed, <see cref="SpeakerProtected"/> and
    /// <see cref="CueProtected"/> mean no run changes that value, and <see cref="CueAsked"/> tells an
    /// empty cue a run answered "plain" from one never asked.
    /// </summary>
    public sealed record ParagraphItemDto(
        Guid Id, ApiItemType ItemType, string? Text, Guid? CharacterId, string? AudioFileName,
        string? VoiceInstructions, string OrderKey, bool IsPause,
        string? ScriptLabel, bool SpeakerProtected, bool CueProtected, bool CueAsked);

    /// <summary><see cref="IsPauseParagraph"/>: no items, or a single pause item.</summary>
    public sealed record ParagraphDto(Guid Id, IReadOnlyList<ParagraphItemDto> Items, bool IsPauseParagraph);

    /// <summary>
    /// The Voice a speech item will be spoken in. <see cref="VoiceName"/> is null when no Voice
    /// resolves; <see cref="NarratedBy"/> is the linked narrator's name on a narration item. An entry of
    /// <c>GET …/nodes/Chapter/{id}/voices</c>.
    /// </summary>
    public sealed record ItemVoiceDto(string? VoiceName, string? NarratedBy);
    /// <summary>Exactly one of the three lists is present, chosen by the requested level.</summary>
    public sealed record NodeChildrenDto(
        IReadOnlyList<NodeDto>? Parts,
        IReadOnlyList<NodeDto>? Chapters,
        IReadOnlyList<ParagraphDto>? Paragraphs);
    /// <summary>
    /// A Character paragraph and the nodes it rolls up into — what a selection holds per row. An entry of
    /// <c>GET …/nodes/{level}/{id}/paragraph-ids</c>.
    /// </summary>
    public sealed record ParagraphRefDto(Guid Id, Guid ChapterId, Guid PartId, Guid VolumeId);
    /// <summary>
    /// A speech item audio can be generated for, and the nodes it rolls up into (<see cref="AudioItemRef"/> on
    /// the wire). An entry of <c>GET …/nodes/{level}/{id}/item-ids</c>.
    /// </summary>
    public sealed record AudioItemRefDto(Guid Id, Guid ParagraphId, Guid ChapterId, Guid PartId, Guid VolumeId);
    /// <summary>The body of <c>POST …/characters/bulk-assign-preview</c>: the paragraphs to preview.</summary>
    public sealed record BulkAssignPreviewRequest(Guid[] ParagraphIds);
    /// <summary>
    /// <see cref="BulkAssignPreview"/> on the wire: what a bulk assign over the ids would write.
    /// Paragraphs without Character items count in neither number.
    /// </summary>
    public sealed record BulkAssignPreviewDto(int ParagraphsWithCharacterItems, int CharacterItems);
    /// <summary>
    /// The body of <c>POST …/narration/release-preview</c>: the scope a Release narration would cover; the same
    /// shape as the command, minus its type.
    /// </summary>
    public sealed record NarrationReleasePreviewRequest(
        NarrationReleaseScope Scope,
        Guid NodeId);
    /// <summary>
    /// <see cref="NarrationReleasePreview"/> on the wire: what a Release narration over the scope would write.
    /// <paramref name="Paragraphs"/> are the paragraphs it releases and <paramref name="ItemsWithAudio"/> the
    /// items whose audio it discards. For a Chapter or Part, <paramref name="SpeechMarkers"/> are the markers
    /// that passed (count descending, then marker); empty for a Paragraph and when nothing passes.
    /// </summary>
    public sealed record NarrationReleasePreviewDto(int Paragraphs, int ItemsWithAudio, IReadOnlyList<SpeechMarkerCountDto> SpeechMarkers);
    /// <summary>
    /// A speech marker a Chapter or Part release detected, as written (<c>Q.</c>, <c>Darcy:</c>, <c>—…—</c>),
    /// and how many paragraphs it would release.
    /// </summary>
    public sealed record SpeechMarkerCountDto(string Marker, int Paragraphs);
    public sealed record CharacterAliasDto(Guid Id, string Name);
    public sealed record CharacterDto(Guid Id, string Name, IReadOnlyList<CharacterAliasDto> Aliases);
    /// <summary>
    /// <paramref name="Revision"/>: the book revision the read ran against, a reader's baseline for receipts
    /// and snapshots. <paramref name="StructureRules"/>: what may be inserted where, one entry per anchor
    /// kind — the node menu renders from it.
    /// </summary>
    public sealed record BookOverviewDto(
        bool HasContent,
        IReadOnlyList<NodeDto> Volumes,
        IReadOnlyList<CharacterDto> Characters,
        int TotalParts,
        int TotalChapters,
        long Revision,
        IReadOnlyList<StructureRuleDto> StructureRules);

    /// <summary>
    /// <see cref="StructureRule"/> on the wire, its enums by name. <paramref name="NodeKind"/> is what a command
    /// names the anchor as; <paramref name="MinimumCount"/> is how many of this kind the book always keeps
    /// (Volume: 1).
    /// </summary>
    public sealed record StructureRuleDto(
        StructureAnchor Anchor,
        NodeKind NodeKind,
        IReadOnlyList<StructurePlacementDto> Placements,
        int MinimumCount)
    {
        public static StructureRuleDto From(StructureRule rule) => new(
            rule.Anchor, rule.NodeKind,
            rule.Placements.Select(p => new StructurePlacementDto(p.Placement, p.Creates, p.TextRequired)).ToList(),
            rule.MinimumCount);
    }

    /// <summary>
    /// One placement an anchor allows: the kind it creates (<paramref name="Creates"/>), and whether that node
    /// needs text (<paramref name="TextRequired"/>).
    /// </summary>
    public sealed record StructurePlacementDto(
        Placement Placement,
        NodeKind Creates,
        bool TextRequired);

    public static class BookEndpoints
    {
        public static void MapBookEndpoints(this IEndpointRouteBuilder endpoints)
        {
            endpoints.MapGet("/api/projects/{folder}/book", GetOverviewAsync)
                .ReadsAt()
                .WithSummary("Book overview: volumes, characters and structure counts, the book revision they were read at, and the Structure rules (structureRules: per anchor kind, the placements it allows, the kind each creates, whether text is required, and the minimum count the book keeps). hasContent=false means import has not run.");
            endpoints.MapGet("/api/projects/{folder}/nodes/{level}/{id:guid}/children", GetChildrenAsync)
                .ReadsAt()
                .WithSummary("Ordered children of a node. Volume gives parts, Part gives chapters, Chapter gives paragraphs with their items.");
            endpoints.MapGet("/api/projects/{folder}/nodes/Chapter/{id:guid}/voices", GetChapterVoicesAsync)
                .ReadsAt()
                .WithSummary("Resolved voice per speech item of a chapter: { itemId: { voiceName, narratedBy } }. voiceName null = no voice resolves; narratedBy = the linked narrator's name on narration items.");
            endpoints.MapGet("/api/projects/{folder}/nodes/{level}/{id:guid}/paragraph-ids", GetParagraphIdsAsync)
                .ReadsAt()
                .WithSummary("The Character paragraphs under a node (level: Volume|Part|Chapter) with their chapter/part/volume ids; unprocessedOnly=true keeps those still holding an unattributed line. What 'Select unprocessed' selects.");
            endpoints.MapGet("/api/projects/{folder}/nodes/{level}/{id:guid}/item-ids", GetItemIdsAsync)
                .ReadsAt()
                .WithSummary("The speech items under a node (level: Volume|Part|Chapter) that have a speaker to read them, with their paragraph/chapter/part/volume ids; needsAudioOnly=true keeps those still missing a WAV; narratorOnlyMode=true counts unattributed lines as readable. What an audio tree checkbox or 'Select needs audio' selects.");
            endpoints.MapGet("/api/projects/{folder}/characters", GetCharactersAsync)
                .ReadsAt()
                .WithSummary("All characters with their aliases.");
            endpoints.MapPost("/api/projects/{folder}/characters/bulk-assign-preview", BulkAssignPreviewAsync)
                .RecordsNoStep("A preview; nothing is written.")
                .WithSummary("What a bulk speaker assign over the paragraph ids would write: the dialog lines and the paragraphs holding them. Paragraphs without dialog count in neither.");
            endpoints.MapPost("/api/projects/{folder}/narration/release-preview", NarrationReleasePreviewAsync)
                .RecordsNoStep("A preview; nothing is written.")
                .WithSummary("What a ReleaseNarration command over the scope (Part|Chapter|Paragraph + nodeId) would write: the narration-only paragraphs it would release (for Part and Chapter, only those carrying a speech marker that repeats in at least 5 narration-only paragraphs of their chapter; a Paragraph is unfiltered), how many of their items have audio it would discard, and for Part and Chapter the speechMarkers that passed with the paragraphs each covers (count descending, then marker; empty for a Paragraph and when nothing passes).");
        }

        private static async Task<Results<Ok<BookOverviewDto>, NotFound>> GetOverviewAsync(
            string folder, IFileSystem fs, IBookContentReader reader, BookRevisionSequence revisions)
        {
            if (!ProjectEndpoints.TryResolve(folder, fs, out var folderId))
                return TypedResults.NotFound();

            // Stamped before the read, as `/status` is: a mutation that commits during it carries a
            // higher revision, so a reader that baselines on this one still reloads.
            var revision = revisions.Current(folderId);
            var overview = await reader.GetBookOverviewAsync(folderId);
            return TypedResults.Ok(new BookOverviewDto(
                overview.HasContent,
                overview.Volumes.Select(v => new NodeDto(v.Id, v.Title)).ToList(),
                overview.Characters.Select(ToCharacterDto).ToList(),
                overview.TotalParts,
                overview.TotalChapters,
                revision,
                StructureRules.All.Select(StructureRuleDto.From).ToList()));
        }

        private static async Task<Results<Ok<NodeChildrenDto>, NotFound, ProblemHttpResult>> GetChildrenAsync(
            string folder, string level, Guid id, IFileSystem fs, IBookContentReader reader)
        {
            if (!ProjectEndpoints.TryResolve(folder, fs, out var folderId))
                return TypedResults.NotFound();
            if (!ApiJson.TryParseName<BookNodeLevel>(level, out var nodeLevel))
                return TypedResults.Problem($"Unknown level '{level}'. Expected Volume, Part or Chapter.",
                    statusCode: StatusCodes.Status400BadRequest);

            var children = await reader.GetChildrenAsync(folderId, nodeLevel, id);
            return TypedResults.Ok(new NodeChildrenDto(
                children.Parts?.Select(p => new NodeDto(p.Id, p.Title)).ToList(),
                children.Chapters?.Select(c => new NodeDto(c.Id, c.Title)).ToList(),
                children.Paragraphs?.Select(ToParagraphDto).ToList()));
        }

        private static async Task<Results<Ok<Dictionary<string, ItemVoiceDto>>, NotFound>> GetChapterVoicesAsync(
            string folder, Guid id, IFileSystem fs, IBookContentReader content,
            IProjectCatalogReader catalog, IVoiceResolver voices, CancellationToken ct)
        {
            if (!ProjectEndpoints.TryResolve(folder, fs, out var folderId))
                return TypedResults.NotFound();

            var children = await content.GetChildrenAsync(folderId, BookNodeLevel.Chapter, id);
            var items = (children.Paragraphs ?? [])
                .SelectMany(p => p.Items)
                .Where(i => !ParagraphItemKinds.IsPause(i.ItemType))
                .ToList();
            if (items.Count == 0)
                return TypedResults.Ok(new Dictionary<string, ItemVoiceDto>());

            var names = await voices.ResolveNamesAsync(folderId, items.Select(i => i.Id).ToList(), ct);
            var narrator = await catalog.GetNarratorAsync(folderId, ct);
            return TypedResults.Ok(items.ToDictionary(
                i => i.Id.ToString(),
                i => new ItemVoiceDto(
                    names.GetValueOrDefault(i.Id),
                    narrator.IsLinked && NarrationRule.IsNarration(i) ? narrator.DisplayName : null)));
        }

        private static async Task<Results<Ok<List<ParagraphRefDto>>, NotFound, ProblemHttpResult>> GetParagraphIdsAsync(
            string folder, string level, Guid id, IFileSystem fs, ICharacterReader reader, bool unprocessedOnly = false)
        {
            if (!ProjectEndpoints.TryResolve(folder, fs, out var folderId))
                return TypedResults.NotFound();
            if (!ApiJson.TryParseName<BookNodeLevel>(level, out var nodeLevel))
                return TypedResults.Problem($"Unknown level '{level}'. Expected Volume, Part or Chapter.",
                    statusCode: StatusCodes.Status400BadRequest);

            var refs = await reader.GetCharacterParagraphsAsync(folderId, nodeLevel, id, unprocessedOnly);
            return TypedResults.Ok(refs
                .Select(r => new ParagraphRefDto(r.ParagraphId, r.ChapterId, r.PartId, r.VolumeId))
                .ToList());
        }

        private static async Task<Results<Ok<List<AudioItemRefDto>>, NotFound, ProblemHttpResult>> GetItemIdsAsync(
            string folder, string level, Guid id, IFileSystem fs, IAudioItemReader reader,
            bool needsAudioOnly = false, bool narratorOnlyMode = false)
        {
            if (!ProjectEndpoints.TryResolve(folder, fs, out var folderId))
                return TypedResults.NotFound();
            if (!ApiJson.TryParseName<BookNodeLevel>(level, out var nodeLevel))
                return TypedResults.Problem($"Unknown level '{level}'. Expected Volume, Part or Chapter.",
                    statusCode: StatusCodes.Status400BadRequest);

            var refs = await reader.GetAudioItemRefsAsync(
                folderId, nodeLevel, id, needsAudioOnly, narratorOnlyMode, voicedOnly: true);
            return TypedResults.Ok(refs
                .Select(r => new AudioItemRefDto(r.ParagraphItemId, r.ParagraphId, r.ChapterId, r.PartId, r.VolumeId))
                .ToList());
        }

        private static async Task<Results<Ok<List<CharacterDto>>, NotFound>> GetCharactersAsync(string folder, IFileSystem fs, ICharacterReader reader)
        {
            if (!ProjectEndpoints.TryResolve(folder, fs, out var folderId))
                return TypedResults.NotFound();

            var characters = await reader.GetCharactersWithAliasesAsync(folderId);
            return TypedResults.Ok(characters.Select(ToCharacterDto).ToList());
        }

        private static async Task<Results<Ok<BulkAssignPreviewDto>, NotFound>> BulkAssignPreviewAsync(
            string folder, BulkAssignPreviewRequest request, IFileSystem fs, ICharacterReader reader, CancellationToken ct)
        {
            if (!ProjectEndpoints.TryResolve(folder, fs, out var folderId))
                return TypedResults.NotFound();

            var preview = await reader.GetBulkAssignPreviewAsync(folderId, request.ParagraphIds ?? [], ct);
            return TypedResults.Ok(new BulkAssignPreviewDto(preview.ParagraphsWithCharacterItems, preview.CharacterItems));
        }

        private static async Task<Results<Ok<NarrationReleasePreviewDto>, NotFound, ProblemHttpResult>> NarrationReleasePreviewAsync(
            string folder, NarrationReleasePreviewRequest request, IFileSystem fs, ICharacterReader reader, CancellationToken ct)
        {
            if (!ProjectEndpoints.TryResolve(folder, fs, out var folderId))
                return TypedResults.NotFound();
            if (!NarrationRelease.IsKnownScope(request.Scope))
                return TypedResults.Problem($"Unknown scope '{request.Scope}'. Expected Part, Chapter or Paragraph.",
                    statusCode: StatusCodes.Status400BadRequest);

            var preview = await reader.GetNarrationReleasePreviewAsync(folderId, request.Scope, request.NodeId, ct);
            return TypedResults.Ok(new NarrationReleasePreviewDto(
                preview.Paragraphs,
                preview.ItemsWithAudio,
                [.. preview.SpeechMarkers.Select(m => new SpeechMarkerCountDto(m.Marker, m.Paragraphs))]));
        }

        private static CharacterDto ToCharacterDto(Character c) => new(
            c.Id, c.Name, c.Aliases.Select(a => new CharacterAliasDto(a.Id, a.Name)).ToList());

        private static ParagraphDto ToParagraphDto(Paragraph p) => new(
            p.Id,
            p.Items.Select(i => new ParagraphItemDto(
                i.Id, ApiItemTypeOf(i), i.Text, i.CharacterId, i.AudioFileName,
                i.VoiceInstructions, i.Order, ParagraphItemKinds.IsPause(i.ItemType),
                i.ScriptLabel, i.SpeakerProtected, i.CueProtected, i.CueAsked)).ToList(),
            PauseParagraph.Is(p));

        /// <summary>
        /// The word an API client sees for an item's kind. Storage no longer distinguishes narration
        /// from dialog — the speaker does (ADR-0006) — so the word is computed: narration when the
        /// speaker is the narrator sentinel, dialog otherwise (an unattributed item included), pause
        /// kinds by name.
        /// </summary>
        private static ApiItemType ApiItemTypeOf(ParagraphItem item) => item.ItemType switch
        {
            ParagraphItemType.Pause => ApiItemType.Pause,
            ParagraphItemType.ParagraphPause => ApiItemType.ParagraphPause,
            ParagraphItemType.ChapterPause => ApiItemType.ChapterPause,
            ParagraphItemType.PartPause => ApiItemType.PartPause,
            ParagraphItemType.VolumePause => ApiItemType.VolumePause,
            _ => NarrationRule.IsNarration(item) ? ApiItemType.Narration : ApiItemType.Character,
        };
    }
}
