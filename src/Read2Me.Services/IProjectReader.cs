using Read2Me.Core.Models;
using Read2Me.Data;
using Read2Me.Data.Entities;
using Read2Me.Data.Enums;
using Read2Me.Services.Audio;
using Read2Me.Services.Characters;
using Read2Me.Services.NodeStatus;
using Read2Me.Services.Voice;
using VoiceEntity = Read2Me.Data.Entities.Voice;

namespace Read2Me.Services
{
    public sealed record BookOverview(
        string? Filename,
        bool HasContent,
        IReadOnlyList<Volume> Volumes,
        IReadOnlyList<Character> Characters,
        int TotalParts,
        int TotalChapters,
        HashSet<Guid> SelectableNodeIds,
        IReadOnlyDictionary<Guid, int> NodeCharacterParagraphCounts);

    /// <summary>
    /// One existing <c>ParagraphItem</c> of a context paragraph, in the wire shape the LLM answers
    /// in: <see cref="Type"/> is "narration" or "dialog"; <see cref="Speaker"/> is the attributed
    /// character name, "narrator" for narration, or "unknown" for an unattributed dialog item.
    /// <see cref="ItemId"/> is the item's own id — the query paragraph's items are numbered for the
    /// answer, and the id behind each index is what the apply stamps by (never a re-resolved
    /// position).
    /// <see cref="ScriptLabel"/> is the speaker label a script prints before the item, and
    /// <see cref="SpeakerProtected"/> whether the script gave the speaker (ADR 0020).
    /// <see cref="Cue"/>, <see cref="CueAsked"/> and <see cref="CueProtected"/> are what is stored
    /// about its delivery cue, and <see cref="SpeakerId"/> is the Character behind <see cref="Speaker"/>.
    /// </summary>
    public sealed record ContextItem(
        Guid ItemId, string Text, string Type, string Speaker,
        string? ScriptLabel = null, bool SpeakerProtected = false,
        string? Cue = null, bool CueAsked = false, bool CueProtected = false, Guid? SpeakerId = null)
    {
        public bool HasCue => !string.IsNullOrEmpty(Cue);

        /// <summary>A spoken item somebody is stored as speaking.</summary>
        public bool HasSpeaker => IsDialog && !Llm.AttributionWire.IsUnknownSpeaker(Speaker);

        /// <summary>
        /// A spoken item whose speaker the script gave: nobody is asked who speaks it, only how
        /// (<see cref="Characters.Cues.CueStep"/>).
        /// </summary>
        public bool IsSettled => SpeakerProtected && HasSpeaker;

        /// <summary>The in-memory form of <see cref="WaitingCue.IsLineExpression"/>.</summary>
        public bool WaitsForCue => HasSpeaker && !HasCue && !CueAsked;

        /// <summary><see cref="WaitsForCue"/>, narrowed by <see cref="WaitingCue.HasScriptLabelExpression"/>.</summary>
        public bool WaitsForScriptCue => WaitsForCue && ScriptLabel is not null;

        /// <summary>
        /// The text as a prompt shows it: a printed label that is not a name (<c>Q.</c>) stands in
        /// front, because without it a question can't be told from an answer.
        /// </summary>
        public string PromptText =>
            Characters.Exchanges.ScriptLabels.IsNotAName(ScriptLabel) ? $"{ScriptLabel} {Text}" : Text;

        /// <summary>
        /// A spoken item — the only kind an attribution answer may stamp, and so the only kind whose
        /// missing speaker is worth escalating. Narration is never attributable: its speaker is
        /// already the narrator, whether the splitter decided that at import or the user did by hand
        /// (ADR-0006), and assigning the narrator is therefore also the re-attribution lock.
        /// </summary>
        public bool IsDialog =>
            string.Equals(Type, Llm.AttributionWire.Dialog, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// A paragraph in an attribution context: its raw full text plus its current item split. Both
    /// query and context paragraphs are fed to the LLM as their items — the split is frozen
    /// (ADR-0005), so the model answers a speaker per existing item rather than re-splitting text.
    /// </summary>
    public sealed record ContextParagraph(string Text, IReadOnlyList<ContextItem> Items);

    /// <summary>
    /// One paragraph of a chapter-pass snapshot: its id and its speech items in <c>Order</c>
    /// sequence, in the wire shape (index = the item's position, which is what an answer names).
    /// </summary>
    public sealed record ChapterParagraph(Guid ParagraphId, IReadOnlyList<ContextItem> Items);

    /// <summary>Text of a target paragraph plus its nearest neighbours within the same chapter.</summary>
    public sealed record ParagraphContext(
        ContextParagraph Query,
        IReadOnlyList<ContextParagraph> Preceding,
        IReadOnlyList<ContextParagraph> Following);

    /// <summary>
    /// One paragraph in a batch attribution context. <see cref="TargetIndex"/> is set only on
    /// the paragraphs to attribute (0-based, in order); context paragraphs carry their known
    /// speakers instead.
    /// </summary>
    public sealed record BatchContextEntry(string Text, IReadOnlyList<ContextItem> Items, int? TargetIndex);

    /// <summary>
    /// Context for a multi-paragraph attribution request: a flat ordered span of paragraphs
    /// covering [before window … contiguous target run … after window].
    /// <see cref="IncludedIds"/> is the leading contiguous run of the requested paragraph ids
    /// (indexes match <see cref="BatchContextEntry.TargetIndex"/>); <see cref="DeferredIds"/> are
    /// requested ids trimmed off because an unassigned character paragraph not in the request
    /// sits between them and the run.
    /// </summary>
    public sealed record ParagraphBatchContext(
        IReadOnlyList<BatchContextEntry> Entries,
        IReadOnlyList<Guid> IncludedIds,
        IReadOnlyList<Guid> DeferredIds);

    /// <summary>
    /// Ordered children of a node at a given hierarchy level.
    /// Exactly one list is populated; the others are null.
    /// parentLevel=Volume → Parts; Part → Chapters; Chapter → Paragraphs (with Items included).
    /// </summary>
    public sealed record AssemblyManifestEntry(
        Guid ParagraphItemId,
        ParagraphItemType ItemType,
        string? AudioRelativePath,
        Guid VolumeId,
        string? VolumeTitle,
        Guid PartId,
        string? PartTitle,
        Guid ChapterId,
        string? ChapterTitle);

    public sealed record HierarchyChildren(
        List<Part>? Parts,
        List<Chapter>? Chapters,
        List<Paragraph>? Paragraphs);

    /// <summary>A resolved voice rule row for UI rendering.</summary>
    public sealed record VoiceRuleRow(
        Guid Id,
        bool IsDefault,
        string Rank,
        Guid VoiceId,
        string VoiceName,
        VoiceAnchorLevel? FromLevel,
        Guid? FromNodeId,
        string? FromDisplayName,
        bool FromDangling,
        VoiceAnchorLevel? ToLevel,
        Guid? ToNodeId,
        string? ToDisplayName,
        bool ToDangling);

    /// <summary>Workspace-level project catalog: which projects exist and their metadata.</summary>
    public interface IProjectCatalogReader
    {
        IReadOnlyList<string> GetProjects();
        Task<IReadOnlyList<ProjectSummary>> GetProjectSummariesAsync();
        Task<Project?> GetProjectAsync(ProjectFolderId folderId);

        /// <summary>
        /// Who narrates this project's book — the read-time projection of the narrator link
        /// (ADR-0004). Rides the context <see cref="GetProjectAsync"/> already opened.
        /// </summary>
        Task<NarratorIdentity> GetNarratorAsync(ProjectFolderId folderId, CancellationToken ct = default);

        /// <summary>The Pipeline steps the user confirmed or skipped, in Pipeline order. Steps with no row are open.</summary>
        Task<IReadOnlyList<StepCheckpoint>> GetStepCheckpointsAsync(ProjectFolderId folderId, CancellationToken ct = default);
    }

    /// <summary>Book structure and text: volumes/parts/chapters/paragraphs and their content.</summary>
    public interface IBookContentReader
    {
        Task<BookOverview> GetBookOverviewAsync(ProjectFolderId folderId);
        Task<bool> HasBookContentAsync(ProjectFolderId folderId);

        /// <summary>Paragraphs that are pauses: no items, or one pause item (<c>PauseParagraph.Is</c> in SQL).</summary>
        Task<int> CountPauseParagraphsAsync(ProjectFolderId folderId, CancellationToken ct = default);
        Task<List<Volume>> GetVolumesAsync(ProjectFolderId folderId);
        Task<List<Part>> GetPartsAsync(ProjectFolderId folderId, Guid volumeId);
        Task<List<Chapter>> GetChaptersAsync(ProjectFolderId folderId, Guid partId);
        Task<List<Paragraph>> GetChapterParagraphsAsync(ProjectFolderId folderId, Guid chapterId);

        /// <summary>
        /// Returns exactly the named paragraphs, Items included, ordered within each chapter.
        /// Paragraphs the Book no longer has are simply absent — which is how a caller learns that
        /// a targeted refresh needs a rebuild instead.
        /// </summary>
        Task<List<Paragraph>> GetParagraphsAsync(ProjectFolderId folderId, IReadOnlyCollection<Guid> paragraphIds);

        /// <summary>
        /// Returns the ordered structural children of <paramref name="parentId"/> at <paramref name="parentLevel"/>.
        /// Volume → Parts; Part → Chapters; Chapter → Paragraphs (Items included).
        /// Returns an empty result if the parent is not found.
        /// </summary>
        Task<HierarchyChildren> GetChildrenAsync(ProjectFolderId folderId, BookNodeLevel parentLevel, Guid parentId);
        Task<int> GetTotalPartCountAsync(ProjectFolderId folderId);
        Task<int> GetTotalChapterCountAsync(ProjectFolderId folderId);

        /// <summary>
        /// Every volume, part and chapter title and every paragraph item's text, blanks left out, in
        /// no particular order — the corpus a case change learns the book's names from.
        /// </summary>
        Task<IReadOnlyList<string>> GetBookTextAsync(ProjectFolderId folderId, CancellationToken ct = default);

        // Returns paragraphs from the given id set ordered by book position (Volume→Part→Chapter→Paragraph order).
        // Preview is the first character item's text, truncated.
        Task<List<(Guid ParagraphId, string Preview)>> GetOrderedParagraphsAsync(ProjectFolderId folderId, IEnumerable<Guid> paragraphIds);

        /// <summary>
        /// Returns the text of <paramref name="paragraphId"/> plus up to <paramref name="before"/> preceding
        /// and <paramref name="after"/> following paragraphs within the same chapter.
        /// Returns null if the paragraph is not found.
        /// </summary>
        Task<ParagraphContext?> GetParagraphContextAsync(
            ProjectFolderId folderId, Guid chapterId, Guid paragraphId, int before, int after);

        /// <summary>
        /// Returns a batch attribution context for <paramref name="paragraphIds"/> (chapter order
        /// assumed): the leading contiguous run of those paragraphs plus up to <paramref name="before"/>
        /// preceding and <paramref name="after"/> following context paragraphs. A character paragraph
        /// that still needs attribution and is not in the request ends the run; ids beyond that point
        /// are returned as deferred. Returns null if the first paragraph is not found.
        /// </summary>
        Task<ParagraphBatchContext?> GetParagraphBatchContextAsync(
            ProjectFolderId folderId, Guid chapterId, IReadOnlyList<Guid> paragraphIds, int before, int after);

        /// <summary>
        /// The whole chapter as the chapter pass reads it: every paragraph with at least one speech
        /// item, in <c>Order</c>, each with its speech items as <see cref="ContextItem"/>s (speaker =
        /// the stamped name, <c>narrator</c> or <c>unknown</c>). Empty for an unknown chapter.
        /// </summary>
        Task<IReadOnlyList<ChapterParagraph>> GetChapterParagraphsForAttributionAsync(
            ProjectFolderId folderId, Guid chapterId);
    }

    /// <summary>
    /// The single "is this paragraph fully stamped?" probe, split out of <see cref="ICharacterReader"/>
    /// so the attribution queue processor — its only consumer — depends on one method rather than
    /// twelve.
    /// </summary>
    public interface IUnattributedItemCounter
    {
        /// <summary>
        /// Number of Character items in <paramref name="paragraphId"/> with no character stamped.
        /// The paragraph is attributed when this is 0; a partly attributed paragraph stays
        /// queue-eligible.
        /// </summary>
        Task<int> CountUnattributedCharacterItemsAsync(ProjectFolderId folderId, Guid paragraphId);
    }

    /// <summary>Characters, their aliases/voices/voice rules, and character-paragraph attribution queries.</summary>
    public interface ICharacterReader : IUnattributedItemCounter
    {
        Task<List<Character>> GetCharactersAsync(ProjectFolderId folderId);
        Task<List<Character>> GetCharactersWithAliasesAsync(ProjectFolderId folderId);
        Task<List<VoiceEntity>> GetCharacterVoicesAsync(ProjectFolderId folderId, Guid characterId);

        /// <summary>One voice by id, or null. The voice audio editor is routed by voice id alone.</summary>
        Task<VoiceEntity?> GetVoiceAsync(ProjectFolderId folderId, Guid voiceId);
        Task<Guid?> GetDefaultVoiceIdAsync(ProjectFolderId folderId, Guid characterId);
        Task<List<VoiceRuleRow>> GetCharacterVoiceRulesAsync(ProjectFolderId folderId, Guid characterId);
        Task<List<CharacterLine>> GetCharacterLinesAsync(ProjectFolderId folderId, Guid characterId);

        /// <summary>
        /// Every character as a cast-list row (narrator first, then by name): aliases, line count,
        /// and planned versus ready voices, in one query instead of a roster read plus a per-row
        /// count.
        /// </summary>
        Task<List<CharacterSummary>> GetCharacterSummariesAsync(ProjectFolderId folderId);

        Task<List<CharacterParagraphRef>> GetCharacterParagraphsAsync(
            ProjectFolderId folderId, BookNodeLevel level, Guid nodeId, bool unprocessedOnly = false);

        /// <summary>
        /// What an attribution run takes under a node: the Character paragraphs still holding
        /// an unattributed line, plus those holding a script line that waits for a cue
        /// (<see cref="WaitingCue"/>). The latter come back with <c>CuesOnly</c> set when none of their
        /// lines is unattributed.
        /// </summary>
        Task<List<CharacterParagraphRef>> GetUnprocessedParagraphsAsync(
            ProjectFolderId folderId, BookNodeLevel level, Guid nodeId);

        /// <summary>
        /// The paragraphs a <b>Delivery cue run</b> from <paramref name="scope"/> looks at, with their
        /// lines counted. One with neither a line it takes nor a line with no speaker is left out.
        /// </summary>
        Task<List<CueParagraphRef>> GetCueParagraphsAsync(
            ProjectFolderId folderId, CueRunScope scope, CancellationToken ct = default);

        /// <summary>How many of the book's lines wait for a delivery cue, for the status roll-up.</summary>
        Task<WaitingCueCounts> GetWaitingCueCountsAsync(ProjectFolderId folderId, CancellationToken ct = default);

        /// <summary>
        /// The Character paragraphs among <paramref name="paragraphIds"/>, with their ancestry. Ids
        /// that name no paragraph, or a paragraph with no dialog (all narration, a lone pause), are
        /// left out: a selection made by id is enqueued exactly like one made by node.
        /// </summary>
        Task<List<CharacterParagraphRef>> GetCharacterParagraphRefsAsync(
            ProjectFolderId folderId, IReadOnlyList<Guid> paragraphIds);

        // All volume/part/chapter node ids that contain at least one character paragraph.
        Task<HashSet<Guid>> GetNodesWithCharacterParagraphsAsync(ProjectFolderId folderId);

        /// <summary>
        /// What a bulk character assign over <paramref name="paragraphIds"/> would write. Deliberately
        /// character-agnostic: the confirm dialog states what will be written, never what changes, so
        /// items already pointing at the target still count. Answers for every listed paragraph, loaded
        /// or not — a selection can cover chapters that were never expanded.
        /// </summary>
        Task<BulkAssignPreview> GetBulkAssignPreviewAsync(
            ProjectFolderId folderId, IReadOnlyList<Guid> paragraphIds, CancellationToken ct = default);

        /// <summary>
        /// What a Release narration over the scope would write: the narration-only paragraphs it
        /// would release (for a Chapter or Part, only the speech-marked ones) and how many of their
        /// items have audio it would discard. Counted from the command's own selection
        /// (<c>NarrationRelease</c>), so the confirm matches the write. An unknown node is zeroes.
        /// </summary>
        Task<NarrationReleasePreview> GetNarrationReleasePreviewAsync(
            ProjectFolderId folderId, NarrationReleaseScope scope, Guid nodeId, CancellationToken ct = default);

        /// <summary>The cast figures behind the pipeline's Cast and Voices steps, in one read.</summary>
        Task<CastCounts> GetCastCountsAsync(ProjectFolderId folderId, CancellationToken ct = default);
    }

    /// <summary>
    /// <see cref="Characters"/> excludes the seed Narrator row. <see cref="CharactersWithLines"/>
    /// counts distinct speakers of speech items, narration included, with narration credited to the
    /// linked narrator when there is one (ADR-0004: they share one voice). <see cref="ReadyVoices"/>
    /// is how many of those speakers have at least one voice with audio.
    /// </summary>
    public sealed record CastCounts(int Characters, int CharactersWithLines, int ReadyVoices);

    /// <summary>
    /// The book's lines with a speaker other than the narrator, no delivery cue and never asked for
    /// one, and how many of those have a Script label.
    /// </summary>
    public sealed record WaitingCueCounts(int Lines, int ScriptLines);

    /// <summary>
    /// Where a <b>Delivery cue run</b> starts from. From a node or the whole book it takes the lines
    /// that wait for a cue (<see cref="WaitingCue"/>); from selected paragraphs, every line with a
    /// speaker. A protected cue and a narrator's line are never taken.
    /// </summary>
    public abstract record CueRunScope
    {
        private CueRunScope() { }

        public sealed record WholeBook : CueRunScope;

        public sealed record Node(BookNodeLevel Level, Guid NodeId) : CueRunScope;

        public sealed record Paragraphs(IReadOnlyList<Guid> Ids) : CueRunScope;
    }

    /// <summary>
    /// One paragraph as a Delivery cue run sees it: the <paramref name="Lines"/> it takes, how many of
    /// those have audio, and the lines with no speaker.
    /// </summary>
    public sealed record CueParagraphRef(
        Guid ParagraphId, Guid ChapterId, Guid PartId, Guid VolumeId, int Lines, int LinesWithAudio, int NoSpeaker);

    /// <summary>
    /// The two figures behind the bulk-assign confirm. The third the dialog wants — selected
    /// paragraphs with nothing to stamp — is arithmetic at the call site:
    /// <c>paragraphIds.Count - ParagraphsWithCharacterItems</c>.
    /// </summary>
    public sealed record BulkAssignPreview(int ParagraphsWithCharacterItems, int CharacterItems);

    /// <summary>
    /// The figures behind the Release narration confirm. <see cref="SpeechMarkers"/> names what a
    /// Chapter or Part release detected (count descending, then marker); empty for a Paragraph
    /// release and when nothing passes.
    /// </summary>
    public sealed record NarrationReleasePreview(
        int Paragraphs, int ItemsWithAudio, IReadOnlyList<SpeechMarkerCount> SpeechMarkers);

    /// <summary>A generated paragraph item offered as an audio sample: its text and who speaks it.</summary>
    public sealed record AudioSampleInfo(
        Guid ParagraphItemId,
        string Text,
        string? CharacterName);

    /// <summary>Audio-generation state: item refs, review rows, status seeds, and the assembly manifest.</summary>
    public interface IAudioItemReader
    {
        // Text + speaker for the given items. Ids without stored audio are skipped.
        Task<IReadOnlyList<AudioSampleInfo>> GetAudioSampleInfosAsync(
            ProjectFolderId folderId, IReadOnlyCollection<Guid> itemIds);

        // Returns non-Pause (spoken) ParagraphItems scoped to the given node, for audio selection.
        // When needsAudioOnly is true, filters to items missing a WAV and attribution-ready (Narration always; Character only when CharacterId != null, unless narratorOnlyMode is true in which case unattributed Character items are also included).
        // When voicedOnly is true, keeps only Voiced items (CONTEXT.md): a speaker to read them, by the same readiness rule, whether or not a WAV exists — what the web reader's whole-node audio selection holds.
        Task<List<AudioItemRef>> GetAudioItemRefsAsync(ProjectFolderId folderId, BookNodeLevel level, Guid nodeId, bool needsAudioOnly = false, bool narratorOnlyMode = false, bool voicedOnly = false);

        // Returns the given ParagraphItem IDs ordered by book position (Volume→Part→Chapter→Paragraph→Item order). Pause items and unknown ids drop out.
        Task<List<AudioItemRef>> GetOrderedAudioItemRefsAsync(ProjectFolderId folderId, IEnumerable<Guid> paragraphItemIds);

        // Returns per-node (Chapter/Part/Volume) counts of non-Pause ParagraphItems for audio selection roll-up.
        Task<IReadOnlyDictionary<Guid, int>> GetNodeAudioItemCountsAsync(ProjectFolderId folderId);

        // Returns all AudioReview rows for the folder in one query (rows are sparse). For service hydration.
        Task<List<(Guid ParagraphItemId, AudioReviewInfo Info)>> GetAudioReviewsAsync(ProjectFolderId folderId);

        // Returns one row per paragraph that has at least one non-Pause item, with per-paragraph stage counters and ancestry.
        Task<IReadOnlyList<ParagraphStatusSeedRow>> GetNodeStatusSeedAsync(ProjectFolderId folderId);

        /// <summary>
        /// Returns every ParagraphItem in the project in Position order (Volume→Part→Chapter→Paragraph→Item).
        /// Pause-kind entries have null AudioRelativePath regardless of any stored value.
        /// </summary>
        Task<IReadOnlyList<AssemblyManifestEntry>> GetAssemblyManifestAsync(ProjectFolderId folder, CancellationToken ct);
    }

    /// <summary>
    /// Composite of all read areas. Prefer the narrow interfaces
    /// (<see cref="IProjectCatalogReader"/>, <see cref="IBookContentReader"/>,
    /// <see cref="ICharacterReader"/>, <see cref="IAudioItemReader"/>) in new code;
    /// depend on this only when a consumer genuinely spans several areas.
    /// </summary>
    public interface IProjectReader : IProjectCatalogReader, IBookContentReader, ICharacterReader, IAudioItemReader
    {
    }
}
