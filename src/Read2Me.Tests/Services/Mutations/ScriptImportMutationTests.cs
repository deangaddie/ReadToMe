using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Read2Me.Core.Configuration;
using Read2Me.Core.Models;
using Read2Me.Data;
using Read2Me.Data.Entities;
using Read2Me.Data.Enums;
using Read2Me.Services;
using Read2Me.Services.Mutations;
using Read2Me.Tests.Infrastructure;
using Xunit;

namespace Read2Me.Tests.Services.Mutations;

/// <summary>What the speeches of a script are stored as, and whom their labels name (#696, #685).</summary>
public class ScriptImportMutationTests : ProjectDbTestBase
{
    private readonly ServiceProvider _root;
    private readonly ProjectFolderId _folder;

    public ScriptImportMutationTests()
    {
        var services = new ServiceCollection();
        services.AddBookCommandHandlers();
        services.Configure<WorkspaceOptions>(o => o.FolderPath = TempDir);
        services.AddSingleton<IProjectDbContextFactory, ProjectDbContextProvider>();
        _root = services.BuildServiceProvider();
        _folder = new ProjectFolderId(FolderName);
    }

    [Fact]
    public async Task ASpeech_IsSplitAtItsDirectionsAndNotOnQuotes()
    {
        await SeedEmptyProjectAsync();

        var receipt = await ImportAsync(new ParagraphContent("as printed")
        {
            Script = new ScriptSpeech("JACK.", [
                new(ScriptPartKind.OpeningDirection, "[Quite politely, rising.]"),
                new(ScriptPartKind.Spoken, "She said “Never!” and meant it."),
                new(ScriptPartKind.LaterDirection, "[He sits.]"),
                new(ScriptPartKind.Spoken, "Ah.")]),
        });

        var items = await ItemsAsync();
        Assert.Equal(
            [
                ("Narrator", "[Quite politely, rising.]", null, false), ("Jack", "She said “Never!” and meant it.", "JACK.", true),
                ("Narrator", "[He sits.]", null, false), ("Jack", "Ah.", "JACK.", true),
            ],
            items.Select(i => (i.Character?.Name, i.Text!, i.ScriptLabel, i.SpeakerProtected)));
        Assert.All(items, i => Assert.Equal(ParagraphItemType.Speech, i.ItemType));
        Assert.All(items, i => Assert.Null(i.VoiceInstructions));
        Assert.All(items, i => Assert.False(i.CueProtected || i.CueAsked));
        Assert.Single(items.Select(i => i.ParagraphId).Distinct());
        Assert.True(receipt.Effects.Facets.HasFlag(BookFacets.Characters));
    }

    [Fact]
    public async Task ADirectionAboutDelivery_IsAProtectedCueOnTheFirstSpokenItem()
    {
        await SeedEmptyProjectAsync();

        await ImportAsync(new ParagraphContent("as printed")
        {
            Script = new ScriptSpeech("JACK.", [
                new(ScriptPartKind.OpeningDirection, "[With a sigh.]"),
                new(ScriptPartKind.Spoken, "My dear fellow."),
                new(ScriptPartKind.LaterDirection, "[Languidly.]"),
                new(ScriptPartKind.Spoken, "Ah.")]),
        });

        // Only an opening direction is a cue, and only for the words right after it.
        Assert.Equal(
            [
                ("Jack", "My dear fellow.", "With a sigh", true, false),
                ("Narrator", "[Languidly.]", null, false, false),
                ("Jack", "Ah.", null, false, false),
            ],
            (await ItemsAsync()).Select(i => (i.Character?.Name, i.Text!, i.VoiceInstructions, i.CueProtected, i.CueAsked)));
    }

    [Fact]
    public async Task SeveralOpeningDirections_AreSortedOneByOne()
    {
        await SeedEmptyProjectAsync();

        await ImportAsync(Opened("(quietly)", "(He sits.)", "(Smiling, sadly.)", "(sadly)"));

        Assert.Equal(
            [("(He sits.)", null), ("(Smiling, sadly.)", null), ("Yes.", "quietly, sadly")],
            (await ItemsAsync()).Select(i => (i.Text!, i.VoiceInstructions)));
    }

    /// <summary>A name in the bracket says whom the line is for, and one word can't be told from a mood by itself.</summary>
    [Fact]
    public async Task TheNameOfASpeaker_IsNoCue()
    {
        await SeedEmptyProjectAsync();

        await ImportAsync(Opened("[Jack.]", "(sadly)"));

        Assert.Equal([("[Jack.]", null), ("Yes.", "sadly")], (await ItemsAsync()).Select(i => (i.Text!, i.VoiceInstructions)));
    }

    [Fact]
    public async Task CuesThatTogetherPass80Characters_AreReadByTheNarratorFromThereOn()
    {
        await SeedEmptyProjectAsync();
        const string sixty = "Gravely, sadly, tenderly, solemnly, earnestly and mournfully";
        Assert.Equal(60, sixty.Length);

        await ImportAsync(Opened($"({sixty}.)", "(with the utmost scorn)"));

        Assert.Equal(
            [("(with the utmost scorn)", null), ("Yes.", sixty)],
            (await ItemsAsync()).Select(i => (i.Text!, i.VoiceInstructions)));
    }

    [Fact]
    public async Task ACueWithNoWordsToGoOn_IsReadByTheNarrator()
    {
        await SeedEmptyProjectAsync();

        await ImportAsync(new ParagraphContent("as printed")
        {
            Script = new ScriptSpeech("JACK.", [new(ScriptPartKind.OpeningDirection, "[Sighs.]")]),
        });

        var item = Assert.Single(await ItemsAsync());
        Assert.Equal(("Narrator", "[Sighs.]", null), (item.Character?.Name, item.Text, item.VoiceInstructions));
    }

    [Theory]
    [InlineData("O'BRIEN.", "O'Brien")]
    [InlineData("O’BRIEN:", "O’Brien")]
    [InlineData("THE PARLOR-MAID.", "The Parlor-Maid")]
    [InlineData("McKay:", "McKay")]
    [InlineData("JUDGE HUNT--", "Judge Hunt")]
    [InlineData("MRS. PEARCE", "Mrs. Pearce")]
    [InlineData("ALL.", "All")]
    [InlineData("SEVERAL BYSTANDERS", "Several Bystanders")]
    [InlineData("MR. AND MRS. SMITH.", "Mr. And Mrs. Smith")]
    [InlineData("NELL (O.S.)", "Nell")]
    [InlineData("HANS (on the radio) (CONT'D)", "Hans")]
    [InlineData("NARRATOR:", "Narrator")]
    public async Task ANamedLabel_GetsAProtectedSpeaker(string label, string name)
    {
        await SeedEmptyProjectAsync();

        await ImportAsync(Speech(label));

        var item = Assert.Single(await ItemsAsync());
        Assert.Equal((name, label, true), (item.Character?.Name, item.ScriptLabel, item.SpeakerProtected));
    }

    [Fact]
    public async Task TheNarratorsLabel_IsTheNarrator()
    {
        await SeedEmptyProjectAsync();

        var receipt = await ImportAsync(Speech("NARRATOR:"));

        Assert.Equal(ProjectDbContext.NarratorId, Assert.Single(await ItemsAsync()).CharacterId);
        Assert.False(receipt.Effects.Facets.HasFlag(BookFacets.Characters));
    }

    [Theory]
    [InlineData("Q.")]
    [InlineData("A:")]
    [InlineData("HE:")]
    [InlineData("SHE.")]
    [InlineData("THEY:")]
    [InlineData("IT:")]
    public async Task ALabelThatIsNoName_LeavesTheLineForAttribution(string label)
    {
        await SeedEmptyProjectAsync();

        await ImportAsync(Speech(label));

        var item = Assert.Single(await ItemsAsync());
        Assert.Equal((null, label, false), (item.CharacterId, item.ScriptLabel, item.SpeakerProtected));
        Assert.Equal(["Narrator"], await CharacterNamesAsync());
    }

    [Fact]
    public async Task LabelsThatDifferInCaseOrFinalPunctuation_AreOneCharacter()
    {
        await SeedEmptyProjectAsync();

        await ImportAsync(
            Speech("THE COURT:"), Speech("The Court:"), Speech("the court--"),
            Speech("Miss PRISM."), Speech("MISS PRISM."), Speech("MISS PRISM"),
            Speech("MCKAY."), Speech("McKay:"));

        Assert.Equal(["McKay", "Miss Prism", "Narrator", "The Court"], await CharacterNamesAsync());
    }

    [Fact]
    public async Task ALabel_ReusesTheCharacterWhoseNameOrAliasMatches()
    {
        await SeedEmptyProjectAsync();
        await using (var db = await OpenDbAsync())
        {
            db.Characters.Add(new Character
            {
                Id = Guid.NewGuid(), Name = "John Worthing", Aliases = [new CharacterAlias { Id = Guid.NewGuid(), Name = "Jack" }],
            });
            db.Characters.Add(new Character { Id = Guid.NewGuid(), Name = "Algernon" });
            await db.SaveChangesAsync();
        }

        var receipt = await ImportAsync(Speech("JACK."), Speech("ALGERNON:"));

        Assert.Equal(["John Worthing", "Algernon"], (await ItemsAsync()).Select(i => i.Character!.Name));
        Assert.Equal(["Algernon", "John Worthing", "Narrator"], await CharacterNamesAsync());
        Assert.False(receipt.Effects.Facets.HasFlag(BookFacets.Characters));
    }

    [Fact]
    public async Task ALabelForSeveralKnownPeople_IsSpokenByTheFirstNamed()
    {
        await SeedEmptyProjectAsync();
        await using (var db = await OpenDbAsync())
        {
            db.Characters.Add(new Character { Id = Guid.NewGuid(), Name = "Lane" });
            await db.SaveChangesAsync();
        }

        // Jack speaks only after the pair, Lane only in the roster, and nobody knows Merriman.
        await ImportAsync(
            Speech("JACK and ALGERNON"), Speech("ALGERNON."), Speech("JACK."),
            Speech("ALGERNON AND LANE."), Speech("JACK and MERRIMAN"));

        var items = await ItemsAsync();
        Assert.Equal(
            ["Jack", "Algernon", "Jack", "Algernon", "JACK and MERRIMAN"], items.Select(i => i.Character!.Name));
        Assert.Equal("JACK and ALGERNON", items[0].ScriptLabel);
        Assert.All(items, i => Assert.True(i.SpeakerProtected));
    }

    [Fact]
    public async Task AReread_FindsTheCharactersTheFirstImportMade()
    {
        await SeedEmptyProjectAsync();
        await ImportAsync(Speech("JACK."));

        await ImportAsync(Speech("JACK."), Speech("LANE."));

        Assert.Equal(["Jack", "Lane", "Narrator"], await CharacterNamesAsync());
    }

    // ── what import found (#699) ─────────────────────────────────────────

    [Fact]
    public async Task WhatImportFound_IsStoredPerChapter_WithEachLabelsCountAndSpeaker()
    {
        await SeedEmptyProjectAsync();

        var receipt = await ImportAsync(new BookContent([new VolumeContent("Volume 1", [new PartContent("FIRST ACT", [
            new ChapterContent("Contents", [new ParagraphContent("A list.")]),
            new ChapterContent("SCENE", [
                Speech("LANE."),
                Speech("JACK."),
                new ParagraphContent("as printed")
                {
                    Script = new ScriptSpeech("JACK.", [
                        new(ScriptPartKind.OpeningDirection, "(quietly)"),
                        new(ScriptPartKind.OpeningDirection, "(sadly)"),
                        new(ScriptPartKind.OpeningDirection, "(He sits.)"),
                        new(ScriptPartKind.Spoken, "Yes."),
                        new(ScriptPartKind.LaterDirection, "(He stands.)")]),
                },
                Speech("Q."),
                // Nobody has to work out who says nothing.
                new ParagraphContent("as printed") { Script = new ScriptSpeech("A.", [new(ScriptPartKind.OpeningDirection, "[No answer.]")]) },
            ])])])]));

        await using var db = await OpenDbAsync();
        var chapter = Assert.Single((await db.Projects.SingleAsync()).ScriptFound!.Chapters);
        Assert.Equal((await db.Chapters.SingleAsync(c => c.Title == "SCENE")).Id, chapter.Id);
        Assert.Equal(("SCENE", "FIRST ACT"), (chapter.Title, chapter.PartTitle));
        Assert.Equal((5, 1, 2, 3), (chapter.Speeches, chapter.Unattributed, chapter.Cues, chapter.NarratedDirections));
        Assert.Equal([new("JACK.", 2, "Jack"), new("LANE.", 1, "Lane"), new("Q.", 1, null), new("A.", 1, null)], chapter.Labels);
        Assert.True(receipt.Effects.Facets.HasFlag(BookFacets.ProjectPolicy)); // the Overview reads it again
    }

    [Fact]
    public async Task AnOrdinaryBook_StoresNothing_AndARereadAsOneTakesTheOldFindAway()
    {
        await SeedEmptyProjectAsync();
        var plain = new ParagraphContent("It was a dark night.");

        var first = await ImportAsync(plain);
        Assert.Null(await ScriptFoundAsync());
        Assert.False(first.Effects.Facets.HasFlag(BookFacets.ProjectPolicy));

        await ImportAsync(Speech("JACK."));
        Assert.NotNull(await ScriptFoundAsync());
        var last = await ImportAsync(plain);
        Assert.Null(await ScriptFoundAsync());
        Assert.True(last.Effects.Facets.HasFlag(BookFacets.ProjectPolicy));
    }

    [Fact]
    public async Task AnImportThatAddsToTheBook_KeepsWhatWasFoundInTheRest()
    {
        await SeedEmptyProjectAsync();
        await ImportAsync(Speech("JACK."));

        await CommitAsync(new ImportBookContentMutation(_folder, OneChapter(Speech("LANE.")), ReplaceExisting: false));

        Assert.Equal(["JACK.", "LANE."], (await ScriptFoundAsync())!.Chapters.Select(c => Assert.Single(c.Labels).Label));
    }

    [Fact]
    public async Task WhetherToDetect_ChangesOnlyWhenTheImportSaysSo()
    {
        await SeedEmptyProjectAsync();
        var content = OneChapter(new ParagraphContent("It was a dark night."));

        var seen = new List<(bool Off, bool Reported)>();
        foreach (bool? detect in (bool?[])[null, false, false, null, true])
        {
            var receipt = await CommitAsync(new ImportBookContentMutation(_folder, content, ReplaceExisting: true, DetectScripts: detect));
            await using var db = await OpenDbAsync();
            seen.Add(((await db.Projects.SingleAsync()).ScriptDetectionOff, receipt.Effects.Facets.HasFlag(BookFacets.ProjectPolicy)));
        }

        Assert.Equal([(false, false), (true, true), (true, false), (true, false), (false, true)], seen);
    }

    [Fact]
    public async Task ClearingTheBook_ClearsWhatWasFound()
    {
        await SeedEmptyProjectAsync();
        await ImportAsync(Speech("JACK."));

        var receipt = await CommitAsync(new ClearBookContentMutation(_folder));

        Assert.Null(await ScriptFoundAsync());
        Assert.True(receipt.Effects.Facets.HasFlag(BookFacets.ProjectPolicy));
    }

    // ── helpers ──────────────────────────────────────────────────────────

    private static ParagraphContent Speech(string label) => new($"{label} Yes.")
    {
        Script = new ScriptSpeech(label, [new(ScriptPartKind.Spoken, "Yes.")]),
    };

    private static ParagraphContent Opened(params string[] directions) => new("as printed")
    {
        Script = new ScriptSpeech("JACK.", [
            .. directions.Select(d => new ScriptPart(ScriptPartKind.OpeningDirection, d)), new(ScriptPartKind.Spoken, "Yes.")]),
    };

    public override async ValueTask DisposeAsync()
    {
        await _root.DisposeAsync();
        await base.DisposeAsync();
    }

    private async Task SeedEmptyProjectAsync()
    {
        await using var db = await OpenDbAsync();
        db.Projects.Add(new Project
        {
            Id = Guid.NewGuid(), Title = "Test", BookTitle = "Test Book", Author = "Author",
            Filename = "book.txt", Type = BookFileType.Text,
        });
        await db.SaveChangesAsync();
    }

    private static BookContent OneChapter(params ParagraphContent[] paragraphs) =>
        new([new VolumeContent("Volume 1", [new PartContent(null, [new ChapterContent("One", [.. paragraphs])])])]);

    private Task<BookMutationReceipt> ImportAsync(params ParagraphContent[] paragraphs) => ImportAsync(OneChapter(paragraphs));

    private Task<BookMutationReceipt> ImportAsync(BookContent content) =>
        CommitAsync(new ImportBookContentMutation(_folder, content, ReplaceExisting: true));

    private async Task<BookMutationReceipt> CommitAsync(BookMutation mutation)
    {
        await using var scope = _root.CreateAsyncScope();
        var outcome = await scope.ServiceProvider.GetRequiredService<BookMutations>().CommitAsync(mutation);
        return Assert.IsType<BookMutationOutcome.Committed>(outcome).Receipt;
    }

    private async Task<ScriptFound?> ScriptFoundAsync()
    {
        await using var db = await OpenDbAsync();
        return (await db.Projects.SingleAsync()).ScriptFound;
    }

    private async Task<List<ParagraphItem>> ItemsAsync()
    {
        await using var db = await OpenDbAsync();
        return await db.ParagraphItems.Include(i => i.Character).OrderBy(i => i.Order).ToListAsync();
    }

    private async Task<List<string>> CharacterNamesAsync()
    {
        await using var db = await OpenDbAsync();
        return [.. (await db.Characters.Select(c => c.Name).ToListAsync()).Order(StringComparer.Ordinal)];
    }
}
