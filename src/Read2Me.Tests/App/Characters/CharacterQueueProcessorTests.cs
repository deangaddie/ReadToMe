using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Read2Me.Core.Configuration;
using Read2Me.App.Characters;
using Read2Me.Core.Models;
using Read2Me.Data;
using Read2Me.Services;
using Read2Me.Services.Characters;
using Read2Me.Services.History;
using Read2Me.Services.Llm;
using Read2Me.Services.Mutations;
using Read2Me.Services.Queueing;
using Read2Me.Tests.Fakes;
using Read2Me.Tests.Infrastructure;
using Xunit;

namespace Read2Me.Tests.App.Characters
{
    /// <summary>
    /// Orchestration only: stream order, chunk/defer signals, the command's shape, and the failure
    /// fan-out. The queue is a <b>recorder</b>, so each test names the <see cref="Disposition"/> the
    /// processor decided rather than reading state back through the real queue — which cannot tell
    /// <c>RetryOnce</c> from <c>RetryAfter</c> at all.
    /// <para>
    /// Retry and settle <i>policy</i> is not here. It lives as a table in <c>QueueDispositionTests</c>
    /// (phase 1) and <c>CharacterDispositionTests</c> (translation + phase 2), with no fakes.
    /// </para>
    /// </summary>
    public class CharacterQueueProcessorTests : ProjectDbTestBase
    {
        private readonly RecordingQueue _queue;
        private readonly FakeAttributionRun _attribution;
        private readonly FakeResolver _resolver;
        private readonly FakeCharacterReader _reader;
        private readonly FakeNarratorCatalog _catalog;
        private readonly RecordingAttribution _commits;
        private readonly RecordingCues _cues = new();
        private readonly ServiceProvider _root;
        private readonly CharacterQueueProcessor _sut;
        private readonly QueuedParagraph _item;

        public CharacterQueueProcessorTests()
        {
            _queue = new RecordingQueue();
            _attribution = new FakeAttributionRun();
            _resolver = new FakeResolver();
            _reader = new FakeCharacterReader();
            _catalog = new FakeNarratorCatalog();
            _commits = new RecordingAttribution();

            // A real write side over a real (empty) project, with only this family's implementation
            // replaced: the queue commits through BookMutations exactly as it does in the app, while
            // the answers below keep naming items no Book has to contain.
            var services = new ServiceCollection();
            services.AddBookCommandHandlers();
            services.Configure<WorkspaceOptions>(o => o.FolderPath = TempDir);
            services.AddSingleton<IProjectDbContextFactory, ProjectDbContextProvider>();
            services.AddSingleton<IBookMutationImplementation<AttributeParagraphItemsMutation>>(_commits);
            services.AddSingleton<IBookMutationImplementation<WriteDeliveryCuesMutation>>(_cues);
            _root = services.BuildServiceProvider();

            _sut = new CharacterQueueProcessor(
                _queue,
                _attribution,
                _resolver,
                _reader,
                _catalog,
                _root.GetRequiredService<BookMutations>(),
                _root.GetRequiredService<HistoryStepScope>(),
                NullLogger<CharacterQueueProcessor>.Instance);

            _item = new QueuedParagraph(
                new ProjectFolderId(FolderName),
                Guid.NewGuid(),
                "Preview text",
                Guid.NewGuid(),
                Guid.NewGuid(),
                Guid.NewGuid());
        }

        public override async ValueTask DisposeAsync()
        {
            await _root.DisposeAsync();
            await base.DisposeAsync();
        }

        // ── Outcome builders ──────────────────────────────────────────────────
        //
        // An answer names the paragraph's existing items by index; the outcome also carries the
        // index→id map recorded at ask time, with null where the index is a narration item nothing
        // may stamp. These fixtures keep the two halves side by side, since the apply is exactly
        // their join.

        private static AttributedItem Says(int index, string speaker, string? voice = "") =>
            new(index, speaker, voice);

        /// <summary>Item ids for a paragraph of <paramref name="dialogCount"/> dialog items.</summary>
        private static IReadOnlyList<Guid?> DialogIds(int dialogCount = 1) =>
            [.. Enumerable.Range(0, dialogCount).Select(_ => (Guid?)Guid.NewGuid())];

        private static AttributionOutcome Answer(
            AttributionStatus status, string? reason, IReadOnlyList<Guid?> itemIds,
            params AttributedItem[] answered) =>
            new(status, new AttributionAnswer(answered, itemIds), reason);

        /// <summary>A fully attributed answer: the paragraph's one dialog item, for the named speaker.</summary>
        private static AttributionOutcome Resolved(string speaker = "Jim", string voice = "") =>
            Answer(AttributionStatus.Resolved, null, DialogIds(), Says(0, speaker, voice));

        /// <summary>The one attribution the command carried.</summary>
        private ItemAttribution SingleAttribution()
        {
            var cmd = Assert.Single(_commits.Applied);
            Assert.Equal(_item.ParagraphId, cmd.ParagraphId);
            return Assert.Single(cmd.Items);
        }

        /// <summary>The one disposition applied to <paramref name="item"/>.</summary>
        private T DispositionFor<T>(QueuedParagraph item) where T : Disposition =>
            Assert.IsType<T>(Assert.Single(_queue.Applied, a => a.Item.Equals(item)).D);

        // ── Apply ─────────────────────────────────────────────────────────────

        [Fact]
        public async Task Resolved_ResolvesSpeakers_StampsTheAnsweredItem_MarksComplete()
        {
            var charId = Guid.NewGuid();
            // A dialog item at index 0 and a narration item at index 1, both answered.
            var dialogId = Guid.NewGuid();
            _attribution.Outcome = Answer(AttributionStatus.Resolved, null, [dialogId, null],
                Says(0, "Jim", "Whisper"), Says(1, "narrator"));
            _resolver.ResolvedId = charId;

            await _sut.ProcessItemAsync(_item, CancellationToken.None);

            Assert.Equal("Jim", _resolver.Names.Single());

            // Only the dialog item is stamped: the narration index has no id behind it and is dropped.
            var attribution = SingleAttribution();
            Assert.Equal(dialogId, attribution.ItemId);
            Assert.Equal(charId, attribution.CharacterId);
            Assert.Equal("Whisper", attribution.VoiceInstructions);

            DispositionFor<Disposition.Complete>(_item);
        }

        [Fact]
        public async Task UnknownSpeaker_AppliesWithNullStamp_AndMarksUnfinished_WhenItemsStayUnattributed()
        {
            _attribution.Outcome = Answer(
                AttributionStatus.Unknown, "still unknown", DialogIds(), Says(0, "unknown"));
            _reader.Unattributed = 1;

            await _sut.ProcessItemAsync(_item, CancellationToken.None);

            // The answer still applies — an unknown speaker resolves to no character, never a new one.
            Assert.Empty(_resolver.Names);
            Assert.Null(SingleAttribution().CharacterId);

            Assert.Equal("still unknown", DispositionFor<Disposition.Unfinished>(_item).Reason);
        }

        [Fact]
        public async Task PartialAnswer_StampsTheNamedItems_AndStaysUnfinished()
        {
            var charId = Guid.NewGuid();
            _resolver.ResolvedId = charId;
            var ids = DialogIds(2);
            // Index 1 is a dialog item the answer never mentions: nothing to stamp for it at all.
            _attribution.Outcome = Answer(AttributionStatus.Unknown, null, ids, Says(0, "Jim"));
            _reader.Unattributed = 1;

            await _sut.ProcessItemAsync(_item, CancellationToken.None);

            var attribution = SingleAttribution();
            Assert.Equal(ids[0], attribution.ItemId);
            Assert.Equal(charId, attribution.CharacterId);

            DispositionFor<Disposition.Unfinished>(_item);
        }

        /// <summary>
        /// A partial outcome is saved without settling the paragraph; what follows settles it. So a
        /// cue that fails leaves the paragraph Failed with the speaker written.
        /// </summary>
        [Fact]
        public async Task PartialOutcome_IsApplied_AndTheNextOneSettlesTheParagraph()
        {
            var ids = DialogIds();
            _resolver.ResolvedId = Guid.NewGuid();
            _attribution.StreamResults.Enqueue((_item, new AttributionOutcome(AttributionStatus.Resolved,
                new AttributionAnswer([Says(0, "Jim")], ids, SpeakersOnly: true), null, IsPartial: true)));
            _attribution.StreamResults.Enqueue((_item, new AttributionOutcome(AttributionStatus.Failed, null, "no cue")));

            await _sut.ProcessItemAsync(_item, CancellationToken.None);

            Assert.Equal(_resolver.ResolvedId, SingleAttribution().CharacterId);
            Assert.Equal("no cue", DispositionFor<Disposition.Failed>(_item).Reason);
        }

        /// <summary>
        /// Once the speakers are saved, whatever goes wrong leaves only the cues to ask for: the
        /// paragraph goes back as its saved outcome carried it.
        /// </summary>
        [Fact]
        public async Task OnceTheSpeakersAreSaved_OnlyTheCuesRunAgain()
        {
            var saved = _item with { CuesLeft = new CuesLeft(new HashSet<Guid> { Guid.NewGuid() }, null, false) };
            _attribution.StreamThenThrow((saved, Resolved() with { IsPartial = true }), new ProjectRestoringException("restoring"));

            await _sut.ProcessItemAsync(_item, CancellationToken.None);

            DispositionFor<Disposition.RetryAfterRestore>(saved);
            Assert.Single(_queue.Applied);
        }

        /// <summary>A partial outcome refused by a Restore leaves the whole paragraph to run again after it.</summary>
        [Fact]
        public async Task PartialOutcomeRefusedWhileRestoring_RunsAgainAfterTheRestore()
        {
            _attribution.StreamResults.Enqueue((_item, Resolved() with { IsPartial = true }));
            _attribution.StreamResults.Enqueue((_item, Resolved()));
            Assert.Null(_root.GetRequiredService<ProjectActivity>().TryBeginRestore(_item.Folder));

            await _sut.ProcessItemAsync(_item, CancellationToken.None);

            DispositionFor<Disposition.RetryAfterRestore>(_item);
        }

        /// <summary>
        /// An index the ask never recorded an id for — the model invented it, or the paragraph has
        /// fewer items than it thinks — stamps nothing rather than landing on a neighbouring item.
        /// </summary>
        // ── a Delivery cue run ────────────────────────────────────────────────

        private static AttributionOutcome CueOutcome(ContextItem line, string? cue) =>
            new(AttributionStatus.Resolved,
                AttributionAnswer.ForCues(new Dictionary<int, string?> { [1] = cue },
                    [new ContextItem(Guid.NewGuid(), "She rose.", AttributionWire.Narration, AttributionWire.Narrator), line]),
                null);

        [Fact]
        public async Task CueRun_WritesTheCueWithTheLineAsAsked_AndCompletes_WhateverHasNoSpeaker()
        {
            var item = _item with { Ask = ParagraphAsk.WaitingCues };
            var jim = Guid.NewGuid();
            var line = new ContextItem(Guid.NewGuid(), "“Aye.”", AttributionWire.Dialog, "Jim", Cue: "dry", SpeakerId: jim);
            _attribution.Outcome = CueOutcome(line, "softly");
            _reader.Unattributed = 1;

            await _sut.ProcessItemAsync(item, CancellationToken.None);

            var written = Assert.Single(_cues.Applied);
            Assert.Equal(item.ParagraphId, written.ParagraphId);
            Assert.Equal(new CueAnswer(line.ItemId, "softly", "“Aye.”", jim, "dry"), Assert.Single(written.Answers));
            Assert.Empty(_commits.Applied);
            DispositionFor<Disposition.Complete>(item);
        }

        [Fact]
        public async Task CueRun_AnswerForAParagraphAttributionTookOver_IsNotSavedNorSettled()
        {
            var item = _item with { Ask = ParagraphAsk.WaitingCues };
            _attribution.Outcome = CueOutcome(
                new ContextItem(Guid.NewGuid(), "“Aye.”", AttributionWire.Dialog, "Jim", SpeakerId: Guid.NewGuid()), "softly");
            _queue.Superseded.Add(item.ParagraphId);

            await _sut.ProcessItemAsync(item, CancellationToken.None);

            Assert.Empty(_cues.Applied);
            Assert.Empty(_queue.Applied);
        }

        [Fact]
        public async Task IndexWithNoItemBehindIt_IsDropped()
        {
            var ids = DialogIds();
            _resolver.ResolvedId = Guid.NewGuid();
            _attribution.Outcome = Answer(AttributionStatus.Resolved, null, ids,
                Says(0, "Jim"), Says(7, "Livesey"), Says(-1, "Gray"));

            await _sut.ProcessItemAsync(_item, CancellationToken.None);

            Assert.Equal(ids[0], SingleAttribution().ItemId);
        }

        /// <summary>
        /// The wiring half of the post-apply check: the processor feeds the reader's count into
        /// <see cref="CharacterDisposition.DecideApplied"/>. What that count <em>means</em> is the
        /// phase-2 table in <c>CharacterDispositionTests</c>.
        /// </summary>
        [Fact]
        public async Task UnknownAnswer_ButEveryItemStamped_CompletesWithoutOutcome()
        {
            _attribution.Outcome = Answer(AttributionStatus.Unknown, null, DialogIds(), Says(0, "unknown"));
            _reader.Unattributed = 0;

            await _sut.ProcessItemAsync(_item, CancellationToken.None);

            DispositionFor<Disposition.Complete>(_item);
        }

        /// <summary>
        /// The orchestration half: an answer-less outcome never reaches the apply, and the processor
        /// stamps its own elapsed figure on the way past — phase 1 cannot know it, because one
        /// stopwatch spans a whole drained batch here rather than the store measuring per item.
        /// That it settles unfinished at all is the policy table's row in <c>QueueDispositionTests</c>.
        /// </summary>
        [Fact]
        public async Task EmptyParagraph_NoAnswer_MarksUnfinished_WithoutApplying()
        {
            _attribution.Outcome = new AttributionOutcome(AttributionStatus.Unknown, null, null);

            await _sut.ProcessItemAsync(_item, CancellationToken.None);

            Assert.Empty(_commits.Applied);
            Assert.NotNull(DispositionFor<Disposition.Unfinished>(_item).Elapsed);
        }

        [Fact]
        public async Task ItemLevelCancel_DoesNotMarkFailed()
        {
            _attribution.ThrowException = new OperationCanceledException();
            // Host token not cancelled, but item-level cancel happened inside Processor (simulated by
            // ThrowException). OperationCanceledException never becomes a WorkOutcome, so it never
            // reaches the decision at all.

            await _sut.ProcessItemAsync(_item, CancellationToken.None);

            Assert.Empty(_queue.Applied);
        }

        /// <summary>
        /// A new speaker whose create was cancelled: the resolver throws the cancellation as itself,
        /// so the paragraph is dropped as cancelled, not failed with a "neither created nor found".
        /// </summary>
        [Fact]
        public async Task CancelledSpeakerCreate_DoesNotMarkFailed()
        {
            _attribution.Outcome = Resolved("Silver");
            _resolver.Refusal = new OperationCanceledException("Cancelled before commit.");

            await _sut.ProcessItemAsync(_item, CancellationToken.None);

            Assert.Empty(_queue.Applied);
            Assert.Empty(_commits.Applied);
        }

        /// <summary>A contended create fails the paragraph with the contention's own reason.</summary>
        [Fact]
        public async Task ContendedSpeakerCreate_FailsWithTheContention()
        {
            _attribution.Outcome = Resolved("Silver");
            _resolver.Refusal = new InvalidOperationException("Another write is still in progress.");

            await _sut.ProcessItemAsync(_item, CancellationToken.None);

            Assert.Contains("still in progress", DispositionFor<Disposition.Failed>(_item).Reason);
            Assert.Empty(_commits.Applied);
        }

        // ── A Restore began under the answer ──────────────────────────────────

        /// <summary>
        /// The project began a Restore while the paragraph was being asked about: the stamps are
        /// refused, and the paragraph runs again after the Restore rather than failing.
        /// </summary>
        [Fact]
        public async Task StampsRefusedWhileRestoring_RunsAgainAfterTheRestore()
        {
            _attribution.Outcome = Resolved();
            Assert.Null(_root.GetRequiredService<ProjectActivity>().TryBeginRestore(_item.Folder));

            await _sut.ProcessItemAsync(_item, CancellationToken.None);

            DispositionFor<Disposition.RetryAfterRestore>(_item);
            Assert.Empty(_commits.Applied);
        }

        [Fact]
        public async Task SpeakerCreateRefusedWhileRestoring_RunsAgainAfterTheRestore()
        {
            _attribution.Outcome = Resolved("Silver");
            _resolver.Refusal = new ProjectRestoringException("Writing character 'Silver' failed: Project is restoring");

            await _sut.ProcessItemAsync(_item, CancellationToken.None);

            DispositionFor<Disposition.RetryAfterRestore>(_item);
            Assert.Empty(_commits.Applied);
        }

        // ── The narrator token on a dialog item ───────────────────────────────

        /// <summary>
        /// Linked, "narrator" is a wire alias of the linked character: it stamps that character, and
        /// never reaches the name resolver (which would create a Character called "narrator").
        /// </summary>
        [Fact]
        public async Task NarratorOnDialog_Linked_StampsTheLinkedCharacter()
        {
            var watson = Guid.NewGuid();
            _catalog.Narrator = new NarratorIdentity(watson, "Dr. Watson", true);
            _attribution.Outcome = Answer(AttributionStatus.Resolved, null, DialogIds(), Says(0, "narrator"));

            await _sut.ProcessItemAsync(_item, CancellationToken.None);

            Assert.Equal(watson, SingleAttribution().CharacterId);
            Assert.Empty(_resolver.Names);
        }

        /// <summary>
        /// Unlinked it stamps nobody. Stamping the seed Narrator row would credit a spoken line to
        /// someone by definition not in the scene, and leave the item looking attributed — invisible
        /// to the unattributed re-queue filter forever.
        /// </summary>
        [Fact]
        public async Task NarratorOnDialog_Unlinked_StampsNobody()
        {
            _attribution.Outcome = Answer(AttributionStatus.Resolved, null, DialogIds(), Says(0, "narrator"));
            _reader.Unattributed = 1;

            await _sut.ProcessItemAsync(_item, CancellationToken.None);

            Assert.Null(SingleAttribution().CharacterId);
            Assert.Empty(_resolver.Names);
            DispositionFor<Disposition.Unfinished>(_item);
        }

        /// <summary>Ordinary names are untouched by the link — they still resolve or are created.</summary>
        [Fact]
        public async Task OrdinaryName_ResolvesAsBefore_WhenLinked()
        {
            var charId = Guid.NewGuid();
            _catalog.Narrator = new NarratorIdentity(Guid.NewGuid(), "Dr. Watson", true);
            _resolver.ResolvedId = charId;
            _attribution.Outcome = Resolved("Jim");

            await _sut.ProcessItemAsync(_item, CancellationToken.None);

            Assert.Equal("Jim", _resolver.Names.Single());
            Assert.Equal(charId, SingleAttribution().CharacterId);
        }

        /// <summary>One read per folder per drained batch — never per item, never per paragraph.</summary>
        [Fact]
        public async Task NarratorLink_IsReadOncePerFolderPerDrainedBatch()
        {
            var chapterId = Guid.NewGuid();
            var items = new[] { MakeChapterItem(chapterId), MakeChapterItem(chapterId), MakeChapterItem(chapterId) };
            _queue.Enqueue(items);
            _resolver.ResolvedId = Guid.NewGuid();
            _attribution.Outcome = Answer(AttributionStatus.Resolved, null, DialogIds(2),
                Says(0, "Jim"), Says(1, "Livesey"));

            await _sut.ProcessItemAsync(items[0], CancellationToken.None);

            Assert.Equal(3, _commits.Applied.Count);
            Assert.Equal(1, _catalog.Reads);
        }

        // ── Batch processing ──────────────────────────────────────────────────

        private QueuedParagraph MakeChapterItem(Guid chapterId) =>
            new(_item.Folder, Guid.NewGuid(), "Preview", chapterId, Guid.NewGuid(), Guid.NewGuid());

        [Fact]
        public async Task DrainsWholeQueue_AppliesOutcomePerItem()
        {
            _attribution.Outcome = Resolved();
            _resolver.ResolvedId = Guid.NewGuid();

            var chapterId = Guid.NewGuid();
            var items = new[] { MakeChapterItem(chapterId), MakeChapterItem(chapterId), MakeChapterItem(chapterId) };
            _queue.Enqueue(items);

            await _sut.ProcessItemAsync(items[0], CancellationToken.None);

            foreach (var item in items)
                DispositionFor<Disposition.Complete>(item);
            Assert.Equal(3, _commits.Applied.Count);
        }

        [Fact]
        public async Task MultiChapterDrain_AppliesEachOutcome()
        {
            _resolver.ResolvedId = Guid.NewGuid();
            var a1 = MakeChapterItem(Guid.NewGuid());
            var b1 = MakeChapterItem(Guid.NewGuid());
            _queue.Enqueue([a1, b1]);

            _attribution.StreamResults.Enqueue((a1, Resolved()));
            _attribution.StreamResults.Enqueue((b1, new AttributionOutcome(AttributionStatus.Unknown, null, null)));

            await _sut.ProcessItemAsync(a1, CancellationToken.None);

            DispositionFor<Disposition.Complete>(a1);
            DispositionFor<Disposition.Unfinished>(b1);
        }

        [Fact]
        public async Task MixedStreamOutcomes_AppliedIndividually()
        {
            var chapterId = Guid.NewGuid();
            var items = new[] { MakeChapterItem(chapterId), MakeChapterItem(chapterId), MakeChapterItem(chapterId) };
            _queue.Enqueue(items);

            _resolver.ResolvedId = Guid.NewGuid();
            _attribution.StreamResults.Enqueue((items[0], Resolved()));
            _attribution.StreamResults.Enqueue((items[1], new AttributionOutcome(AttributionStatus.Unknown, null, null)));
            _attribution.StreamResults.Enqueue((items[2], new AttributionOutcome(AttributionStatus.Failed, null, "boom")));

            await _sut.ProcessItemAsync(items[0], CancellationToken.None);

            DispositionFor<Disposition.Complete>(items[0]);
            DispositionFor<Disposition.Unfinished>(items[1]);
            Assert.Equal("boom", DispositionFor<Disposition.Failed>(items[2]).Reason);
        }

        [Fact]
        public async Task Step0ResolvesApplyBeforeLaterStreamItems()
        {
            var chapterId = Guid.NewGuid();
            var early = MakeChapterItem(chapterId);
            var late = MakeChapterItem(chapterId);
            _queue.Enqueue([early, late]);

            _resolver.ResolvedId = Guid.NewGuid();
            // Stream yields the step-0 resolve first; by the time the second item streams, the first
            // must already be applied (chip flipped to done).
            _attribution.StreamResults.Enqueue((early, Resolved("Jim")));
            _attribution.StreamResults.Enqueue((late, Resolved("Livesey")));

            await _sut.ProcessItemAsync(early, CancellationToken.None);

            // Commands applied in stream order.
            Assert.Equal(2, _commits.Applied.Count);
            var cmd0 = _commits.Applied[0];
            Assert.Equal(early.ParagraphId, cmd0.ParagraphId);
        }

        [Fact]
        public async Task DrainedItems_NotMarkedProcessing_UntilTheirChunkStarts()
        {
            var chapterId = Guid.NewGuid();
            var worked = MakeChapterItem(chapterId);
            var untouched = MakeChapterItem(chapterId);
            _queue.Enqueue([worked, untouched]);

            _resolver.ResolvedId = Guid.NewGuid();
            // Only 'worked' is signalled + yielded; 'untouched' is drained but never streamed. It must
            // never be marked Processing — proof the whole drained queue is not flipped up front.
            _attribution.StreamResults.Enqueue((worked, Resolved()));

            await _sut.ProcessItemAsync(worked, CancellationToken.None);

            Assert.DoesNotContain(untouched, _queue.Processing);
            Assert.DoesNotContain(untouched, _queue.Applied.Select(a => a.Item));
            // The item that was actually worked was chunk-signalled before its outcome applied.
            Assert.Contains(worked, _queue.Processing);
        }

        [Fact]
        public async Task DeferredItem_ReturnsToQueued_WhileAwaitingEscalation()
        {
            var chapterId = Guid.NewGuid();
            var deferred = MakeChapterItem(chapterId);
            var decided = MakeChapterItem(chapterId);
            _queue.Enqueue([deferred, decided]);

            _resolver.ResolvedId = Guid.NewGuid();
            // 'deferred' goes in flight, is answered suspect, and is held back for a later chain step
            // without ever being yielded. It must not be left showing Processing.
            _attribution.DeferItems.Add(deferred);
            _attribution.StreamResults.Enqueue((decided, Resolved()));

            await _sut.ProcessItemAsync(deferred, CancellationToken.None);

            Assert.Contains(deferred, _queue.Deferred);
            Assert.Contains(deferred, _queue.Processing);
        }

        [Fact]
        public async Task DeferredItem_DecidedByLaterStep_CompletesNormally()
        {
            var item = MakeChapterItem(Guid.NewGuid());
            _queue.Enqueue([item]);

            _resolver.ResolvedId = Guid.NewGuid();
            // Held back by step 0, then resolved by a later escalation step: the deferral is transient
            // and must not block the terminal outcome.
            _attribution.DeferItems.Add(item);
            _attribution.StreamResults.Enqueue((item, Resolved()));

            await _sut.ProcessItemAsync(item, CancellationToken.None);

            DispositionFor<Disposition.Complete>(item);
        }

        [Fact]
        public async Task ProcessorThrows_MarksAllDrainedItemsFailed()
        {
            var chapterId = Guid.NewGuid();
            var items = new[] { MakeChapterItem(chapterId), MakeChapterItem(chapterId) };
            _queue.Enqueue(items);

            _attribution.ThrowException = new InvalidOperationException("boom");

            await _sut.ProcessItemAsync(items[0], CancellationToken.None);

            foreach (var item in items)
                Assert.Equal("boom", DispositionFor<Disposition.Failed>(item).Reason);
        }

        /// <summary>
        /// A write inside the chain itself (the Chapter style's character discovery) refused because
        /// the project is restoring: every drained paragraph runs again after the Restore.
        /// </summary>
        [Fact]
        public async Task ChainRefusedWhileRestoring_RunsTheDrainAgainAfterTheRestore()
        {
            var chapterId = Guid.NewGuid();
            var items = new[] { MakeChapterItem(chapterId), MakeChapterItem(chapterId) };
            _queue.Enqueue(items);

            _attribution.ThrowException = new ProjectRestoringException("Writing character 'Silver' failed: Project is restoring");

            await _sut.ProcessItemAsync(items[0], CancellationToken.None);

            foreach (var item in items)
                DispositionFor<Disposition.RetryAfterRestore>(item);
        }

        [Fact]
        public async Task UnexpectedThrowMidStream_FailsOnlyUndecidedItems()
        {
            var chapterId = Guid.NewGuid();
            var decided = MakeChapterItem(chapterId);
            var undecided = MakeChapterItem(chapterId);
            _queue.Enqueue([decided, undecided]);

            _resolver.ResolvedId = Guid.NewGuid();
            // First item decides, then the stream throws before the second — only the second fails.
            _attribution.StreamThenThrow((decided, Resolved()), new InvalidOperationException("boom"));

            await _sut.ProcessItemAsync(decided, CancellationToken.None);

            DispositionFor<Disposition.Complete>(decided);
            DispositionFor<Disposition.Failed>(undecided);
        }

        /// <summary>
        /// Records what the processor decided; reimplements nothing, so there is nothing to drift.
        /// Enqueued items are what <see cref="DrainAll"/> hands back, standing in for the channel.
        /// </summary>
        private sealed class RecordingQueue : ICharacterQueue
        {
            private readonly List<QueuedParagraph> _queued = [];

            public List<(QueuedParagraph Item, Disposition D)> Applied { get; } = [];
            public List<QueuedParagraph> Processing { get; } = [];
            public List<QueuedParagraph> Deferred { get; } = [];

            public CancellationToken ItemCancellationToken => CancellationToken.None;

            public ActivityRefusal? Enqueue(IEnumerable<QueuedParagraph> paragraphs) { _queued.AddRange(paragraphs); return null; }

            public IReadOnlyList<QueuedParagraph> DrainAll(QueuedParagraph first)
            {
                var all = new List<QueuedParagraph> { first };
                all.AddRange(_queued.Where(q => !q.Equals(first)));
                _queued.Clear();
                return all;
            }

            public HashSet<Guid> Superseded { get; } = [];

            public bool IsSuperseded(QueuedParagraph item) => Superseded.Contains(item.ParagraphId);

            public void MarkProcessing(QueuedParagraph item) => Processing.Add(item);

            public void MarkDeferred(QueuedParagraph item) => Deferred.Add(item);

            public void Apply(QueuedParagraph item, Disposition disposition) => Applied.Add((item, disposition));
        }

        private class FakeAttributionRun() : AttributionRun(null!, null!, null!, null!)
        {
            public AttributionOutcome? Outcome { get; set; }
            public Exception? ThrowException { get; set; }

            /// <summary>
            /// Scripted stream, in yield order; when empty, falls back to <see cref="Outcome"/> for
            /// every drained item in book order.
            /// </summary>
            public Queue<(QueuedParagraph Item, AttributionOutcome Outcome)> StreamResults { get; } = new();

            private (QueuedParagraph, AttributionOutcome)[]? _thenYield;
            private Exception? _midStreamThrow;

            /// <summary>Yields the given outcome, then throws mid-stream before any remaining items.</summary>
            public void StreamThenThrow((QueuedParagraph, AttributionOutcome) yielded, Exception ex)
            {
                _thenYield = [yielded];
                _midStreamThrow = ex;
            }

            /// <summary>Chunks the callback reported for each item, in order it was signalled.</summary>
            public List<IReadOnlyList<QueuedParagraph>> ChunksStarted { get; } = new();

            /// <summary>Items to signal as deferred (escalation-held) before the stream yields anything.</summary>
            public List<QueuedParagraph> DeferItems { get; } = new();

            public override async IAsyncEnumerable<(QueuedParagraph Item, AttributionOutcome Outcome)>
                RunAsync(IReadOnlyList<QueuedParagraph> queued,
                    AttributionQueueCallbacks? callbacks,
                    [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
            {
                if (ThrowException != null) throw ThrowException;

                // Chunk goes in flight, then the chain holds these back for a later step.
                foreach (var item in DeferItems)
                {
                    Signal(callbacks, item);
                    callbacks?.ItemDeferred?.Invoke(item);
                }

                if (_midStreamThrow != null)
                {
                    foreach (var pair in _thenYield!)
                    {
                        Signal(callbacks, pair.Item1);
                        yield return pair;
                    }
                    throw _midStreamThrow;
                }
                if (StreamResults.Count > 0)
                {
                    while (StreamResults.Count > 0)
                    {
                        var pair = StreamResults.Dequeue();
                        Signal(callbacks, pair.Item);
                        yield return pair;
                    }
                }
                else
                {
                    foreach (var item in queued)
                    {
                        Signal(callbacks, item);
                        yield return (item, Outcome!);
                    }
                }
                await Task.CompletedTask;
            }

            private void Signal(AttributionQueueCallbacks? callbacks, QueuedParagraph item)
            {
                IReadOnlyList<QueuedParagraph> chunk = [item];
                ChunksStarted.Add(chunk);
                callbacks?.ChunkStarted?.Invoke(chunk);
            }
        }

        private class FakeResolver() : CharacterResolver(null!, null!)
        {
            public Guid ResolvedId { get; set; }
            public List<string> Names { get; } = [];
            /// <summary>What a refused create throws, when set.</summary>
            public Exception? Refusal { get; set; }

            public override Task<Guid> ResolveOrCreateAsync(ProjectFolderId folder, string name, CancellationToken ct)
            {
                Names.Add(name);
                return Refusal is null ? Task.FromResult(ResolvedId) : Task.FromException<Guid>(Refusal);
            }
        }

        /// <summary>Serves the narrator link, and counts how often the processor asks for it.</summary>
        private sealed class FakeNarratorCatalog : IProjectCatalogReader
        {
            public NarratorIdentity Narrator { get; set; } = NarratorIdentity.Unlinked;
            public int Reads { get; private set; }

            public Task<NarratorIdentity> GetNarratorAsync(ProjectFolderId folderId, CancellationToken ct = default)
            {
                Reads++;
                return Task.FromResult(Narrator);
            }

            public IReadOnlyList<string> GetProjects() => [];
            public Task<IReadOnlyList<ProjectSummary>> GetProjectSummariesAsync() =>
                Task.FromResult<IReadOnlyList<ProjectSummary>>([]);
            public Task<Read2Me.Data.Entities.Project?> GetProjectAsync(ProjectFolderId folderId) =>
                Task.FromResult<Read2Me.Data.Entities.Project?>(null);
            public Task<IReadOnlyList<Read2Me.Data.Entities.StepCheckpoint>> GetStepCheckpointsAsync(
                ProjectFolderId folderId, CancellationToken ct = default) =>
                Task.FromResult<IReadOnlyList<Read2Me.Data.Entities.StepCheckpoint>>([]);
        }

        /// <summary>Stands in for the post-apply "is this paragraph fully stamped?" read.</summary>
        private sealed class FakeCharacterReader : IUnattributedItemCounter
        {
            public int Unattributed { get; set; }

            public Task<int> CountUnattributedCharacterItemsAsync(ProjectFolderId folderId, Guid paragraphId)
                => Task.FromResult(Unattributed);
        }

        /// <summary>As <see cref="RecordingAttribution"/>, for a cue run's answers (<c>ScriptLineMemoryTests</c>).</summary>
        private sealed class RecordingCues : IBookMutationImplementation<WriteDeliveryCuesMutation>
        {
            public List<WriteDeliveryCuesMutation> Applied { get; } = [];

            public Task<BookMutationEffects> ApplyAsync(
                WriteDeliveryCuesMutation mutation, ProjectDbContext db, CancellationToken ct)
            {
                Applied.Add(mutation);
                return Task.FromResult(new BookMutationEffects
                {
                    Scope = BookMutationScope.Exact,
                    Facets = BookFacets.Attribution,
                    ParagraphIds = [mutation.ParagraphId],
                });
            }
        }

        /// <summary>
        /// Stands in for the attribution mutation's implementation, so these orchestration tests
        /// keep their fabricated ids and still commit through the real <see cref="BookMutations"/> —
        /// which is what the queue actually does (ADR 0007). What the real implementation stamps,
        /// and what it reports, is asserted in <c>SpeakerAttributionMutationTests</c>.
        /// </summary>
        private sealed class RecordingAttribution : IBookMutationImplementation<AttributeParagraphItemsMutation>
        {
            public List<AttributeParagraphItemsMutation> Applied { get; } = [];

            public Task<BookMutationEffects> ApplyAsync(
                AttributeParagraphItemsMutation mutation, ProjectDbContext db, CancellationToken ct)
            {
                Applied.Add(mutation);
                return Task.FromResult(new BookMutationEffects
                {
                    Scope = BookMutationScope.Exact,
                    Facets = BookFacets.Attribution,
                    ParagraphIds = [mutation.ParagraphId],
                });
            }
        }
    }
}
