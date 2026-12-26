using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Read2Me.Core.IO;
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

public class BookReadingServiceFlattenTests : IAsyncDisposable
{
    private readonly string _tempDir;
    private readonly string _dbPath;
    private readonly ProjectDbSession _session;
    private readonly BookReadingService _sut;
    private const string FolderName = "test";

    public BookReadingServiceFlattenTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"Read2MeFlattenTest_{Guid.NewGuid():N}");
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

    // ── FlattenFromFileAsync (text file) ─────────────────────────────────────

    [Fact]
    public async Task FlattenFromFile_TextFile_ReturnsNonEmptyLines()
    {
        var textFile = Path.Combine(_tempDir, "book.txt");
        await File.WriteAllTextAsync(textFile, "Line one\n\nLine two\nLine three\n");

        await SeedDbProjectAsync("book.txt", BookFileType.Text);

        var lines = await _sut.FlattenFromFileAsync(FolderName);

        Assert.Equal(3, lines.Count);
        Assert.Equal("Line one", lines[0]);
        Assert.Equal("Line two", lines[1]);
        Assert.Equal("Line three", lines[2]);
    }

    [Fact]
    public async Task FlattenFromFile_TextFile_ChapterNumberLines_Preserved()
    {
        var textFile = Path.Combine(_tempDir, "book.txt");
        await File.WriteAllTextAsync(textFile, "1\nFirst chapter content.\n2\nSecond chapter content.\n");

        await SeedDbProjectAsync("book.txt", BookFileType.Text);

        var lines = await _sut.FlattenFromFileAsync(FolderName);

        Assert.Equal(4, lines.Count);
        Assert.Equal("1", lines[0]);
        Assert.Equal("2", lines[2]);
    }

    // ── FlattenFromFileAsync (epub) ──────────────────────────────────────────

    [Fact]
    public async Task FlattenFromFile_Epub_ParsesTheHtmlAndLeavesOutTheNavigationDocument()
    {
        TestEpub.Write(Path.Combine(_tempDir, "book.epub"),
            """<ol><li><a href="ch1.xhtml">One</a></li></ol>""",
            ("ch1.xhtml", "<p>Don&#8217;t</p><ul><li>First item</li><li>Second item</li></ul>"));
        await SeedDbProjectAsync("book.epub", BookFileType.Epub);

        var lines = await _sut.FlattenFromFileAsync(FolderName);

        Assert.Equal(["Don\u2019t", "First item", "Second item"], lines);
    }
}
