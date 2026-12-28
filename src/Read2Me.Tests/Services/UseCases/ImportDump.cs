using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;
using Read2Me.Core.Configuration;
using Read2Me.Core.Models;
using Read2Me.Data;
using Read2Me.Data.Entities;
using Read2Me.Data.Enums;
using Read2Me.Services;
using Read2Me.Services.Books;
using Read2Me.Services.UseCases;

namespace Read2Me.Tests.Services.UseCases;

/// <summary>
/// Everything an import stored, as text without ids and order keys: first the book itself (Project row,
/// characters, volumes and parts, rows of any other table), then one section per chapter.
/// </summary>
internal sealed record ImportDump(IReadOnlyList<ImportDump.Section> Sections)
{
    /// <param name="Title">The chapter title, or a fixed label for the book itself, whose counts are 0.</param>
    /// <param name="Text">Every stored value, one row per line.</param>
    internal sealed record Section(string Title, int Paragraphs, int Items, string Text)
    {
        /// <summary>The baseline line. Without the title it holds nothing readable from the book.</summary>
        public string Digest(bool withTitle)
        {
            var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Text)))[..16];
            return $"{hash}\t{Paragraphs}\t{Items}" + (withTitle ? $"\t{Title}" : "");
        }
    }

    public string FullText => string.Concat(Sections.Select(s => s.Text));

    public List<string> Digests(bool withTitles) => [.. Sections.Select(s => s.Digest(withTitles))];

    /// <summary>
    /// Imports a copy of the file through the real import, in a workspace of its own. With
    /// <paramref name="splitRules"/> it is the reread with split rules instead.
    /// </summary>
    public static async Task<ImportDump> OfFileAsync(string file, ManualReadOptions? splitRules = null)
    {
        const string folderName = "book";
        var workspace = Path.Combine(Path.GetTempPath(), "Read2MeTests_" + Guid.NewGuid().ToString("N"));
        var folder = Path.Combine(workspace, folderName);
        Directory.CreateDirectory(folder);
        try
        {
            // The names a new project gives its source file.
            var (type, source) = Path.GetExtension(file).ToLowerInvariant() switch
            {
                ".epub" => (BookFileType.Epub, "source.epub"),
                ".fountain" => (BookFileType.Fountain, "source.fountain"),
                _ => (BookFileType.Text, "source.txt"),
            };
            File.Copy(file, Path.Combine(folder, source));

            // Pooling off, so the folder can be deleted.
            ProjectDbContext Open() => new(new DbContextOptionsBuilder<ProjectDbContext>()
                .UseSqlite($"Data Source={Path.Combine(folder, "project.db")};Pooling=false").Options);

            await using (var db = Open())
            {
                await db.Database.MigrateAsync();
                db.Projects.Add(new Project
                {
                    Id = Guid.NewGuid(), Title = "Book", BookTitle = "Book", Author = "Author",
                    Filename = source, Type = type,
                });
                await db.SaveChangesAsync();
            }

            var services = new ServiceCollection();
            services.AddBookCommandHandlers();
            services.Configure<WorkspaceOptions>(o => o.FolderPath = workspace);
            services.AddSingleton<IProjectDbContextFactory, ProjectDbContextProvider>();
            services.AddScoped<EpubFileReader>();
            services.AddScoped<TextFileReader>();
            services.AddScoped<BookReadingService>();
            services.AddScoped<BookUseCases>();
            await using (var root = services.BuildServiceProvider())
            await using (var scope = root.CreateAsyncScope())
            {
                var useCases = scope.ServiceProvider.GetRequiredService<BookUseCases>();
                var outcome = splitRules is null
                    ? await useCases.ImportAsync(new ProjectFolderId(folderName))
                    : await useCases.ImportManuallyAsync(new ProjectFolderId(folderName), splitRules);
                if (outcome is not BookImportOutcome.Replaced)
                    throw new InvalidOperationException($"The import did not commit: {outcome}");
            }

            await using var read = Open();
            return await OfBookAsync(read);
        }
        finally
        {
            try { Directory.Delete(workspace, recursive: true); }
            catch (IOException) { /* best effort */ }
        }
    }

    /// <summary>Reads a Book back. Give it a fresh context: it tracks what it loads, for the shadow columns.</summary>
    public static async Task<ImportDump> OfBookAsync(ProjectDbContext db)
    {
        // Nothing is written here, and Entry() would otherwise scan every loaded row for changes, once per row.
        db.ChangeTracker.AutoDetectChangesEnabled = false;
        var characters = await db.Characters.ToDictionaryAsync(c => c.Id);
        var projects = await db.Projects.ToListAsync();
        var volumes = InOrder(await db.Volumes.ToListAsync(), v => v.Order);
        var parts = InOrder(await db.Parts.ToListAsync(), p => p.Order).ToLookup(p => p.VolumeId);
        var chapters = InOrder(await db.Chapters.ToListAsync(), c => c.Order).ToLookup(c => c.PartId);
        var paragraphs = InOrder(await db.Paragraphs.ToListAsync(), p => p.Order).ToLookup(p => p.ChapterId);
        var items = InOrder(await db.ParagraphItems.ToListAsync(), i => i.Order).ToLookup(i => i.ParagraphId);

        var book = new StringBuilder();
        var sections = new List<Section>();

        foreach (var p in projects) book.Append($"project{Values(p)}\n");
        foreach (var c in characters.Values.OrderBy(c => c.Name, StringComparer.Ordinal))
            book.Append($"character\t{Escape(c.Name)}{Values(c, nameof(c.Name))}\n");
        await AppendOtherTablesAsync();

        foreach (var v in volumes)
        {
            book.Append($"volume\t{Escape(v.Title)}{Values(v, nameof(v.Title))}\n");
            foreach (var p in parts[v.Id])
            {
                book.Append($"part\t{Escape(p.Title)}\t{chapters[p.Id].Count()} chapters{Values(p, nameof(p.Title))}\n");
                foreach (var c in chapters[p.Id]) sections.Add(ChapterSection(c));
            }
        }

        return new ImportDump([
            // No totals: this line should differ only when something outside the chapters does.
            new Section("(the book itself)", 0, 0, book.ToString()),
            .. sections]);

        Section ChapterSection(Chapter chapter)
        {
            var text = new StringBuilder($"chapter\t{Escape(chapter.Title)}{Values(chapter, nameof(chapter.Title))}\n");
            int paragraphCount = 0, itemCount = 0;
            foreach (var paragraph in paragraphs[chapter.Id])
            {
                paragraphCount++;
                text.Append($"paragraph{Values(paragraph)}\n");
                foreach (var i in items[paragraph.Id])
                {
                    itemCount++;
                    var speaker = i.CharacterId is { } id ? Escape(characters[id].Name) : "?";
                    text.Append($"\t{i.ItemType}\t{speaker}\t{Escape(i.Text)}")
                        .Append(Values(i, nameof(i.ItemType), nameof(i.CharacterId), nameof(i.Text))).Append('\n');
                }
            }
            return new Section(Escape(chapter.Title), paragraphCount, itemCount, text.ToString());
        }

        // An import fills none of these today; one that starts to shows up here.
        async Task AppendOtherTablesAsync()
        {
            Type[] shown = [typeof(Project), typeof(Character), typeof(Volume), typeof(Part), typeof(Chapter),
                typeof(Paragraph), typeof(ParagraphItem)];
            foreach (var type in db.Model.GetEntityTypes().Select(t => t.ClrType).Except(shown)
                         .OrderBy(t => t.Name, StringComparer.Ordinal))
            {
                var set = (IQueryable<object>)typeof(DbContext).GetMethod(nameof(DbContext.Set), [])!
                    .MakeGenericMethod(type).Invoke(db, null)!;
                foreach (var row in (await set.ToListAsync()).Select(r => Values(r)).Order(StringComparer.Ordinal))
                    book.Append($"{type.Name}{row}\n");
            }
        }

        // Every stored value that is not empty or at its default, so a column added later shows up by itself.
        string Values(object entity, params string[] shown)
        {
            var entry = db.Entry(entity);
            var fresh = Activator.CreateInstance(entity.GetType())!;
            var values = entry.Metadata.GetProperties()
                .Where(p => p.Name != "Order" && !shown.Contains(p.Name) && !IsId(p))
                .OrderBy(p => p.Name, StringComparer.Ordinal)
                .Select(p => (p.Name, Value: entry.Property(p.Name).CurrentValue, Default: p.PropertyInfo?.GetValue(fresh)))
                .Where(x => x.Value is not (null or "") && !x.Value.Equals(x.Default))
                .Select(x => $"{x.Name}={Format(x.Value!)}")
                .ToList();
            return values.Count == 0 ? "" : "\t{" + string.Join("; ", values) + "}";
        }

        string Format(object value) => value switch
        {
            // An id differs on every run, so only what it points at counts.
            Guid id => characters.TryGetValue(id, out var c) ? Escape(c.Name) : "(set)",
            DateTime or DateTimeOffset => "(set)",
            byte[] bytes => Convert.ToHexStringLower(bytes),
            _ => Escape(Convert.ToString(value, CultureInfo.InvariantCulture)),
        };
    }

    // A row's own id, and the link to its parent, which the nesting already shows.
    private static bool IsId(IReadOnlyProperty property) =>
        property.ClrType == typeof(Guid) && (property.IsKey() || property.IsForeignKey());

    private static List<T> InOrder<T>(List<T> rows, Func<T, string> order) =>
        [.. rows.OrderBy(order, StringComparer.Ordinal)];

    private static string Escape(string? text) => text is null
        ? "<null>"
        : text.Replace("\\", "\\\\").Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t");
}
