using FractionalIndexing;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Read2Me.Core.Configuration;
using Read2Me.Core.Models;
using Read2Me.Data;
using Read2Me.Data.Entities;
using Read2Me.Data.Enums;
using Read2Me.Services;
using Read2Me.Services.IO;
using Read2Me.Tests.Infrastructure;
using Xunit;

namespace Read2Me.Tests.Services
{
    public class ProjectReaderTests : ProjectDbTestBase
    {
        private readonly ProjectReader _reader;
        private readonly ProjectFolderId _folder;

        public ProjectReaderTests()
        {
            var fs = new FileSystemService(Options.Create(new WorkspaceOptions { FolderPath = TempDir }));
            var session = new ProjectDbSession(fs, new ProjectDbContextProvider(), NullLogger<ProjectDbSession>.Instance);
            _reader = new ProjectReader(session, NullLogger<ProjectReader>.Instance);
            _folder = new ProjectFolderId(FolderName);
        }

        private static string Key(string? prev = null, string? next = null) =>
            OrderKeyGenerator.GenerateKeyBetween(prev, next);

        // Seeds a chapter with N character-type paragraphs, each with a single item containing the given texts.
        // Returns (chapterId, paragraphIds[]).
        private async Task<(Guid ChapterId, Guid[] ParagraphIds)> SeedChapterAsync(params string[] paragraphTexts)
        {
            var b = new BookHierarchyBuilder(OpenDbAsync);
            var paraNames = paragraphTexts.Select((_, i) => $"para{i}").ToArray();
            var itemNames = paragraphTexts.Select((_, i) => $"item{i}").ToArray();

            var builder = b.AddVolume("vol", v => v.AddChapter("ch", c =>
            {
                for (int i = 0; i < paragraphTexts.Length; i++)
                {
                    var pname = paraNames[i];
                    var iname = itemNames[i];
                    var text = paragraphTexts[i];
                    c.AddParagraph(pname, p => p.AddRawItem(iname, ParagraphItemType.Speech, text));
                }
            }));
            await builder.BuildAsync();

            return (b.ChapterId("ch"), paraNames.Select(n => b.ParagraphId(n)).ToArray());
        }

        [Fact]
        public async Task CountUnattributedCharacterItems_CountsOnlyUnstampedCharacterItems()
        {
            var alice = new Character { Id = Guid.NewGuid(), Name = "Alice" };
            var b = new BookHierarchyBuilder(OpenDbAsync).WithCharacter("alice", alice);
            var builder = b.AddVolume("vol", v => v.AddChapter("ch", c => c.AddParagraph("p", p =>
            {
                p.AddRawItem("stamped", ParagraphItemType.Speech, "\"Hi,\"", alice.Id);
                p.AddRawItem("unstamped", ParagraphItemType.Speech, "\"Who's there?\"", null);
                // Narration is stamped with the narrator and never counts as unattributed.
                p.AddNarration("narration", "she said.");
            })));
            await builder.BuildAsync();

            var count = await _reader.CountUnattributedCharacterItemsAsync(_folder, b.ParagraphId("p"));

            Assert.Equal(1, count);
        }

        [Fact]
        public async Task CharacterParagraphs_DeriveFromTheSpeaker_NotTheItemType()
        {
            // "Character paragraph" is now "has at least one non-narrator speech item" (ADR-0006):
            // an all-narration paragraph is not one, a paragraph with a single unattributed dialog
            // item is, and a narration item the user gave to a character makes its paragraph one.
            var alice = new Character { Id = Guid.NewGuid(), Name = "Alice" };
            var b = new BookHierarchyBuilder(OpenDbAsync).WithCharacter("alice", alice);
            await b.AddVolume("vol", v => v.AddChapter("ch", c => c
                .AddParagraph("allNarration", p => p
                    .AddNarration("n1", "He walked on.")
                    .AddNarration("n2", "The room was cold."))
                .AddParagraph("onlyUnattributed", p => p
                    .AddRawItem("u1", ParagraphItemType.Speech, "\"Who's there?\""))
                .AddParagraph("userFlipped", p => p
                    .AddRawItem("f1", ParagraphItemType.Speech, "\"Quietly,\"", alice.Id))
                .AddParagraph("allPause", p => p.AddPause("pause"))))
                .BuildAsync();

            var refs = await _reader.GetCharacterParagraphsAsync(_folder, BookNodeLevel.Chapter, b.ChapterId("ch"));

            Assert.Equal(
                new HashSet<Guid> { b.ParagraphId("onlyUnattributed"), b.ParagraphId("userFlipped") },
                refs.Select(r => r.ParagraphId).ToHashSet());
            // Only the unattributed one is outstanding work.
            var unprocessed = await _reader.GetCharacterParagraphsAsync(
                _folder, BookNodeLevel.Chapter, b.ChapterId("ch"), unprocessedOnly: true);
            Assert.Equal(b.ParagraphId("onlyUnattributed"), Assert.Single(unprocessed).ParagraphId);
        }

        [Fact]
        public async Task CharacterParagraphRefs_KeepOnlyTheDialogBearingIds_WithTheirAncestry()
        {
            // The web selection (Angular ticket 12) enqueues by paragraph id, so the refs the queue
            // needs are looked up from ids rather than from a node: unknown ids and paragraphs with no
            // dialog (all narration, a lone pause) drop out, the rest carry their ancestry.
            var alice = new Character { Id = Guid.NewGuid(), Name = "Alice" };
            var b = new BookHierarchyBuilder(OpenDbAsync).WithCharacter("alice", alice);
            await b.AddVolume("vol", v => v.AddPart("pt", pt => pt.AddChapter("ch", c => c
                .AddParagraph("narration", p => p.AddNarration("n1", "He walked on."))
                .AddParagraph("dialog", p => p.AddRawItem("u1", ParagraphItemType.Speech, "\"Who's there?\""))
                .AddParagraph("stamped", p => p.AddRawItem("f1", ParagraphItemType.Speech, "\"Me,\"", alice.Id))
                .AddParagraph("pause", p => p.AddPause("pause")))))
                .BuildAsync();

            var refs = await _reader.GetCharacterParagraphRefsAsync(_folder,
                [b.ParagraphId("narration"), b.ParagraphId("dialog"), b.ParagraphId("stamped"),
                 b.ParagraphId("pause"), Guid.NewGuid()]);

            Assert.Equal(
                new HashSet<Guid> { b.ParagraphId("dialog"), b.ParagraphId("stamped") },
                refs.Select(r => r.ParagraphId).ToHashSet());
            var dialog = refs.Single(r => r.ParagraphId == b.ParagraphId("dialog"));
            Assert.Equal((b.ChapterId("ch"), b.PartId("pt"), b.VolumeId("vol")),
                (dialog.ChapterId, dialog.PartId, dialog.VolumeId));

            Assert.Empty(await _reader.GetCharacterParagraphRefsAsync(_folder, []));
        }

        [Fact]
        public async Task CountUnattributedCharacterItems_FullyStampedParagraph_IsZero()
        {
            var alice = new Character { Id = Guid.NewGuid(), Name = "Alice" };
            var b = new BookHierarchyBuilder(OpenDbAsync).WithCharacter("alice", alice);
            var builder = b.AddVolume("vol", v => v.AddChapter("ch", c => c.AddParagraph("p", p =>
                p.AddRawItem("stamped", ParagraphItemType.Speech, "\"Hi,\"", alice.Id))));
            await builder.BuildAsync();

            Assert.Equal(0, await _reader.CountUnattributedCharacterItemsAsync(_folder, b.ParagraphId("p")));
        }

        [Fact]
        public async Task GetParagraphContext_ReturnsQueryText()
        {
            var (chId, ids) = await SeedChapterAsync("A", "B", "C");
            var ctx = await _reader.GetParagraphContextAsync(_folder, chId, ids[1], 4, 0);
            Assert.NotNull(ctx);
            Assert.Equal("B", ctx.Query.Text);
        }

        [Fact]
        public async Task GetParagraphContext_ReturnsPrecedingParagraphs_InBookOrder()
        {
            var (chId, ids) = await SeedChapterAsync("P1", "P2", "P3", "Q", "F1");
            var ctx = await _reader.GetParagraphContextAsync(_folder, chId, ids[3], 4, 0);
            Assert.NotNull(ctx);
            Assert.Equal(["P1", "P2", "P3"], ctx.Preceding.Select(p => p.Text).ToArray());
            Assert.Empty(ctx.Following);
        }

        [Fact]
        public async Task GetParagraphContext_ClampsAtChapterStart()
        {
            var (chId, ids) = await SeedChapterAsync("A", "B", "Q");
            var ctx = await _reader.GetParagraphContextAsync(_folder, chId, ids[2], 10, 0);
            Assert.NotNull(ctx);
            Assert.Equal(["A", "B"], ctx.Preceding.Select(p => p.Text).ToArray());
        }

        [Fact]
        public async Task GetParagraphContext_DefaultAfterIsZero_NoFollowing()
        {
            var (chId, ids) = await SeedChapterAsync("A", "Q", "B", "C");
            var ctx = await _reader.GetParagraphContextAsync(_folder, chId, ids[1], 4, 0);
            Assert.NotNull(ctx);
            Assert.Empty(ctx.Following);
        }

        [Fact]
        public async Task GetParagraphContext_WithFollowing_ReturnsCorrect()
        {
            var (chId, ids) = await SeedChapterAsync("A", "Q", "B", "C", "D");
            var ctx = await _reader.GetParagraphContextAsync(_folder, chId, ids[1], 0, 2);
            Assert.NotNull(ctx);
            Assert.Empty(ctx.Preceding);
            Assert.Equal(["B", "C"], ctx.Following.Select(p => p.Text).ToArray());
        }

        [Fact]
        public async Task GetParagraphContext_UnknownParagraphId_ReturnsNull()
        {
            var (chId, _) = await SeedChapterAsync("A");
            var ctx = await _reader.GetParagraphContextAsync(_folder, chId, Guid.NewGuid(), 4, 0);
            Assert.Null(ctx);
        }

        [Fact]
        public async Task GetParagraphContext_FirstParagraph_HasNoPreceding()
        {
            var (chId, ids) = await SeedChapterAsync("First", "Second");
            var ctx = await _reader.GetParagraphContextAsync(_folder, chId, ids[0], 4, 0);
            Assert.NotNull(ctx);
            Assert.Equal("First", ctx.Query.Text);
            Assert.Empty(ctx.Preceding);
        }

        [Fact]
        public async Task GetParagraphContext_ExcludesPauseParagraphsFromContext()
        {
            var b = new BookHierarchyBuilder(OpenDbAsync);
            await b.AddVolume("vol", v => v.AddChapter("ch", c => c
                .AddParagraph("para_p1", p => p.AddRawItem("i_p1", ParagraphItemType.Speech, "P1"))
                .AddParagraph("para_pause1", p => p.AddPause("pause1", ParagraphItemType.ParagraphPause))
                .AddParagraph("para_query", p => p.AddRawItem("i_query", ParagraphItemType.Speech, "P2"))
                .AddParagraph("para_pause2", p => p.AddPause("pause2", ParagraphItemType.ChapterPause))
                .AddParagraph("para_p3", p => p.AddNarration("i_p3", "P3"))))
                .BuildAsync();

            var ctx = await _reader.GetParagraphContextAsync(_folder, b.ChapterId("ch"), b.ParagraphId("para_query"), 4, 2);
            Assert.NotNull(ctx);
            Assert.Equal("P2", ctx.Query.Text);
            Assert.Equal(["P1"], ctx.Preceding.Select(p => p.Text).ToArray());
            Assert.Equal(["P3"], ctx.Following.Select(p => p.Text).ToArray());
        }

        // ── GetChapterParagraphsForAttributionAsync ───────────────────────────

        [Fact]
        public async Task GetChapterParagraphsForAttribution_ReturnsSpeechParagraphsInOrderWithWireItems()
        {
            var alice = new Character { Id = Guid.NewGuid(), Name = "Alice" };
            var b = new BookHierarchyBuilder(OpenDbAsync).WithCharacter("alice", alice);
            await b.AddVolume("vol", v => v.AddChapter("ch", c => c
                .AddParagraph("p0", p => p
                    .AddNarration("n0", "Night fell.")
                    .AddRawItem("d0", ParagraphItemType.Speech, "“Who?”"))
                .AddParagraph("pause", p => p.AddPause("x", ParagraphItemType.ParagraphPause))
                .AddParagraph("p1", p => p.AddCharacterLine("d1", "“Me.”", speaker: "alice"))))
                .BuildAsync();

            var chapter = await _reader.GetChapterParagraphsForAttributionAsync(_folder, b.ChapterId("ch"));

            Assert.Equal([b.ParagraphId("p0"), b.ParagraphId("p1")], chapter.Select(p => p.ParagraphId));
            Assert.Equal(
                [
                    new ContextItem(b.ItemId("n0"), "Night fell.", "narration", "narrator", SpeakerId: ProjectDbContext.NarratorId),
                    new ContextItem(b.ItemId("d0"), "“Who?”", "dialog", "unknown"),
                ],
                chapter[0].Items);
            Assert.Equal([new ContextItem(b.ItemId("d1"), "“Me.”", "dialog", "Alice", SpeakerId: alice.Id)], chapter[1].Items);
        }

        [Fact]
        public async Task GetChapterParagraphsForAttribution_CarriesTheScriptLabelAndTheProtection()
        {
            var court = new Character { Id = Guid.NewGuid(), Name = "The Court" };
            var b = new BookHierarchyBuilder(OpenDbAsync).WithCharacter("court", court);
            await b.AddVolume("vol", v => v.AddChapter("ch", c => c
                .AddParagraph("p0", p => p.AddCharacterLine("d0", "Proceed.", speaker: "court"))
                .AddParagraph("p1", p => p.AddRawItem("d1", ParagraphItemType.Speech, "Your name?"))))
                .BuildAsync();
            await using (var db = await OpenDbAsync())
            {
                var named = (await db.ParagraphItems.FindAsync([b.ItemId("d0")], TestContext.Current.CancellationToken))!;
                (named.ScriptLabel, named.SpeakerProtected, named.VoiceInstructions, named.CueProtected) = ("THE COURT.", true, "gravely", true);
                var asked = (await db.ParagraphItems.FindAsync([b.ItemId("d1")], TestContext.Current.CancellationToken))!;
                (asked.ScriptLabel, asked.CueAsked) = ("Q.", true);
                await db.SaveChangesAsync(TestContext.Current.CancellationToken);
            }

            var chapter = await _reader.GetChapterParagraphsForAttributionAsync(_folder, b.ChapterId("ch"));

            Assert.Equal(
                [
                    new ContextItem(b.ItemId("d0"), "Proceed.", "dialog", "The Court", "THE COURT.", SpeakerProtected: true, Cue: "gravely", CueProtected: true, SpeakerId: court.Id),
                    new ContextItem(b.ItemId("d1"), "Your name?", "dialog", "unknown", "Q.", CueAsked: true),
                ],
                chapter.SelectMany(p => p.Items));
        }

        /// <summary>
        /// An attribution run over a node takes unattributed lines, plus script lines never asked for a cue; and
        /// the status counts tell the two kinds of waiting line apart.
        /// </summary>
        [Fact]
        public async Task UnprocessedParagraphs_TakeWaitingScriptLines_AndTheCountsSplitThem()
        {
            var b = new BookHierarchyBuilder(OpenDbAsync)
                .WithCharacter("ada", new Character { Id = Guid.NewGuid(), Name = "Ada" });
            await b.AddVolume("vol", v => v.AddChapter("ch", c => c
                .AddParagraph("waiting", p => p.AddNarration("n", "[Rising.]").AddCharacterLine("i-waiting", "Yes.", speaker: "ada"))
                .AddParagraph("plain", p => p.AddCharacterLine("i-plain", "No.", speaker: "ada"))
                .AddParagraph("cued", p => p.AddCharacterLine("i-cued", "Never.", speaker: "ada"))
                .AddParagraph("unlabelled", p => p.AddCharacterLine("i-unlabelled", "“Oh.”", speaker: "ada"))
                .AddParagraph("nobody", p => p.AddRawItem("i-nobody", ParagraphItemType.Speech, "Who?"))
                .AddParagraph("both", p => p.AddCharacterLine("i-both", "Me.", speaker: "ada").AddRawItem("i-both2", ParagraphItemType.Speech, "Who?"))
                .AddParagraph("narrator", p => p.AddNarration("i-narrator", "Hm."))))
                .BuildAsync();
            await using (var db = await OpenDbAsync())
            {
                foreach (var name in new[] { "i-waiting", "i-plain", "i-cued", "i-both", "i-narrator" })
                    (await db.ParagraphItems.FindAsync([b.ItemId(name)], TestContext.Current.CancellationToken))!.ScriptLabel = "ADA.";
                (await db.ParagraphItems.FindAsync([b.ItemId("i-plain")], TestContext.Current.CancellationToken))!.CueAsked = true;
                (await db.ParagraphItems.FindAsync([b.ItemId("i-cued")], TestContext.Current.CancellationToken))!.VoiceInstructions = "dry";
                await db.SaveChangesAsync(TestContext.Current.CancellationToken);
            }

            foreach (var (level, id) in new[] { (BookNodeLevel.Chapter, b.ChapterId("ch")), (BookNodeLevel.Volume, b.VolumeId("vol")) })
            {
                var taken = await _reader.GetUnprocessedParagraphsAsync(_folder, level, id);
                Assert.Equal(
                    new HashSet<(Guid, bool)> { (b.ParagraphId("waiting"), true), (b.ParagraphId("nobody"), false), (b.ParagraphId("both"), false) },
                    taken.Select(r => (r.ParagraphId, r.CuesOnly)).ToHashSet());
                Assert.Equal(3, taken.Count);
            }

            Assert.Equal(new WaitingCueCounts(Lines: 3, ScriptLines: 2), await _reader.GetWaitingCueCountsAsync(_folder, TestContext.Current.CancellationToken));

            // In a book with no Script labels it takes what it always took.
            await using (var db = await OpenDbAsync())
            {
                foreach (var item in db.ParagraphItems) item.ScriptLabel = null;
                await db.SaveChangesAsync(TestContext.Current.CancellationToken);
            }
            Assert.Equal(
                (await _reader.GetCharacterParagraphsAsync(_folder, BookNodeLevel.Chapter, b.ChapterId("ch"), unprocessedOnly: true)).ToHashSet(),
                (await _reader.GetUnprocessedParagraphsAsync(_folder, BookNodeLevel.Chapter, b.ChapterId("ch"))).ToHashSet());
        }

        /// <summary>
        /// A Delivery cue run (#694): from a node, the lines with a speaker, no cue and never asked;
        /// from a selection, every line with a speaker. Neither takes a protected cue, a narrator's
        /// line (a linked character's narration included) or a line with no speaker.
        /// </summary>
        [Fact]
        public async Task CueParagraphs_TakeWaitingLinesFromANode_AndEveryLineWithASpeakerFromASelection()
        {
            var ada = new Character { Id = Guid.NewGuid(), Name = "Ada" };
            // Ada narrates the book: its narration is hers, and still the narrator's.
            var b = new BookHierarchyBuilder(OpenDbAsync).WithCharacter("ada", ada).WithNarratorLink(ada.Id);
            await b.AddVolume("vol", v => v
                .AddChapter("ch", c => c
                    .AddParagraph("waiting", p => p.AddNarration("n", "She rose.").AddCharacterLine("i-waiting", "“Yes.”", speaker: "ada"))
                    .AddParagraph("plain", p => p.AddCharacterLine("i-plain", "“No.”", speaker: "ada"))
                    .AddParagraph("cued", p => p.AddCharacterLine("i-cued", "“Never.”", speaker: "ada"))
                    .AddParagraph("protected", p => p.AddCharacterLine("i-protected", "“Oh.”", speaker: "ada"))
                    .AddParagraph("nobody", p => p.AddRawItem("i-nobody", ParagraphItemType.Speech, "“Who?”"))
                    .AddParagraph("both", p => p.AddCharacterLine("i-both", "“Me.”", speaker: "ada").AddRawItem("i-both2", ParagraphItemType.Speech, "“Who?”"))
                    .AddParagraph("narrator", p => p.AddNarration("i-narrator", "Hm."))
                    .AddParagraph("pause", p => p.AddPause("x", ParagraphItemType.ParagraphPause)))
                .AddChapter("next", c => c
                    .AddParagraph("later", p => p.AddCharacterLine("i-later", "“Later.”", speaker: "ada"))))
                .BuildAsync();
            await using (var db = await OpenDbAsync())
            {
                async Task SetAsync(string name, Action<ParagraphItem> set) =>
                    set((await db.ParagraphItems.FindAsync([b.ItemId(name)], TestContext.Current.CancellationToken))!);
                await SetAsync("i-plain", i => i.CueAsked = true);
                await SetAsync("i-cued", i => (i.VoiceInstructions, i.AudioFileName) = ("dry", "cued.wav"));
                await SetAsync("i-protected", i => (i.VoiceInstructions, i.CueProtected) = ("dry", true));
                await SetAsync("i-waiting", i => i.AudioFileName = "waiting.wav");
                await SetAsync("n", i => i.AudioFileName = "n.wav");
                await db.SaveChangesAsync(TestContext.Current.CancellationToken);
            }

            // paragraph: lines taken, how many have audio, lines with no speaker
            Dictionary<Guid, (int, int, int)> chapter = new()
            {
                [b.ParagraphId("waiting")] = (1, 1, 0),
                [b.ParagraphId("nobody")] = (0, 0, 1),
                [b.ParagraphId("both")] = (1, 0, 1),
            };
            Dictionary<Guid, (int, int, int)> book = new(chapter) { [b.ParagraphId("later")] = (1, 0, 0) };
            Assert.Equal(chapter, await TakenAsync(new CueRunScope.Node(BookNodeLevel.Chapter, b.ChapterId("ch"))));
            Assert.Equal(book, await TakenAsync(new CueRunScope.Node(BookNodeLevel.Volume, b.VolumeId("vol"))));
            Assert.Equal(book, await TakenAsync(new CueRunScope.WholeBook()));

            var names = new[] { "waiting", "plain", "cued", "protected", "nobody", "both", "narrator", "pause" };
            Assert.Equal(
                new Dictionary<Guid, (int, int, int)>(chapter)
                {
                    [b.ParagraphId("plain")] = (1, 0, 0),
                    [b.ParagraphId("cued")] = (1, 1, 0),
                },
                await TakenAsync(new CueRunScope.Paragraphs([.. names.Select(b.ParagraphId), Guid.NewGuid()])));

            async Task<Dictionary<Guid, (int, int, int)>> TakenAsync(CueRunScope scope) =>
                (await _reader.GetCueParagraphsAsync(_folder, scope, TestContext.Current.CancellationToken))
                    .ToDictionary(p => p.ParagraphId, p => (p.Lines, p.LinesWithAudio, p.NoSpeaker));
        }

        // ── GetParagraphBatchContextAsync ─────────────────────────────────────

        [Fact]
        public async Task GetParagraphBatchContext_ContiguousRun_IncludesAllTargetsIndexedInOrder()
        {
            var (chId, ids) = await SeedChapterAsync("A", "B", "C", "D", "E");
            var ctx = await _reader.GetParagraphBatchContextAsync(_folder, chId, [ids[1], ids[2], ids[3]], 1, 1);

            Assert.NotNull(ctx);
            Assert.Equal([ids[1], ids[2], ids[3]], ctx.IncludedIds);
            Assert.Empty(ctx.DeferredIds);
            Assert.Equal(["A", "B", "C", "D", "E"], ctx.Entries.Select(e => e.Text).ToArray());
            Assert.Equal([null, 0, 1, 2, null], ctx.Entries.Select(e => e.TargetIndex).ToArray());
        }

        [Fact]
        public async Task GetParagraphBatchContext_UnassignedCharacterParagraphGap_DefersRemainder()
        {
            var (chId, ids) = await SeedChapterAsync("A", "B", "C", "D");
            // Request B and D; unassigned character paragraph C sits between them and is not requested.
            var ctx = await _reader.GetParagraphBatchContextAsync(_folder, chId, [ids[1], ids[3]], 0, 0);

            Assert.NotNull(ctx);
            Assert.Equal([ids[1]], ctx.IncludedIds);
            Assert.Equal([ids[3]], ctx.DeferredIds);
            Assert.Equal(["B"], ctx.Entries.Select(e => e.Text).ToArray());
        }

        [Fact]
        public async Task GetParagraphBatchContext_AttributedCharacterParagraphBetween_DoesNotBreakRun()
        {
            var alice = new Character { Id = Guid.NewGuid(), Name = "Alice" };
            var b = new BookHierarchyBuilder(OpenDbAsync);
            b.WithCharacter("alice", alice);
            await b.AddVolume("vol", v => v.AddChapter("ch", c => c
                .AddParagraph("p0", p => p.AddRawItem("i0", ParagraphItemType.Speech, "Q1"))
                .AddParagraph("p1", p => p.AddCharacterLine("i1", "Known line", speaker: "alice"))
                .AddParagraph("p2", p => p.AddRawItem("i2", ParagraphItemType.Speech, "Q2"))))
                .BuildAsync();

            var ctx = await _reader.GetParagraphBatchContextAsync(
                _folder, b.ChapterId("ch"), [b.ParagraphId("p0"), b.ParagraphId("p2")], 0, 0);

            Assert.NotNull(ctx);
            Assert.Equal([b.ParagraphId("p0"), b.ParagraphId("p2")], ctx.IncludedIds);
            Assert.Empty(ctx.DeferredIds);
            Assert.Equal(["Q1", "Known line", "Q2"], ctx.Entries.Select(e => e.Text).ToArray());
            Assert.Equal([0, null, 1], ctx.Entries.Select(e => e.TargetIndex).ToArray());
            var item = Assert.Single(ctx.Entries[1].Items);
            Assert.Equal(new ContextItem(b.ItemId("i1"), "Known line", "dialog", "Alice", SpeakerId: alice.Id), item);
        }

        [Fact]
        public async Task GetParagraphBatchContext_NarrationBetween_DoesNotBreakRun()
        {
            var b = new BookHierarchyBuilder(OpenDbAsync);
            await b.AddVolume("vol", v => v.AddChapter("ch", c => c
                .AddParagraph("p0", p => p.AddRawItem("i0", ParagraphItemType.Speech, "Q1"))
                .AddParagraph("p1", p => p.AddNarration("i1", "Narration"))
                .AddParagraph("p2", p => p.AddRawItem("i2", ParagraphItemType.Speech, "Q2"))))
                .BuildAsync();

            var ctx = await _reader.GetParagraphBatchContextAsync(
                _folder, b.ChapterId("ch"), [b.ParagraphId("p0"), b.ParagraphId("p2")], 0, 0);

            Assert.NotNull(ctx);
            Assert.Equal([b.ParagraphId("p0"), b.ParagraphId("p2")], ctx.IncludedIds);
            Assert.Equal([0, null, 1], ctx.Entries.Select(e => e.TargetIndex).ToArray());
            var item = Assert.Single(ctx.Entries[1].Items);
            Assert.Equal(new ContextItem(b.ItemId("i1"), "Narration", "narration", "narrator", SpeakerId: ProjectDbContext.NarratorId), item);
        }

        [Fact]
        public async Task GetParagraphBatchContext_MixedParagraph_CarriesKindAndSpeakerFromTheSpeaker()
        {
            // The wire shape the LLM sees is unchanged by the collapse: narration named as the
            // narrator, attributed dialog by its speaker, unattributed dialog as the unknown
            // sentinel — and an item the *user* narrated is indistinguishable from one the
            // splitter narrated.
            var alice = new Character { Id = Guid.NewGuid(), Name = "Alice" };
            var b = new BookHierarchyBuilder(OpenDbAsync);
            b.WithCharacter("alice", alice);
            await b.AddVolume("vol", v => v.AddChapter("ch", c => c
                .AddParagraph("p0", p => p
                    .AddNarration("split-narration", "She waited.")
                    .AddRawItem("user-narration", ParagraphItemType.Speech, "\"Quietly.\"", ProjectDbContext.NarratorId)
                    .AddCharacterLine("attributed", "\"Hi,\"", speaker: "alice")
                    .AddRawItem("unattributed", ParagraphItemType.Speech, "\"Who's there?\""))))
                .BuildAsync();

            var ctx = await _reader.GetParagraphBatchContextAsync(
                _folder, b.ChapterId("ch"), [b.ParagraphId("p0")], 0, 0);

            Assert.NotNull(ctx);
            Assert.Equal(
            [
                new ContextItem(b.ItemId("split-narration"), "She waited.", "narration", "narrator", SpeakerId: ProjectDbContext.NarratorId),
                new ContextItem(b.ItemId("user-narration"), "\"Quietly.\"", "narration", "narrator", SpeakerId: ProjectDbContext.NarratorId),
                new ContextItem(b.ItemId("attributed"), "\"Hi,\"", "dialog", "Alice", SpeakerId: alice.Id),
                new ContextItem(b.ItemId("unattributed"), "\"Who's there?\"", "dialog", "unknown"),
            ], ctx.Entries[0].Items);
        }

        [Fact]
        public async Task GetParagraphBatchContext_PartlyAttributedParagraph_BreaksRun()
        {
            var alice = new Character { Id = Guid.NewGuid(), Name = "Alice" };
            var b = new BookHierarchyBuilder(OpenDbAsync);
            b.WithCharacter("alice", alice);
            // p1 is a multi-speaker paragraph with one stamped and one unstamped dialog item — its
            // unknown segment would poison context, so it is not eligible as context and ends the run.
            await b.AddVolume("vol", v => v.AddChapter("ch", c => c
                .AddParagraph("p0", p => p.AddRawItem("i0", ParagraphItemType.Speech, "Q1"))
                .AddParagraph("p1", p => p
                    .AddCharacterLine("i1a", "Known line", speaker: "alice")
                    .AddRawItem("i1b", ParagraphItemType.Speech, "Unstamped line"))
                .AddParagraph("p2", p => p.AddRawItem("i2", ParagraphItemType.Speech, "Q2"))))
                .BuildAsync();

            var ctx = await _reader.GetParagraphBatchContextAsync(
                _folder, b.ChapterId("ch"), [b.ParagraphId("p0"), b.ParagraphId("p2")], 0, 0);

            Assert.NotNull(ctx);
            Assert.Equal([b.ParagraphId("p0")], ctx.IncludedIds);
            Assert.Equal([b.ParagraphId("p2")], ctx.DeferredIds);
        }

        [Fact]
        public async Task GetParagraphContext_MultiItemParagraph_ReturnsRawTextAndItemsWithIds()
        {
            var alice = new Character { Id = Guid.NewGuid(), Name = "Alice" };
            var b = new BookHierarchyBuilder(OpenDbAsync);
            b.WithCharacter("alice", alice);
            await b.AddVolume("vol", v => v.AddChapter("ch", c => c
                .AddParagraph("p0", p => p
                    .AddCharacterLine("i0a", "\"Hello,\"", speaker: "alice")
                    .AddNarration("i0b", "she said,")
                    .AddRawItem("i0c", ParagraphItemType.Speech, "\"and goodbye.\""))
                .AddParagraph("p1", p => p.AddRawItem("i1", ParagraphItemType.Speech, "Q"))))
                .BuildAsync();

            var ctx = await _reader.GetParagraphContextAsync(
                _folder, b.ChapterId("ch"), b.ParagraphId("p1"), 4, 0);

            Assert.NotNull(ctx);
            var preceding = Assert.Single(ctx.Preceding);
            Assert.Equal("\"Hello,\" she said, \"and goodbye.\"", preceding.Text);
            // Items carry their own ids, in Order sequence — the handles the apply stamps by.
            Assert.Equal(
                [
                    new ContextItem(b.ItemId("i0a"), "\"Hello,\"", "dialog", "Alice", SpeakerId: alice.Id),
                    new ContextItem(b.ItemId("i0b"), "she said,", "narration", "narrator", SpeakerId: ProjectDbContext.NarratorId),
                    new ContextItem(b.ItemId("i0c"), "\"and goodbye.\"", "dialog", "unknown"),
                ],
                preceding.Items);
        }

        [Fact]
        public async Task GetParagraphBatchContext_WindowsClampAtChapterEdges()
        {
            var (chId, ids) = await SeedChapterAsync("A", "B", "C");
            var ctx = await _reader.GetParagraphBatchContextAsync(_folder, chId, [ids[0], ids[1], ids[2]], 5, 5);

            Assert.NotNull(ctx);
            Assert.Equal(["A", "B", "C"], ctx.Entries.Select(e => e.Text).ToArray());
            Assert.Equal([0, 1, 2], ctx.Entries.Select(e => e.TargetIndex).ToArray());
        }

        [Fact]
        public async Task GetParagraphBatchContext_FirstParagraphUnknown_ReturnsNull()
        {
            var (chId, _) = await SeedChapterAsync("A");
            var ctx = await _reader.GetParagraphBatchContextAsync(_folder, chId, [Guid.NewGuid()], 4, 2);
            Assert.Null(ctx);
        }

        [Fact]
        public async Task GetParagraphBatchContext_SingleTarget_MatchesSingleContextShape()
        {
            var (chId, ids) = await SeedChapterAsync("A", "B", "C");
            var ctx = await _reader.GetParagraphBatchContextAsync(_folder, chId, [ids[1]], 1, 1);

            Assert.NotNull(ctx);
            Assert.Equal([ids[1]], ctx.IncludedIds);
            Assert.Equal(["A", "B", "C"], ctx.Entries.Select(e => e.Text).ToArray());
            Assert.Equal([null, 0, null], ctx.Entries.Select(e => e.TargetIndex).ToArray());
        }

        // Seeds a chapter with explicit ParagraphItem configurations for audio-selection tests.
        // Returns (chapterId, narrationNoWavId, charAttributedNoWavId, charUnattributedId, charWithWavId, narrationWithWavId, pauseId)
        private async Task<(Guid ChapterId, Guid NarrationNoWavId, Guid CharAttributedNoWavId, Guid CharUnattributedId, Guid CharWithWavId, Guid NarrationWithWavId, Guid PauseId)>
            SeedAudioItemsAsync()
        {
            var b = new BookHierarchyBuilder(OpenDbAsync);
            var character = new Character { Id = Guid.NewGuid(), Name = "Alice" };
            b.WithCharacter("alice", character);
            await b.AddVolume("vol", v => v.AddChapter("ch", c => c.AddParagraph("para")))
                .BuildAsync();

            var narrationNoWavId = Guid.NewGuid();
            var charAttributedNoWavId = Guid.NewGuid();
            var charUnattributedId = Guid.NewGuid();
            var charWithWavId = Guid.NewGuid();
            var narrationWithWavId = Guid.NewGuid();
            var pauseId = Guid.NewGuid();

            await using var db = await OpenDbAsync();
            db.ParagraphItems.AddRange(
                new ParagraphItem { Id = narrationNoWavId, ParagraphId = b.ParagraphId("para"), ItemType = ParagraphItemType.Speech, CharacterId = ProjectDbContext.NarratorId, Order = Key(), AudioFileName = null },
                new ParagraphItem { Id = charAttributedNoWavId, ParagraphId = b.ParagraphId("para"), ItemType = ParagraphItemType.Speech, CharacterId = character.Id, Order = Key(), AudioFileName = null },
                new ParagraphItem { Id = charUnattributedId, ParagraphId = b.ParagraphId("para"), ItemType = ParagraphItemType.Speech, CharacterId = null, Order = Key(), AudioFileName = null },
                new ParagraphItem { Id = charWithWavId, ParagraphId = b.ParagraphId("para"), ItemType = ParagraphItemType.Speech, CharacterId = character.Id, Order = Key(), AudioFileName = "audio/item.wav" },
                new ParagraphItem { Id = narrationWithWavId, ParagraphId = b.ParagraphId("para"), ItemType = ParagraphItemType.Speech, CharacterId = ProjectDbContext.NarratorId, Order = Key(), AudioFileName = "audio/narr.wav" },
                new ParagraphItem { Id = pauseId, ParagraphId = b.ParagraphId("para"), ItemType = ParagraphItemType.ParagraphPause, Order = Key() }
            );
            await db.SaveChangesAsync();

            return (b.ChapterId("ch"), narrationNoWavId, charAttributedNoWavId, charUnattributedId, charWithWavId, narrationWithWavId, pauseId);
        }

        [Fact]
        public async Task GetAudioItemRefsAsync_NeedsAudioOnly_IncludesNarrationWithNoWav()
        {
            var (chId, narrationNoWavId, _, _, _, _, _) = await SeedAudioItemsAsync();
            var refs = await _reader.GetAudioItemRefsAsync(_folder, BookNodeLevel.Chapter, chId, needsAudioOnly: true);
            Assert.Contains(refs, r => r.ParagraphItemId == narrationNoWavId);
        }

        [Fact]
        public async Task GetAudioItemRefsAsync_NeedsAudioOnly_IncludesAttributedCharacterWithNoWav()
        {
            var (chId, _, charAttributedNoWavId, _, _, _, _) = await SeedAudioItemsAsync();
            var refs = await _reader.GetAudioItemRefsAsync(_folder, BookNodeLevel.Chapter, chId, needsAudioOnly: true);
            Assert.Contains(refs, r => r.ParagraphItemId == charAttributedNoWavId);
        }

        [Fact]
        public async Task GetAudioItemRefsAsync_NeedsAudioOnly_ExcludesUnattributedCharacter()
        {
            var (chId, _, _, charUnattributedId, _, _, _) = await SeedAudioItemsAsync();
            var refs = await _reader.GetAudioItemRefsAsync(_folder, BookNodeLevel.Chapter, chId, needsAudioOnly: true);
            Assert.DoesNotContain(refs, r => r.ParagraphItemId == charUnattributedId);
        }

        [Fact]
        public async Task GetAudioItemRefsAsync_NeedsAudioOnly_ExcludesItemsWithWav()
        {
            var (chId, _, _, _, charWithWavId, narrationWithWavId, _) = await SeedAudioItemsAsync();
            var refs = await _reader.GetAudioItemRefsAsync(_folder, BookNodeLevel.Chapter, chId, needsAudioOnly: true);
            Assert.DoesNotContain(refs, r => r.ParagraphItemId == charWithWavId);
            Assert.DoesNotContain(refs, r => r.ParagraphItemId == narrationWithWavId);
        }

        [Fact]
        public async Task GetAudioItemRefsAsync_NeedsAudioOnly_ExcludesPauseItems()
        {
            var (chId, _, _, _, _, _, pauseId) = await SeedAudioItemsAsync();
            var refs = await _reader.GetAudioItemRefsAsync(_folder, BookNodeLevel.Chapter, chId, needsAudioOnly: true);
            Assert.DoesNotContain(refs, r => r.ParagraphItemId == pauseId);
        }

        [Fact]
        public async Task GetAudioItemRefsAsync_NeedsAudioOnly_NarratorOnlyMode_IncludesUnattributedCharacter()
        {
            var (chId, _, _, charUnattributedId, _, _, _) = await SeedAudioItemsAsync();
            var refs = await _reader.GetAudioItemRefsAsync(
                _folder, BookNodeLevel.Chapter, chId,
                needsAudioOnly: true, narratorOnlyMode: true);
            Assert.Contains(refs, r => r.ParagraphItemId == charUnattributedId);
        }

        [Fact]
        public async Task GetOrderedAudioItemRefsAsync_DropsPauseItemsAndUnknownIds()
        {
            // The web reader enqueues by item id (Angular ticket 13); a pause or a stale id must
            // not reach the audio queue.
            var (_, narrationNoWav, _, _, charWithWav, _, pause) = await SeedAudioItemsAsync();

            var refs = await _reader.GetOrderedAudioItemRefsAsync(
                _folder, [pause, charWithWav, Guid.NewGuid(), narrationNoWav]);

            Assert.Equal(new HashSet<Guid> { narrationNoWav, charWithWav }, refs.Select(r => r.ParagraphItemId).ToHashSet());
        }

        [Fact]
        public async Task GetAudioItemRefsAsync_VoicedOnly_KeepsEverySpokenItemWithASpeaker_WavOrNot()
        {
            // The web reader's audio tree checkbox (Angular ticket 13) selects everything a node could
            // (re)generate: narration and attributed lines whether or not a WAV exists; an unattributed
            // line has nobody to read it, and a pause is not spoken at all.
            var (chId, narrationNoWav, charAttributedNoWav, charUnattributed, charWithWav, narrationWithWav, pause) =
                await SeedAudioItemsAsync();

            var refs = await _reader.GetAudioItemRefsAsync(_folder, BookNodeLevel.Chapter, chId, voicedOnly: true);

            Assert.Equal(
                new HashSet<Guid> { narrationNoWav, charAttributedNoWav, charWithWav, narrationWithWav },
                refs.Select(r => r.ParagraphItemId).ToHashSet());
            Assert.DoesNotContain(refs, r => r.ParagraphItemId == charUnattributed || r.ParagraphItemId == pause);

            // Narrator-only mode reads the unattributed line in the narrator's voice, so it counts.
            var narratorOnly = await _reader.GetAudioItemRefsAsync(
                _folder, BookNodeLevel.Chapter, chId, narratorOnlyMode: true, voicedOnly: true);
            Assert.Contains(narratorOnly, r => r.ParagraphItemId == charUnattributed);
            Assert.Equal(5, narratorOnly.Count);
        }

        [Fact]
        public async Task GetAudioItemRefsAsync_NeedsAudioOnly_NarratorOnlyMode_ExcludesUnattributedCharacterWithExistingWav()
        {
            var b = new BookHierarchyBuilder(OpenDbAsync);
            await b.AddVolume("vol", v => v.AddChapter("ch", c => c.AddParagraph("para"))).BuildAsync();

            var itemId = Guid.NewGuid();
            await using var db = await OpenDbAsync();
            db.ParagraphItems.Add(new ParagraphItem
            {
                Id = itemId, ParagraphId = b.ParagraphId("para"),
                ItemType = ParagraphItemType.Speech, CharacterId = null,
                Order = Key(), AudioFileName = "audio/existing.wav"
            });
            await db.SaveChangesAsync();

            var refs = await _reader.GetAudioItemRefsAsync(
                _folder, BookNodeLevel.Chapter, b.ChapterId("ch"),
                needsAudioOnly: true, narratorOnlyMode: true);
            Assert.DoesNotContain(refs, r => r.ParagraphItemId == itemId);
        }

        [Fact]
        public async Task GetAudioItemRefsAsync_NeedsAudioOnly_NarratorOnlyMode_False_ExcludesUnattributedCharacter()
        {
            var (chId, _, _, charUnattributedId, _, _, _) = await SeedAudioItemsAsync();
            var refs = await _reader.GetAudioItemRefsAsync(
                _folder, BookNodeLevel.Chapter, chId,
                needsAudioOnly: true, narratorOnlyMode: false);
            Assert.DoesNotContain(refs, r => r.ParagraphItemId == charUnattributedId);
        }

        [Fact]
        public async Task GetAudioItemRefsAsync_DefaultFlag_ReturnsFull_NonPauseSet()
        {
            var (chId, narrationNoWavId, charAttributedNoWavId, charUnattributedId, charWithWavId, narrationWithWavId, pauseId) = await SeedAudioItemsAsync();
            var refs = await _reader.GetAudioItemRefsAsync(_folder, BookNodeLevel.Chapter, chId, needsAudioOnly: false);
            var ids = refs.Select(r => r.ParagraphItemId).ToHashSet();

            Assert.Contains(narrationNoWavId, ids);
            Assert.Contains(charAttributedNoWavId, ids);
            Assert.Contains(charUnattributedId, ids);
            Assert.Contains(charWithWavId, ids);
            Assert.Contains(narrationWithWavId, ids);
            Assert.DoesNotContain(pauseId, ids);
        }

        [Fact]
        public async Task GetAudioReviews_ReturnsAllRowsForFolder()
        {
            var (_, ids) = await SeedChapterAsync("A", "B", "C");

            await using (var db = await OpenDbAsync())
            {
                var items = db.ParagraphItems
                    .Where(i => i.ParagraphId == ids[0] || i.ParagraphId == ids[1])
                    .Select(i => i.Id)
                    .ToList();
                db.AudioReviews.Add(new AudioReview
                {
                    Id = Guid.NewGuid(), ParagraphItemId = items[0],
                    State = Read2Me.Data.Enums.AudioReviewState.NeedsReview,
                    NormalizeOk = true, VerifyOk = false, Wer = 0.3, VerifyReason = "over",
                });
                db.AudioReviews.Add(new AudioReview
                {
                    Id = Guid.NewGuid(), ParagraphItemId = items[1],
                    State = Read2Me.Data.Enums.AudioReviewState.Dismissed,
                    NormalizeOk = false, NormalizeReason = "clip", VerifyOk = true,
                });
                await db.SaveChangesAsync();
            }

            var rows = await _reader.GetAudioReviewsAsync(_folder);

            Assert.Equal(2, rows.Count);
            Assert.Contains(rows, r => r.Info.State == Read2Me.Core.Models.AudioReviewState.NeedsReview && r.Info.Wer == 0.3);
            Assert.Contains(rows, r => r.Info.State == Read2Me.Core.Models.AudioReviewState.Dismissed && r.Info.NormalizeReason == "clip");
        }

        [Fact]
        public async Task GetCharacterSummaries_CountsLinesAndReadyVoices_NarratorFirst()
        {
            var alice = new Character
            {
                Id = Guid.NewGuid(), Name = "Alice",
                Aliases = [new CharacterAlias { Name = "Al" }],
                Voices =
                [
                    new Read2Me.Data.Entities.Voice { Name = "Warm", AudioFileName = "warm.wav" },
                    new Read2Me.Data.Entities.Voice { Name = "Planned", AudioFileName = null },
                ],
            };
            var bob = new Character { Id = Guid.NewGuid(), Name = "Bob" };
            var b = new BookHierarchyBuilder(OpenDbAsync).WithCharacter("alice", alice).WithCharacter("bob", bob);
            await b.AddVolume("vol", v => v.AddChapter("ch", c => c
                .AddParagraph("p0", p => p.AddNarration("n0", "Narration"))
                .AddParagraph("p1", p => p
                    .AddCharacterLine("i1", "\"Hi,\"", speaker: "alice")
                    .AddCharacterLine("i2", "\"Again,\"", speaker: "alice"))
                .AddParagraph("p2", p => p.AddRawItem("i3", ParagraphItemType.Speech, "Unknown"))))
                .BuildAsync();

            var rows = await _reader.GetCharacterSummariesAsync(_folder);

            Assert.Equal(["Narrator", "Alice", "Bob"], rows.Select(r => r.Name).ToArray());
            var narrator = rows[0];
            Assert.True(narrator.IsNarrator);
            Assert.Equal(1, narrator.LineCount);
            var a = rows[1];
            Assert.Equal(alice.Id, a.Id);
            Assert.False(a.IsNarrator);
            Assert.Equal(2, a.LineCount);
            Assert.Equal(2, a.VoiceCount);
            Assert.Equal(1, a.ReadyVoiceCount);
            var alias = Assert.Single(a.Aliases);
            Assert.Equal("Al", alias.Name);
            Assert.NotEqual(Guid.Empty, alias.Id);
            Assert.Equal(0, rows[2].LineCount);
            Assert.Equal(0, rows[2].VoiceCount);
        }

        // ── Pipeline status reads ────────────────────────────────────────────

        [Fact]
        public async Task CountPauseParagraphs_countsPauseOnlyAndEmptyParagraphs()
        {
            await new BookHierarchyBuilder(OpenDbAsync)
                .AddVolume("vol", v => v.AddChapter("ch", c => c
                    .AddParagraph("chapter-pause", p => p.AddPause("cp", ParagraphItemType.ChapterPause))
                    .AddParagraph("pause", p => p.AddPause("pp"))
                    .AddParagraph("empty")
                    .AddParagraph("spoken", p => p.AddNarration("n"))
                    // A pause beside speech is part of a spoken paragraph, not a pause paragraph.
                    .AddParagraph("mixed", p => p.AddNarration("m").AddPause("mp"))))
                .BuildAsync();

            Assert.Equal(3, await _reader.CountPauseParagraphsAsync(_folder));
        }

        [Fact]
        public async Task CountPauseParagraphs_isZeroForAProjectWithNoDatabase()
        {
            Assert.Equal(0, await _reader.CountPauseParagraphsAsync(_folder));
        }

        [Fact]
        public async Task GetStepCheckpoints_returnsEveryRowInPipelineOrder()
        {
            var at = new DateTimeOffset(2026, 10, 17, 9, 30, 0, TimeSpan.FromHours(1));
            await SeedCheckpointAsync(PipelineStep.Titles, CheckpointState.Skipped, stale: true, at: at);
            await SeedCheckpointAsync(PipelineStep.Structure, CheckpointState.Confirmed, at: at);

            var rows = await _reader.GetStepCheckpointsAsync(_folder);

            Assert.Equal(
                [(PipelineStep.Structure, CheckpointState.Confirmed, false, at), (PipelineStep.Titles, CheckpointState.Skipped, true, at)],
                rows.Select(r => (r.Step, r.State, r.Stale, r.At)));
        }

        [Fact]
        public async Task GetStepCheckpoints_isEmptyForAProjectWithNoDatabase()
        {
            Assert.Empty(await _reader.GetStepCheckpointsAsync(_folder));
        }

        [Fact]
        public async Task GetProjectSummaries_listsAProjectItCannotReadAsUnreadable_andTheRestIntact()
        {
            await using (var db = await OpenDbAsync())
            {
                db.Projects.Add(new Project
                {
                    Id = Guid.NewGuid(), Title = "Emma", BookTitle = "Emma", Author = "Jane Austen",
                    Filename = "emma.txt", Type = BookFileType.Text,
                });
                await db.SaveChangesAsync();
            }
            var corrupt = Directory.CreateDirectory(Path.Combine(TempDir, "corrupt")).FullName;
            await File.WriteAllTextAsync(Path.Combine(corrupt, "project.db"), new string('x', 8192));

            var summaries = await _reader.GetProjectSummariesAsync();

            Assert.Equal(
                [ProjectSummary.Unreadable("corrupt"), new ProjectSummary(FolderName, "Emma", "Jane Austen", null, 0, 0, BookFileType.Text)],
                summaries.OrderBy(s => s.FolderName));
        }

        [Fact]
        public async Task GetProjectSummaries_letsCancellationThrough()
        {
            await using (await OpenDbAsync()) { }
            var fs = new FileSystemService(Options.Create(new WorkspaceOptions { FolderPath = TempDir }));
            await using var session = new ProjectDbSession(fs, new CancelledDbContextFactory(), NullLogger<ProjectDbSession>.Instance);
            var reader = new ProjectReader(session, NullLogger<ProjectReader>.Instance);

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reader.GetProjectSummariesAsync());
        }

        private sealed class CancelledDbContextFactory : IProjectDbContextFactory
        {
            public Task<ProjectDbContext> CreateAsync(string folderPath) => throw new OperationCanceledException();
        }
    }
}
