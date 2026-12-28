using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Read2Me.Core.IO;
using Read2Me.Core.Models;
using Read2Me.Data;
using Read2Me.Data.Enums;
using Read2Me.Services;
using Read2Me.Services.Books;
using Read2Me.Tests.Services.Books;
using Xunit;

namespace Read2Me.Tests.Services;

// Maps any folder name to a fixed real directory on disk so the service finds the DB and files.
file sealed class FixedPathFileSystem(string fixedPath) : IFileSystem
{
    public string WorkspacePath => fixedPath;
    public IReadOnlyList<string> ListProjectFolders() => [];
    public IReadOnlyList<FileEntry> ListFiles(string directoryPath, string searchPattern) => [];
    public bool ProjectFolderExists(string name) => true;
    public string GetProjectFolderPath(string name) => fixedPath;
    public void CreateProjectFolder(string name) { }
    public void DeleteProjectFolder(string name) { }
    public bool FileExists(string path) => File.Exists(path);
    public Stream OpenRead(string path) => File.OpenRead(path);
    public void EnsureDirectory(string path) => Directory.CreateDirectory(path);
    public void DeleteFile(string path) => File.Delete(path);
    public void MoveFile(string sourcePath, string destinationPath) => File.Move(sourcePath, destinationPath, overwrite: true);
    public async Task WriteFileAsync(string path, Stream source)
    {
        await using var f = File.Create(path);
        await source.CopyToAsync(f);
    }

    public Task WriteAllLinesAsync(string path, System.Collections.Generic.IEnumerable<string> lines) => File.WriteAllLinesAsync(path, lines);
}

public class BookReadingServiceManualTests : IAsyncDisposable
{
    private readonly string _tempDir;
    private readonly string _dbPath;
    private readonly ProjectDbSession _session;
    private readonly BookReadingService _sut;
    private const string FolderName = "test";

    public BookReadingServiceManualTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"Read2MeManualTest_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);

        _dbPath = Path.Combine(_tempDir, "project.db");
        var options = new DbContextOptionsBuilder<ProjectDbContext>()
            .UseSqlite($"Data Source={_dbPath};Pooling=false")
            .Options;
        using var db = new ProjectDbContext(options);
        db.Database.Migrate();

        _session = new ProjectDbSession(
            new FixedPathFileSystem(_tempDir),
            new ProjectDbContextProvider(),
            NullLogger<ProjectDbSession>.Instance);

        _sut = new BookReadingService(
            _session,
            new EpubFileReader(Options.Create(new EpubImportOptions()), NullLogger<EpubFileReader>.Instance),
            new TextFileReader(NullLogger<TextFileReader>.Instance),
            NullLogger<BookReadingService>.Instance);
    }

    public async ValueTask DisposeAsync()
    {
        await _session.DisposeAsync();
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    private Task<ProjectDbContext> OpenFreshDbAsync()
    {
        var options = new DbContextOptionsBuilder<ProjectDbContext>()
            .UseSqlite($"Data Source={_dbPath};Pooling=false")
            .Options;
        return Task.FromResult(new ProjectDbContext(options));
    }

    private async Task SeedDbProjectAsync(string filename, BookFileType type)
    {
        await using var db = await OpenFreshDbAsync();
        db.Projects.Add(new Data.Entities.Project
        {
            Id = Guid.NewGuid(),
            Title = "Test Book",
            Filename = filename,
            Type = type,
        });
        await db.SaveChangesAsync();
    }

    // ── split rules and scripts ──────────────────────────────────────────────

    private const string Scene =
        "JACK. One.\n\nPARTRIDGE. Two\nand PARTLY three.\n\nJACK. Four.\n\nPARTRIDGE. Five.\n\nJACK. Six.\n\nPARTRIDGE. Seven.";

    private static ManualReadOptions ChapterPrefix(string prefix) => new(HasVolumes: false, HasParts: false,
        VolumeRule: null, PartRule: null, ChapterRule: new SectionSplitRule(SplitDetectionMode.Prefix, prefix));

    private async Task<List<ChapterContent>> SplitAsync(string prefix) =>
        Assert.Single(Assert.Single((await _sut.ReadBookManuallyAsync(FolderName, ChapterPrefix(prefix))).Volumes).Parts).Chapters;

    [Fact]
    public async Task ReadManually_TextFile_FindsAScriptBeforeItSplits()
    {
        // Neither scene is a script on its own, and "Part" is how PARTRIDGE starts.
        await File.WriteAllTextAsync(Path.Combine(_tempDir, "book.txt"),
            "Part 1\n\nJACK. One.\n\nPARTRIDGE. Two\npartly three.\n\nJACK. Four.\n\nPart 2\nA garden,\nin June.\n\nPARTRIDGE. Five.\n\nJACK. Six.");
        await SeedDbProjectAsync("book.txt", BookFileType.Text);

        var chapters = await SplitAsync("Part");

        Assert.Equal(["Part 1", "Part 2"], chapters.Select(c => c.Title));
        Assert.Equal(["JACK.", "PARTRIDGE.", "JACK."], chapters[0].Paragraphs.Select(p => p.Script?.Label));
        Assert.Equal("Two partly three.", chapters[0].Paragraphs[1].Script!.Parts[0].Text);
        // The heading had no blank line after it.
        Assert.Equal([null, "PARTRIDGE.", "JACK."], chapters[1].Paragraphs.Select(p => p.Script?.Label));
        Assert.Equal("A garden, in June.", chapters[1].Paragraphs[0].Text);
    }

    [Fact]
    public async Task ReadManually_Epub_FindsScriptsInEachChapterAndNeverSplitsAtASpeech()
    {
        var scene = string.Concat(Scene.Split("\n\n").Select(p => $"<p>{p}</p>"));
        TestEpub.Write(Path.Combine(_tempDir, "book.epub"), """<ol><li><a href="ch1.xhtml">One</a></li></ol>""",
            ("ch1.xhtml", $"<p>Part 1</p>{scene}<p>Part 2</p><p>JACK. Good night.</p><p>It was late.</p>"));
        await SeedDbProjectAsync("book.epub", BookFileType.Epub);

        var chapters = await SplitAsync("Part");

        Assert.Equal(["Part 1", "Part 2"], chapters.Select(c => c.Title));
        Assert.Equal(6, chapters[0].Paragraphs.Count(p => p.Script is not null));
        // One line is no script, whatever the chapter before it was.
        Assert.All(chapters[1].Paragraphs, p => Assert.Null(p.Script));
    }

    /// <summary>With detection off a script line is any other line, so a rule may split at it too.</summary>
    [Theory]
    [InlineData(BookFileType.Epub)]
    [InlineData(BookFileType.Text)]
    public async Task WithDetectionOff_NeitherReadFindsAScript(BookFileType type)
    {
        const string text = $"Part 1\n\n{Scene}";
        var file = type is BookFileType.Epub ? "book.epub" : "book.txt";
        if (type is BookFileType.Epub)
            TestEpub.Write(Path.Combine(_tempDir, file), """<ol><li><a href="ch1.xhtml">One</a></li></ol>""",
                ("ch1.xhtml", string.Concat(text.Split("\n\n").Select(p => $"<p>{p}</p>"))));
        else
            await File.WriteAllTextAsync(Path.Combine(_tempDir, file), text);
        await SeedDbProjectAsync(file, type);
        await using (var db = await OpenFreshDbAsync())
            await db.Projects.ExecuteUpdateAsync(s => s.SetProperty(p => p.ScriptDetectionOff, true), TestContext.Current.CancellationToken);

        var automatic = (await _sut.ReadBookAsync(FolderName, cancellationToken: TestContext.Current.CancellationToken)).Content;
        var manual = await SplitAsync("Part");

        Assert.All(automatic.Volumes.SelectMany(v => v.Parts).SelectMany(p => p.Chapters).Concat(manual).SelectMany(c => c.Paragraphs),
            p => Assert.Null(p.Script));
        Assert.True(manual.Count > 1, "PARTRIDGE. matches the prefix");

        // An import that says so overrides the setting.
        var asked = (await _sut.ReadBookAsync(FolderName, detectScripts: true, TestContext.Current.CancellationToken)).Content;
        Assert.Equal(6, asked.Volumes.SelectMany(v => v.Parts).SelectMany(p => p.Chapters).SelectMany(c => c.Paragraphs).Count(p => p.Script is not null));
    }

    [Fact]
    public async Task ReadManually_TextFile_FollowsTheRulesAndNotTheActs()
    {
        await File.WriteAllTextAsync(Path.Combine(_tempDir, "book.txt"),
            $"A Comedy\n\nACT I\n\nSCENE I\n\n{Scene}\n\nSCENE II\n\n{Scene}\n\nACT II\n\nSCENE I\n\n{Scene}\n\nACT III\n\nSCENE I\n\nJACK. Eight.");
        await SeedDbProjectAsync("book.txt", BookFileType.Text);

        var book = await _sut.ReadBookManuallyAsync(FolderName, new ManualReadOptions(HasVolumes: false, HasParts: true,
            VolumeRule: null, PartRule: new(SplitDetectionMode.Prefix, "ACT"), ChapterRule: new(SplitDetectionMode.Prefix, "SCENE")));

        // An act with one speech is a part too.
        Assert.Equal(
            ["-: -", "ACT I: SCENE I, SCENE II", "ACT II: SCENE I", "ACT III: SCENE I"],
            Assert.Single(book.Volumes).Parts.Select(p => $"{p.Title ?? "-"}: {string.Join(", ", p.Chapters.Select(c => c.Title ?? "-"))}"));
    }

    /// <summary>A rule sees every printed line, as it does in a file without a script.</summary>
    [Fact]
    public async Task ReadManually_TextFile_SplitsAtEveryHeadingInABlock()
    {
        await File.WriteAllTextAsync(Path.Combine(_tempDir, "book.txt"),
            $"ACT I\nSCENE I\nThe hall.\n\n{Scene}\n\nACT II\nSCENE I\nThe garden,\nin June.\n\n{Scene}\n\n* * *\nSCENE II\nThe garden.\n\n{Scene}");
        await SeedDbProjectAsync("book.txt", BookFileType.Text);

        var book = await _sut.ReadBookManuallyAsync(FolderName, new ManualReadOptions(HasVolumes: false, HasParts: true,
            VolumeRule: null, PartRule: new(SplitDetectionMode.Prefix, "ACT"), ChapterRule: new(SplitDetectionMode.Prefix, "SCENE")));

        Assert.Equal(["ACT I: SCENE I", "ACT II: SCENE I, SCENE II"],
            Assert.Single(book.Volumes).Parts.Select(p => $"{p.Title}: {string.Join(", ", p.Chapters.Select(c => c.Title))}"));
        var garden = book.Volumes[0].Parts[1].Chapters;
        Assert.Equal("The garden, in June.", garden[0].Paragraphs[0].Text);
        Assert.Equal("* * *", garden[0].Paragraphs[^1].Text);
        Assert.Equal("The garden.", garden[1].Paragraphs[0].Text);
    }

    // No line of these files matches the rule, so all the text comes back as one chapter.
    private async Task<List<string>> ReadUnsplitAsync()
    {
        var book = await _sut.ReadBookManuallyAsync(FolderName, new ManualReadOptions(HasVolumes: false, HasParts: false,
            VolumeRule: null, PartRule: null, ChapterRule: new SectionSplitRule(SplitDetectionMode.Prefix, "Epilogue")));
        return [.. Assert.Single(Assert.Single(Assert.Single(book.Volumes).Parts).Chapters).Paragraphs.Select(p => p.Text)];
    }

    // ── a text file ──────────────────────────────────────────────────────────

    [Fact]
    public async Task ReadManually_TextFile_ReturnsNonEmptyLines()
    {
        var textFile = Path.Combine(_tempDir, "book.txt");
        await File.WriteAllTextAsync(textFile, "Line one\n\nLine two\nLine three\n");

        await SeedDbProjectAsync("book.txt", BookFileType.Text);

        var lines = await ReadUnsplitAsync();

        Assert.Equal(3, lines.Count);
        Assert.Equal("Line one", lines[0]);
        Assert.Equal("Line two", lines[1]);
        Assert.Equal("Line three", lines[2]);
    }

    [Fact]
    public async Task ReadManually_TextFile_ChapterNumberLines_Preserved()
    {
        var textFile = Path.Combine(_tempDir, "book.txt");
        await File.WriteAllTextAsync(textFile, "1\nFirst chapter content.\n2\nSecond chapter content.\n");

        await SeedDbProjectAsync("book.txt", BookFileType.Text);

        var lines = await ReadUnsplitAsync();

        Assert.Equal(4, lines.Count);
        Assert.Equal("1", lines[0]);
        Assert.Equal("2", lines[2]);
    }

    // ── an epub ──────────────────────────────────────────────────────────────

    [Fact]
    public async Task ReadManually_Epub_ParsesTheHtmlAndLeavesOutTheNavigationDocument()
    {
        TestEpub.Write(Path.Combine(_tempDir, "book.epub"),
            """<ol><li><a href="ch1.xhtml">One</a></li></ol>""",
            ("ch1.xhtml", "<p>Don&#8217;t</p><ul><li>First item</li><li>Second item</li></ul>"));
        await SeedDbProjectAsync("book.epub", BookFileType.Epub);

        var lines = await ReadUnsplitAsync();

        Assert.Equal(["Don\u2019t", "First item", "Second item"], lines);
    }
}
