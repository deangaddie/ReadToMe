using System.IO.Compression;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Read2Me.Core.Configuration;
using Read2Me.Core.Models;
using Read2Me.Data;
using Read2Me.Data.Enums;
using Read2Me.Services;
using Read2Me.Services.Books;
using Read2Me.Services.UseCases;
using Read2Me.Tests.Infrastructure;
using Read2Me.Tests.Services.Books;
using Xunit;

namespace Read2Me.Tests.Services.UseCases;

/// <summary>
/// An EPUB that would unzip to too much is refused as an Invalid import, whichever way it is read (#657).
/// The limits are set low here, so the books stay small.
/// </summary>
public sealed class EpubImportLimitTests : ProjectDbTestBase
{
    private const int Megabyte = 1024 * 1024;
    private const string Chapter = "OEBPS/ch1.xhtml";

    // Every TestEpub holds these beside its chapters: mimetype, container, package and navigation document.
    private const int EntriesBesideChapters = 4;

    private readonly EpubImportOptions _limits = new();
    private readonly ServiceProvider _root;
    private readonly AsyncServiceScope _scope;

    private string BookPath => Path.Combine(FolderPath, "book.epub");

    public EpubImportLimitTests()
    {
        var services = new ServiceCollection();
        services.AddBookCommandHandlers();
        services.Configure<WorkspaceOptions>(o => o.FolderPath = TempDir);
        services.AddSingleton(Microsoft.Extensions.Options.Options.Create(_limits));
        services.AddSingleton<IProjectDbContextFactory, ProjectDbContextProvider>();
        services.AddScoped<EpubFileReader>();
        services.AddScoped<TextFileReader>();
        services.AddScoped<BookReadingService>();
        services.AddScoped<BookUseCases>();
        _root = services.BuildServiceProvider();
        _scope = _root.CreateAsyncScope();
    }

    public enum Route { Import, Reread, ManualReread }

    public static TheoryData<Route> Routes => [Route.Import, Route.Reread, Route.ManualReread];

    // ── total unzipped size ──────────────────────────────────────────────

    [Theory, MemberData(nameof(Routes))]
    public async Task UnzippedSize_OverTheLimit_IsRefused(Route route)
    {
        _limits.MaxUnzippedMegabytes = 1;
        await SeedBookAsync("<p>Text one</p>");
        PadToUnzippedSize(Megabyte + 1);

        AssertRefused(await ReadAsync(route), "unzips to more than 1 MB", "EpubImport:MaxUnzippedMegabytes");
    }

    [Theory, MemberData(nameof(Routes))]
    public async Task UnzippedSize_ExactlyAtTheLimit_IsImported(Route route)
    {
        _limits.MaxUnzippedMegabytes = 1;
        await SeedBookAsync("<p>Text one</p>");
        PadToUnzippedSize(Megabyte);

        await AssertImportedAsync(await ReadAsync(route), "Text one");
    }

    [Theory, MemberData(nameof(Routes))]
    public async Task UnzippedSizes_WhoseSumOverflows_AreRefused(Route route)
    {
        await SeedBookAsync("<p>Text one</p>");
        var zip = await File.ReadAllBytesAsync(BookPath);
        zip = ZipForgery.WithZip64UnzippedSize(zip, "OEBPS/nav.xhtml", long.MaxValue);
        zip = ZipForgery.WithZip64UnzippedSize(zip, Chapter, long.MaxValue);
        await File.WriteAllBytesAsync(BookPath, zip);
        await using (var archive = await ZipFile.OpenReadAsync(BookPath))
            Assert.True(archive.Entries.Aggregate(0L, (sum, e) => unchecked(sum + e.Length)) < Megabyte, "The forged sizes should wrap to a small sum.");

        AssertRefused(await ReadAsync(route), "unzips to more than 250 MB", "EpubImport:MaxUnzippedMegabytes");
    }

    // ── number of entries ────────────────────────────────────────────────

    [Theory, MemberData(nameof(Routes))]
    public async Task Entries_OverTheLimit_AreRefused(Route route)
    {
        _limits.MaxEntries = EntriesBesideChapters + 1;
        await SeedBookAsync("<p>Text one</p>", "<p>Text two</p>");

        AssertRefused(await ReadAsync(route), "holds more than 5 files", "EpubImport:MaxEntries");
    }

    [Theory, MemberData(nameof(Routes))]
    public async Task Entries_ExactlyAtTheLimit_AreImported(Route route)
    {
        _limits.MaxEntries = EntriesBesideChapters + 2;
        await SeedBookAsync("<p>Text one</p>", "<p>Text two</p>");

        await AssertImportedAsync(await ReadAsync(route), "Text one", "Text two");
    }

    // ── characters in one chapter file ───────────────────────────────────

    [Theory, MemberData(nameof(Routes))]
    public async Task ChapterCharacters_OverTheLimit_AreRefused(Route route)
    {
        await SeedBookAsync("<p>Text one</p>");
        var length = (await ReadChapterAsync()).Length;
        _limits.MaxChapterCharacters = length - 1;

        AssertRefused(await ReadAsync(route),
            $"more than {length - 1} characters", "EpubImport:MaxChapterCharacters");
    }

    [Theory, MemberData(nameof(Routes))]
    public async Task ChapterCharacters_ExactlyAtTheLimit_AreImported(Route route)
    {
        // Three bytes each in UTF-8: the limit counts characters, not bytes.
        await SeedBookAsync("<p>Text “one”</p>");
        _limits.MaxChapterCharacters = (await ReadChapterAsync()).Length;

        await AssertImportedAsync(await ReadAsync(route), "Text “one”");
    }

    [Theory, MemberData(nameof(Routes))]
    public async Task AChapterTheReadingOrderRepeats_IsReadOnce(Route route)
    {
        // Otherwise a tiny EPUB could have one chapter parsed any number of times, within every limit.
        await SeedBookAsync("<p>Text one</p>");
        await RepeatFirstChapterInReadingOrderAsync(times: 50);

        await AssertImportedAsync(await ReadAsync(route), "Text one");
    }

    // ── sizes that understate the data ───────────────────────────────────

    [Theory, MemberData(nameof(Routes))]
    public async Task AnUnderstatedSize_IsRefusedOnItsChecksum(Route route)
    {
        await SeedBookAsync("<p>Text one</p><p>Text two</p>");
        await UnderstateChapterAsync(forgeCrc32: false);

        var failed = Assert.IsType<BookImportOutcome.Failed>(await ReadAsync(route));

        Assert.Equal(BookImportFailure.Invalid, failed.Reason);
    }

    [Theory, MemberData(nameof(Routes))]
    public async Task AnUnderstatedSize_WithAForgedChecksum_YieldsOnlyTheDeclaredBytes(Route route)
    {
        await SeedBookAsync("<p>Text one</p><p>Text two</p>");
        await UnderstateChapterAsync(forgeCrc32: true);

        await AssertImportedAsync(await ReadAsync(route), "Text one");
    }

    // ── the defaults ─────────────────────────────────────────────────────

    public static TheoryData<string> BundledBooks =>
        [.. Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "BundledBooks"), "*.epub")
            .Select(f => Path.GetFileName(f))];

    [Theory, MemberData(nameof(BundledBooks))]
    public async Task ABundledBook_ImportsUnderTheDefaults(string file)
    {
        await SeedProjectAsync();
        File.Copy(Path.Combine(AppContext.BaseDirectory, "BundledBooks", file), BookPath);

        Assert.IsType<BookImportOutcome.Replaced>(await ReadAsync(Route.Import));
        Assert.IsType<BookImportOutcome.Replaced>(await ReadAsync(Route.ManualReread));
    }

    // ── harness ──────────────────────────────────────────────────────────

    private Task<BookImportOutcome> ReadAsync(Route route)
    {
        var sut = _scope.ServiceProvider.GetRequiredService<BookUseCases>();
        var folder = new ProjectFolderId(FolderName);
        return route is Route.ManualReread
            ? sut.ImportManuallyAsync(folder, new ManualReadOptions(
                HasVolumes: false, HasParts: false, VolumeRule: null, PartRule: null,
                ChapterRule: new SectionSplitRule(SplitDetectionMode.Prefix, "Chapter")))
            : sut.ImportAsync(folder, reread: route is Route.Reread);
    }

    private static void AssertRefused(BookImportOutcome outcome, string limit, string setting)
    {
        var failed = Assert.IsType<BookImportOutcome.Failed>(outcome);
        Assert.Equal(BookImportFailure.Invalid, failed.Reason);
        Assert.Contains(limit, failed.Message);
        Assert.Contains(setting, failed.Message);
    }

    private async Task AssertImportedAsync(BookImportOutcome outcome, params string[] texts)
    {
        Assert.IsType<BookImportOutcome.Replaced>(outcome);
        await using var db = await OpenDbAsync();
        var imported = await db.ParagraphItems.Select(i => i.Text).ToListAsync();
        Assert.Equal(string.Concat(texts), string.Concat(imported.Order(StringComparer.Ordinal)));
    }

    private async Task SeedBookAsync(params string[] chapterBodies)
    {
        await SeedProjectAsync();
        TestEpub.Write(BookPath, """<ol><li><a href="ch1.xhtml">One</a></li></ol>""",
            [.. chapterBodies.Select((body, i) => ($"ch{i + 1}.xhtml", body))]);
    }

    private async Task SeedProjectAsync()
    {
        await using var db = await OpenDbAsync();
        db.Projects.Add(new Data.Entities.Project
        {
            Id = Guid.NewGuid(),
            Title = "Test",
            BookTitle = "Test Book",
            Author = "Author",
            Filename = "book.epub",
            Type = BookFileType.Epub,
        });
        await db.SaveChangesAsync();
    }

    /// <summary>Adds a file no manifest names, sized to bring the whole EPUB to <paramref name="total"/> bytes.</summary>
    private void PadToUnzippedSize(long total)
    {
        long unpadded;
        using (var zip = ZipFile.OpenRead(BookPath))
            unpadded = zip.Entries.Sum(e => e.Length);
        using var padded = ZipFile.Open(BookPath, ZipArchiveMode.Update);
        using var stream = padded.CreateEntry("padding.bin").Open();
        stream.Write(new byte[total - unpadded]);
    }

    private async Task RepeatFirstChapterInReadingOrderAsync(int times)
    {
        const string package = "OEBPS/content.opf";
        const string itemRef = """<itemref idref="c0"/>""";
        await using var zip = await ZipFile.OpenAsync(BookPath, ZipArchiveMode.Update);
        string opf;
        using (var reader = new StreamReader(zip.GetEntry(package)!.Open()))
            opf = await reader.ReadToEndAsync();
        Assert.Contains(itemRef, opf);
        zip.GetEntry(package)!.Delete();
        await using var writer = new StreamWriter(zip.CreateEntry(package).Open());
        await writer.WriteAsync(opf.Replace(itemRef, string.Concat(Enumerable.Repeat(itemRef, times))));
    }

    private async Task<string> ReadChapterAsync()
    {
        await using var zip = await ZipFile.OpenReadAsync(BookPath);
        using var reader = new StreamReader(zip.GetEntry(Chapter)!.Open());
        return await reader.ReadToEndAsync();
    }

    /// <summary>Declares the chapter to end after its first paragraph, though the data goes on.</summary>
    private async Task UnderstateChapterAsync(bool forgeCrc32)
    {
        var chapter = await ReadChapterAsync();
        var declared = Encoding.UTF8.GetBytes(chapter[..(chapter.IndexOf("</p>", StringComparison.Ordinal) + 4)]);

        var zip = await File.ReadAllBytesAsync(BookPath);
        ZipForgery.SetUnzippedSize(zip, Chapter, (uint)declared.Length);
        if (forgeCrc32)
            ZipForgery.SetCrc32(zip, Chapter, Crc32Of(declared));
        await File.WriteAllBytesAsync(BookPath, zip);
    }

    private static uint Crc32Of(byte[] data)
    {
        using var file = new MemoryStream();
        using (var zip = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var stream = zip.CreateEntry("data").Open();
            stream.Write(data);
        }
        using var written = new ZipArchive(file, ZipArchiveMode.Read);
        return written.GetEntry("data")!.Crc32;
    }

    public override async ValueTask DisposeAsync()
    {
        await _scope.DisposeAsync();
        await _root.DisposeAsync();
        await base.DisposeAsync();
    }
}
