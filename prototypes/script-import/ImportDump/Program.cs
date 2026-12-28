// Throwaway (#673): runs the real import on each file in a temporary workspace and writes what the Book then holds.
//   ImportDump <outDir> <book file>...
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Read2Me.Core.Configuration;
using Read2Me.Core.Models;
using Read2Me.Data;
using Read2Me.Data.Entities;
using Read2Me.Data.Enums;
using Read2Me.Services;
using Read2Me.Services.Books;
using Read2Me.Services.UseCases;

if (args[0] == "--sweep")
{
    // ImportDump --sweep <book file>...  Reads each book once, then tries looser and stricter numbers on all of them.
    var logs = Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance;
    var services = new ServiceCollection();
    services.AddLogging();
    services.AddSingleton(Options.Create(new EpubImportOptions()));
    services.AddScoped<EpubFileReader>();
    services.AddScoped<TextFileReader>();
    await using var root = services.BuildServiceProvider();
    var books = new System.Collections.Concurrent.ConcurrentBag<(string Name, List<ChapterContent> Chapters)>();
    await Parallel.ForEachAsync(args[1..], new ParallelOptions { MaxDegreeOfParallelism = 4 }, async (file, ct) =>
    {
        var content = file.EndsWith(".epub") ? (await root.GetRequiredService<EpubFileReader>().ReadAsync(file, ct)).Content
            : await root.GetRequiredService<TextFileReader>().ReadAsync(file, ct);
        books.Add((Path.GetFileName(file), [.. content.Volumes.SelectMany(v => v.Parts).SelectMany(p => p.Chapters)]));
    });
    (int Gap, int Speeches, int Returns, int Weak)[] trials =
        [(8, 5, 2, 75), (8, 4, 2, 75), (8, 5, 1, 75), (8, 4, 1, 75), (8, 3, 1, 75), (20, 5, 2, 75), (4, 5, 2, 75), (2, 5, 2, 75), (8, 8, 4, 75), (8, 5, 2, 60), (8, 5, 2, 58), (8, 5, 2, 56), (8, 5, 2, 54), (8, 5, 2, 52), (8, 5, 2, 50), (8, 5, 2, 90)];
    foreach (var t in trials)
    {
        (ScriptDetector.MaxGap, ScriptDetector.MinSpeeches, ScriptDetector.MinReturns, ScriptDetector.WeakShare) = t;
        Console.WriteLine($"== gap {t.Gap}, speeches {t.Speeches}, returns {t.Returns}, weak share {t.Weak}%");
        foreach (var (name, chapters) in books.OrderBy(b => b.Name, StringComparer.Ordinal))
        {
            var found = new List<string>();
            foreach (var ch in chapters) ScriptDetector.Apply(ch.Paragraphs, m => found.Add($"[{ch.Title}] {m}"));
            var speeches = found.Sum(f => int.Parse(System.Text.RegularExpressions.Regex.Match(f, @"\] (\d+) speeches").Groups[1].Value));
            Console.WriteLine($"{name}: {speeches} speeches, {found.Count} sections");
            if (t == trials[0] || speeches < 60) foreach (var f in found.Take(12)) Console.WriteLine("    " + f);
        }
    }
    return 0;
}

if (args[0] == "--openings") { await Directions.OpeningsAsync(args[1..]); return 0; }
if (args[0] == "--sort") { Directions.Sort(args[1..]); return 0; }

var outDir = Path.GetFullPath(args[0]);
Directory.CreateDirectory(outDir);
var failed = false;
await Parallel.ForEachAsync(args[1..], new ParallelOptions { MaxDegreeOfParallelism = 4 }, async (file, _) =>
{
    try
    {
        var (text, counts) = await DumpAsync(Path.GetFullPath(file));
        await File.WriteAllTextAsync(Path.Combine(outDir, Path.GetFileName(file) + ".dump"), text, new UTF8Encoding(false));
        Console.WriteLine($"{Path.GetFileName(file)}: {counts}");
    }
    catch (Exception e) { failed = true; Console.Error.WriteLine($"FAILED {file}: {e}"); }
});
return failed ? 2 : 0;

static async Task<(string Text, string Counts)> DumpAsync(string file)
{
    var workspace = Path.Combine(Path.GetTempPath(), "r2m-import-dump-" + Guid.NewGuid().ToString("N"));
    var folder = Path.Combine(workspace, "book");
    Directory.CreateDirectory(folder);
    try
    {
        File.Copy(file, Path.Combine(folder, Path.GetFileName(file)));

        // Pooling off, so the temporary folder can be deleted.
        ProjectDbContext Open() => new(new DbContextOptionsBuilder<ProjectDbContext>()
            .UseSqlite($"Data Source={Path.Combine(folder, "project.db")};Pooling=false").Options);

        await using (var db = Open())
        {
            await db.Database.MigrateAsync();
            db.Projects.Add(new Project
            {
                Id = Guid.NewGuid(), Title = "Book", BookTitle = "Book", Author = "Author",
                Filename = Path.GetFileName(file),
                Type = Path.GetExtension(file) is ".epub" ? BookFileType.Epub : BookFileType.Text,
            });
            await db.SaveChangesAsync();
        }

        var services = new ServiceCollection();
        services.AddBookCommandHandlers();
        services.Configure<WorkspaceOptions>(o => o.FolderPath = workspace);
        services.AddSingleton(Options.Create(new EpubImportOptions()));
        services.AddSingleton<IProjectDbContextFactory, ProjectDbContextProvider>();
        services.AddScoped<EpubFileReader>();
        services.AddScoped<TextFileReader>();
        services.AddScoped<BookReadingService>();
        services.AddScoped<BookUseCases>();
        await using (var root = services.BuildServiceProvider())
        await using (var scope = root.CreateAsyncScope())
        {
            var outcome = await scope.ServiceProvider.GetRequiredService<BookUseCases>()
                .ImportAsync(new ProjectFolderId("book"), reread: false);
            if (outcome is not BookImportOutcome.Replaced) throw new InvalidOperationException(outcome.ToString());
        }

        await using var read = Open();
        return await RenderAsync(read);
    }
    finally
    {
        try { Directory.Delete(workspace, recursive: true); } catch (IOException) { }
    }
}

static async Task<(string, string)> RenderAsync(ProjectDbContext db)
{
    var characters = await db.Characters.AsNoTracking().ToDictionaryAsync(c => c.Id);
    var volumes = (await db.Volumes.AsNoTracking().ToListAsync()).OrderBy(x => x.Order, StringComparer.Ordinal);
    var parts = (await db.Parts.AsNoTracking().ToListAsync()).OrderBy(x => x.Order, StringComparer.Ordinal).ToLookup(x => x.VolumeId);
    var chapters = (await db.Chapters.AsNoTracking().ToListAsync()).OrderBy(x => x.Order, StringComparer.Ordinal).ToLookup(x => x.PartId);
    var paragraphs = (await db.Paragraphs.AsNoTracking().ToListAsync()).OrderBy(x => x.Order, StringComparer.Ordinal).ToLookup(x => x.ChapterId);
    var items = (await db.ParagraphItems.AsNoTracking().ToListAsync()).OrderBy(x => x.Order, StringComparer.Ordinal).ToLookup(x => x.ParagraphId);

    var sb = new StringBuilder();
    int partCount = 0, chapterCount = 0, paragraphCount = 0, itemCount = 0, unassigned = 0;
    foreach (var c in characters.Values.OrderBy(c => c.Name, StringComparer.Ordinal))
        sb.Append($"@ {c.Name}{Extras(db, c, "Name")}\n");
    foreach (var v in volumes)
    {
        sb.Append($"# {Flat(v.Title)}{Extras(db, v, "Title")}\n");
        foreach (var p in parts[v.Id])
        {
            partCount++;
            sb.Append($"## {Flat(p.Title)}{Extras(db, p, "Title")}\n");
            foreach (var ch in chapters[p.Id])
            {
                chapterCount++;
                sb.Append($"### {Flat(ch.Title)}{Extras(db, ch, "Title")}\n");
                foreach (var para in paragraphs[ch.Id])
                {
                    paragraphCount++;
                    sb.Append($"P{Extras(db, para)}\n");
                    foreach (var i in items[para.Id])
                    {
                        itemCount++;
                        if (i.CharacterId is null) unassigned++;
                        var speaker = i.CharacterId is { } id ? characters[id].Name : "?";
                        sb.Append($"\t{i.ItemType}\t{speaker}\t{Flat(i.Text)}{Extras(db, i, "ItemType", "Text")}\n");
                    }
                }
            }
        }
    }
    return (sb.ToString(), $"{partCount} parts, {chapterCount} chapters, {paragraphCount} paragraphs, {itemCount} items, {unassigned} without a speaker");
}

static string Flat(string? s) => s is null ? "<null>" : s.Replace("\\", "\\\\").Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t");

// Every other stored value that is not empty, so a column added later shows up here without changing this tool.
static string Extras(ProjectDbContext db, object entity, params string[] shown)
{
    var entry = db.Entry(entity);
    var values = entry.Metadata.GetProperties()
        .Where(p => !p.IsKey() && !p.IsForeignKey() && !p.IsShadowProperty() && p.Name != "Order" && !shown.Contains(p.Name))
        .OrderBy(p => p.Name, StringComparer.Ordinal)
        .Select(p => (p.Name, Value: entry.Property(p.Name).CurrentValue, p.ClrType))
        .Where(x => x.Value is not null && x.Value is not "" && x.Value is not DateTime and not DateTimeOffset
            && !(x.ClrType.IsValueType && x.Value.Equals(Activator.CreateInstance(x.ClrType))))
        .Select(x => $"{x.Name}={Flat(x.Value!.ToString())}").ToList();
    return values.Count == 0 ? "" : "\t{" + string.Join("; ", values) + "}";
}
