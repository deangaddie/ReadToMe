using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Read2Me.Core.Configuration;
using Read2Me.Core.Models;
using Read2Me.Data;
using Read2Me.Data.Entities;
using Read2Me.Services;
using Read2Me.Services.Characters;
using Read2Me.Services.Mutations;
using Read2Me.Tests.Infrastructure;
using Xunit;

namespace Read2Me.Tests.Services.Mutations;

/// <summary>
/// The four values each ParagraphItem remembers (ADR 0020) — Script label, Protected speaker,
/// Protected cue and Cue asked — proved through <see cref="BookMutations.CommitAsync"/> against a
/// real SQLite project: what an attribution answer may change, that a hand edit always wins, and
/// what the structure edits do with them. No import sets them yet, so the tests seed them.
/// </summary>
public class ScriptLineMemoryTests : ProjectDbTestBase
{
    private static readonly Guid AliceId = Guid.NewGuid();
    private static readonly Guid BobId = Guid.NewGuid();

    private readonly ServiceProvider _root;
    private readonly ProjectFolderId _folder;
    private BookHierarchyBuilder _book = null!;

    public ScriptLineMemoryTests()
    {
        var services = new ServiceCollection();
        services.AddBookCommandHandlers();
        services.Configure<WorkspaceOptions>(o => o.FolderPath = TempDir);
        services.AddSingleton<IProjectDbContextFactory, ProjectDbContextProvider>();
        _root = services.BuildServiceProvider();
        _folder = new ProjectFolderId(FolderName);
    }

    public override async ValueTask DisposeAsync()
    {
        await _root.DisposeAsync();
        await base.DisposeAsync();
    }

    // ── an attribution answer ────────────────────────────────────────────────

    [Fact]
    public async Task An_answer_leaves_a_protected_speaker_alone_and_still_writes_the_cue()
    {
        await SeedAsync(i => i.SpeakerProtected = true);

        await AnswerAsync(BobId, "softly");

        var line = await LineAsync();
        Assert.Equal((AliceId, "softly", true), (line.CharacterId, line.VoiceInstructions, line.SpeakerProtected));
    }

    [Fact]
    public async Task An_answer_leaves_a_protected_cue_alone_and_still_writes_the_speaker()
    {
        await SeedAsync(i => { i.VoiceInstructions = "Gravely"; i.CueProtected = true; });

        await AnswerAsync(BobId, null);

        var line = await LineAsync();
        Assert.Equal((BobId, "Gravely", true), (line.CharacterId, line.VoiceInstructions, line.CueProtected));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_speakers_only_answer_leaves_the_cue_and_cue_asked_alone(bool cueAsked)
    {
        await SeedAsync(i => { i.VoiceInstructions = "softly"; i.CueAsked = cueAsked; });

        await CommitAsync(new AttributeParagraphItemsMutation(
            _folder, _book.ParagraphId("p"), [new ItemAttribution(_book.ItemId("line"), BobId, null)],
            SpeakersOnly: true));

        var line = await LineAsync();
        Assert.Equal((BobId, "softly", cueAsked, false),
            (line.CharacterId, line.VoiceInstructions, line.CueAsked, line.SpeakerProtected));
    }

    [Theory]
    [InlineData("softly")]
    [InlineData(null)] // "plain"
    public async Task An_answer_for_a_line_with_a_speaker_turns_cue_asked_on(string? cue)
    {
        await SeedAsync(i => i.CharacterId = null);

        await AnswerAsync(AliceId, cue);

        Assert.True((await LineAsync()).CueAsked);
    }

    [Fact]
    public async Task An_answer_of_plain_that_agrees_with_the_stored_values_is_still_remembered_once()
    {
        await SeedAsync();

        Assert.IsType<BookMutationOutcome.Committed>(await AnswerAsync(AliceId, null));
        Assert.True((await LineAsync()).CueAsked);
        Assert.IsType<BookMutationOutcome.NoChange>(await AnswerAsync(AliceId, null));
    }

    [Fact]
    public async Task An_answer_that_leaves_the_speaker_unknown_does_not_turn_cue_asked_on()
    {
        await SeedAsync(i => i.CharacterId = null);

        await AnswerAsync(null, "softly");

        Assert.False((await LineAsync()).CueAsked);
    }

    [Fact]
    public async Task An_unknown_answer_for_a_line_that_keeps_its_speaker_turns_cue_asked_on()
    {
        await SeedAsync(i => i.SpeakerProtected = true);

        await AnswerAsync(null, "softly");

        var line = await LineAsync();
        Assert.Equal((AliceId, true), (line.CharacterId, line.CueAsked));
    }

    // ── hand edits: the speaker ──────────────────────────────────────────────

    public static TheoryData<string> SpeakerPaths => ["item", "paragraph", "paragraphs"];

    private BookMutation Assign(string path, Guid? characterId) => path switch
    {
        "item" => new SetItemSpeakerMutation(_folder, _book.ItemId("line"), characterId),
        "paragraph" => new SetParagraphSpeakerMutation(_folder, _book.ParagraphId("p"), characterId),
        _ => new SetParagraphsSpeakerMutation(_folder, [_book.ParagraphId("p")], characterId),
    };

    [Theory, MemberData(nameof(SpeakerPaths))]
    public async Task Changing_only_a_protected_speaker_keeps_every_other_value(string path)
    {
        await SeedAsync(Remembered);

        await CommitAsync(Assign(path, BobId));

        var line = await LineAsync();
        Assert.Equal((BobId, "Gravely"), (line.CharacterId, line.VoiceInstructions));
        AssertRemembered(line);
    }

    [Theory, MemberData(nameof(SpeakerPaths))]
    public async Task Clearing_a_protected_speaker_removes_only_its_protection(string path)
    {
        await SeedAsync(Remembered);

        await CommitAsync(Assign(path, null));

        await AssertOnlyTheSpeakerWasClearedAsync();
    }

    [Fact]
    public async Task Releasing_narration_removes_the_speakers_protection()
    {
        await SeedAsync(i => { Remembered(i); i.CharacterId = ProjectDbContext.NarratorId; });

        await CommitAsync(new ReleaseNarrationMutation(_folder, NarrationReleaseScope.Paragraph, _book.ParagraphId("p")));

        await AssertOnlyTheSpeakerWasClearedAsync();
    }

    [Fact]
    public async Task Deleting_the_character_removes_the_protection_of_its_lines()
    {
        await SeedAsync(Remembered);

        await CommitAsync(new DeleteCharacterMutation(_folder, AliceId));

        await AssertOnlyTheSpeakerWasClearedAsync();
    }

    [Fact]
    public async Task Merging_characters_keeps_every_value()
    {
        await SeedAsync(Remembered);

        await CommitAsync(new MergeCharactersMutation(_folder, SurvivorId: BobId, MergedId: AliceId, AddNameAsAlias: false));

        var line = await LineAsync();
        Assert.Equal(BobId, line.CharacterId);
        AssertRemembered(line);
    }

    [Theory, MemberData(nameof(SpeakerPaths))]
    public async Task Assigning_an_unprotected_line_by_hand_does_not_protect_it(string path)
    {
        await SeedAsync(i => i.CharacterId = null);

        await CommitAsync(Assign(path, BobId));

        var line = await LineAsync();
        Assert.Equal((BobId, false, false), (line.CharacterId, line.SpeakerProtected, line.CueProtected));
    }

    // ── hand edits: the cue ──────────────────────────────────────────────────

    public static TheoryData<string> CuePaths => ["item", "paragraph"];

    private BookMutation Cue(string path, string? cue) => path switch
    {
        "item" => new SetItemDeliveryCueMutation(_folder, _book.ItemId("line"), cue),
        _ => new SetParagraphSpeakerMutation(_folder, _book.ParagraphId("p"), AliceId, cue),
    };

    [Theory, MemberData(nameof(CuePaths))]
    public async Task A_typed_cue_survives_the_next_answer(string path)
    {
        await SeedAsync();

        await CommitAsync(Cue(path, "whispered"));
        Assert.True((await LineAsync()).CueProtected);
        await AnswerAsync(BobId, "loudly");

        var line = await LineAsync();
        Assert.Equal((BobId, "whispered"), (line.CharacterId, line.VoiceInstructions));
    }

    [Theory, MemberData(nameof(CuePaths))]
    public async Task Typing_the_cue_a_run_already_wrote_protects_it_and_keeps_the_audio(string path)
    {
        await SeedAsync(i => { i.VoiceInstructions = "softly"; i.AudioFileName = "line.wav"; });

        await CommitAsync(Cue(path, "softly"));

        var line = await LineAsync();
        Assert.Equal((true, "line.wav"), (line.CueProtected, line.AudioFileName));
        Assert.IsType<BookMutationOutcome.NoChange>(await CommitAsync(Cue(path, "softly")));
    }

    [Theory, MemberData(nameof(CuePaths))]
    public async Task Removing_a_cue_removes_its_protection_and_turns_cue_asked_off(string path)
    {
        await SeedAsync(Remembered);

        await CommitAsync(Cue(path, " "));

        var line = await LineAsync();
        Assert.Null(line.VoiceInstructions);
        Assert.Equal((false, false), (line.CueProtected, line.CueAsked));
        Assert.Equal(("ALICE.", true), (line.ScriptLabel, line.SpeakerProtected));
    }

    // ── structure and text edits ─────────────────────────────────────────────

    [Fact]
    public async Task A_split_moves_the_item_with_every_value()
    {
        await SeedAsync(Remembered);

        await CommitAsync(new SplitAtItemMutation(_folder, _book.ItemId("line")));

        var line = await LineAsync();
        Assert.NotEqual(_book.ParagraphId("p"), line.ParagraphId);
        AssertRemembered(line);
    }

    [Fact]
    public async Task A_merge_keeps_the_survivors_values_and_drops_the_others()
    {
        await SeedAsync(Remembered);

        await CommitAsync(new MergeParagraphItemMutation(_folder, _book.ItemId("line"), MergeDirection.Next));

        AssertRemembered(await LineAsync());
    }

    [Fact]
    public async Task A_merge_into_an_item_with_no_values_gives_it_none()
    {
        await SeedAsync(Remembered);

        await CommitAsync(new MergeParagraphItemMutation(_folder, _book.ItemId("line"), MergeDirection.Previous));

        AssertNothingRemembered(await ItemAsync(_book.ItemId("before")));
    }

    [Fact]
    public async Task An_inserted_item_starts_with_none()
    {
        await SeedAsync(Remembered);

        var outcome = await CommitAsync(
            new InsertParagraphItemMutation(_folder, _book.ItemId("line"), InsertPosition.After, "New words."));

        var created = Assert.IsType<BookMutationOutcome.Committed>(outcome).Receipt.Effects.CreatedId!.Value;
        AssertNothingRemembered(await ItemAsync(created));
        AssertRemembered(await LineAsync());
    }

    [Fact]
    public async Task A_text_edit_changes_none()
    {
        await SeedAsync(Remembered);

        await CommitAsync(new UpdateParagraphItemTextMutation(_folder, _book.ItemId("line"), "Other words."));

        var line = await LineAsync();
        Assert.Equal("Other words.", line.Text);
        AssertRemembered(line);
    }

    // ── helpers ──────────────────────────────────────────────────────────────

    /// <summary>A script line with all four values set.</summary>
    private static void Remembered(ParagraphItem item)
    {
        item.ScriptLabel = "ALICE.";
        item.SpeakerProtected = true;
        item.VoiceInstructions = "Gravely";
        item.CueProtected = true;
        item.CueAsked = true;
    }

    private static void AssertRemembered(ParagraphItem item) =>
        Assert.Equal(("ALICE.", true, true, true), (item.ScriptLabel, item.SpeakerProtected, item.CueProtected, item.CueAsked));

    private static void AssertNothingRemembered(ParagraphItem item) =>
        Assert.Equal((null, false, false, false), (item.ScriptLabel, item.SpeakerProtected, item.CueProtected, item.CueAsked));

    private async Task AssertOnlyTheSpeakerWasClearedAsync()
    {
        var line = await LineAsync();
        Assert.Null(line.CharacterId);
        Assert.Equal(
            ("ALICE.", false, "Gravely", true, true),
            (line.ScriptLabel, line.SpeakerProtected, line.VoiceInstructions, line.CueProtected, line.CueAsked));
    }

    // ── a Delivery cue run's answer ──────────────────────────────────────────

    [Theory]
    [InlineData(null, "softly")]
    [InlineData("dry", "softly")]
    [InlineData("dry", null)]
    public async Task A_changed_cue_is_written_and_discards_the_audio_and_its_review(string? before, string? after)
    {
        await SeedAsync(i => (i.VoiceInstructions, i.AudioFileName) = (before, "line.wav"));
        await using (var db = await OpenDbAsync())
        {
            db.AudioReviews.Add(new AudioReview { Id = Guid.NewGuid(), ParagraphItemId = _book.ItemId("line") });
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var receipt = Assert.IsType<BookMutationOutcome.Committed>(await AnswerCueAsync(after)).Receipt;

        var line = await LineAsync();
        Assert.Equal((AliceId, after, true, (string?)null), (line.CharacterId, line.VoiceInstructions, line.CueAsked, line.AudioFileName));
        Assert.False(line.CueProtected);
        Assert.Equal(BookFacets.Attribution | BookFacets.Audio | BookFacets.Reviews, receipt.Effects.Facets);
        Assert.Equal([_book.ItemId("line")], receipt.Effects.ParagraphItemIds);
        await using var after2 = await OpenDbAsync();
        Assert.Empty(after2.AudioReviews);
    }

    [Theory]
    [InlineData("dry")]
    [InlineData(null)]
    public async Task The_same_cue_plain_included_turns_cue_asked_on_and_keeps_the_audio(string? cue)
    {
        await SeedAsync(i => (i.VoiceInstructions, i.AudioFileName) = (cue, "line.wav"));

        await AnswerCueAsync(cue);

        var line = await LineAsync();
        Assert.Equal((cue, true, "line.wav"), (line.VoiceInstructions, line.CueAsked, line.AudioFileName));
        // Asked again, the same answer changes nothing at all.
        Assert.IsType<BookMutationOutcome.NoChange>(await AnswerCueAsync(cue));
    }

    public static TheoryData<string> Meanwhile => ["text", "speaker", "speaker cleared", "given to the narrator", "cue cleared", "cue typed", "deleted"];

    [Theory]
    [MemberData(nameof(Meanwhile))]
    public async Task An_answer_for_a_line_changed_while_the_question_was_out_is_dropped(string change)
    {
        await SeedAsync(i => (i.VoiceInstructions, i.AudioFileName) = ("dry", "line.wav"));
        var line = _book.ItemId("line");
        await CommitAsync(change switch
        {
            "text" => new UpdateParagraphItemTextMutation(_folder, line, "Good night."),
            "speaker" => new SetItemSpeakerMutation(_folder, line, BobId),
            "speaker cleared" => new SetItemSpeakerMutation(_folder, line, null),
            "given to the narrator" => new SetItemSpeakerMutation(_folder, line, ProjectDbContext.NarratorId),
            "cue cleared" => new SetItemDeliveryCueMutation(_folder, line, null),
            // The same words, typed: only the protection is new.
            "cue typed" => new SetItemDeliveryCueMutation(_folder, line, "dry"),
            "deleted" => new DeleteParagraphItemMutation(_folder, line),
            _ => throw new ArgumentOutOfRangeException(nameof(change)),
        });
        var before = await FindLineAsync();

        Assert.IsType<BookMutationOutcome.NoChange>(await AnswerCueAsync("softly", askedCue: "dry"));

        Assert.Equivalent(before, await FindLineAsync());
        Assert.False(before?.CueAsked ?? false);
    }

    private async Task<ParagraphItem?> FindLineAsync()
    {
        await using var db = await OpenDbAsync();
        return await db.ParagraphItems.AsNoTracking().SingleOrDefaultAsync(i => i.Id == _book.ItemId("line"));
    }

    /// <summary>A cue run's answer about Alice's line as it stands, or with <paramref name="askedCue"/> as its cue when asked.</summary>
    private async Task<BookMutationOutcome> AnswerCueAsync(string? cue, string? askedCue = null) =>
        await CommitAsync(new WriteDeliveryCuesMutation(_folder, _book.ParagraphId("p"),
            [new CueAnswer(_book.ItemId("line"), cue, "Good evening.", AliceId, askedCue ?? (await LineAsync()).VoiceInstructions)]));

    /// <summary>
    /// Paragraph <c>p</c>: Alice's line between two items. Around a narrator's line they are narration
    /// too, so the paragraph is one a release takes.
    /// </summary>
    private async Task SeedAsync(Action<ParagraphItem>? line = null)
    {
        _book = new BookHierarchyBuilder(OpenDbAsync)
            .WithCharacter("alice", new Character { Id = AliceId, Name = "Alice" })
            .WithCharacter("bob", new Character { Id = BobId, Name = "Bob" });
        await _book.AddVolume("v", v => v.AddChapter("c", c => c.AddParagraph("p", p => p
                .AddNarration("before", "She rose.")
                .AddCharacterLine("line", "Good evening.", "alice")
                .AddNarration("after", "She sat."))))
            .BuildAsync();
        if (line is null) return;
        await using var db = await OpenDbAsync();
        line((await db.ParagraphItems.FindAsync(_book.ItemId("line")))!);
        await db.SaveChangesAsync();
    }

    private Task<BookMutationOutcome> AnswerAsync(Guid? characterId, string? cue) =>
        CommitAsync(new AttributeParagraphItemsMutation(
            _folder, _book.ParagraphId("p"), [new ItemAttribution(_book.ItemId("line"), characterId, cue)]));

    private async Task<BookMutationOutcome> CommitAsync(BookMutation mutation)
    {
        await using var scope = _root.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<BookMutations>().CommitAsync(mutation);
    }

    private Task<ParagraphItem> LineAsync() => ItemAsync(_book.ItemId("line"));

    private async Task<ParagraphItem> ItemAsync(Guid id)
    {
        await using var db = await OpenDbAsync();
        return await db.ParagraphItems.AsNoTracking().SingleAsync(i => i.Id == id);
    }
}
