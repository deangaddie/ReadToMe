using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Read2Me.Data;
using Read2Me.Data.Entities;

namespace Read2Me.TestUtils
{
    /// <summary>
    /// The project schema before the latest migration, for tests that play an older build's files
    /// (ADR 0016, "Snapshots"). History's chunks only fit both schemas while the latest migration
    /// leaves every state table alone, so <see cref="MigrationId"/> fails loudly once one doesn't.
    /// </summary>
    public static class PriorSchema
    {
        /// <summary>A migration's id and what its <c>Up</c> does.</summary>
        public sealed record MigrationStep(string Id, IReadOnlyList<MigrationOperation> Up);

        private static readonly Lazy<IReadOnlyList<MigrationStep>> ProjectMigrations = new(ReadProjectMigrations);

        /// <summary>The project's tables that hold no Project state; matches <c>ProjectHistory.NotStateTables</c>.</summary>
        public static IReadOnlyList<string> NotStateTables { get; } = ReadNotStateTables();

        /// <summary>
        /// State tables no test that plays an older build writes once History has started, so no chunk holds
        /// their rows: the latest migration may add a column to one. A test that starts writing to one
        /// must take it off this list.
        /// </summary>
        private static readonly string[] UnwrittenTables = ["Projects", "ParagraphItems"];

        private static readonly Lazy<string> Prior = new(() => PriorOf(ProjectMigrations.Value, NotStateTables, UnwrittenTables));

        /// <summary>The id of the migration before the project's latest.</summary>
        public static string MigrationId => Prior.Value;

        /// <summary>
        /// The id of the migration before the last of <paramref name="migrations"/>; throws when the
        /// last touches a table outside <paramref name="notStateTables"/> that it does not create, other than
        /// to add a column to one of <paramref name="unwrittenTables"/>, or runs SQL nobody can read.
        /// </summary>
        public static string PriorOf(IReadOnlyList<MigrationStep> migrations, IReadOnlyCollection<string> notStateTables,
            IReadOnlyCollection<string>? unwrittenTables = null)
        {
            if (migrations.Count < 2)
                throw new InvalidOperationException("The project has no migration before its latest to go back to.");
            var latest = migrations[^1];
            // A table the latest creates holds no row a chunk recorded on the prior schema could carry,
            // so it is as safe as a not-state table, as long as the tests playing an older build never
            // write to it.
            var created = latest.Up.OfType<CreateTableOperation>().Select(c => c.Name).ToHashSet();
            var state = latest.Up
                .Where(o => !(o is AddColumnOperation add && unwrittenTables?.Contains(add.Table) == true))
                .SelectMany(TablesOf)
                .Where(t => t is null || (!notStateTables.Contains(t) && !created.Contains(t)))
                .Distinct()
                .ToList();
            if (state.Count > 0)
                throw new InvalidOperationException(
                    $"The latest migration {latest.Id} touches "
                    + string.Join(", ", state.Select(t => t ?? "tables its SQL names"))
                    + $", which hold Project state: History's chunks recorded on the schema before it no longer fit it, "
                    + $"so {nameof(PriorSchema)} can't play an older build. Rework {nameof(PriorSchema)} and the tests that use it: "
                    + "for example, record the files on the prior schema "
                    + "rather than migrating them down afterwards.");
            return migrations[^2].Id;
        }

        /// <summary>Takes <paramref name="databaseFile"/> back to <see cref="MigrationId"/>.</summary>
        public static async Task MigrateAsync(string databaseFile)
        {
            await using var db = Open(databaseFile);
            await db.GetService<IMigrator>().MigrateAsync(MigrationId);
        }

        /// <summary>
        /// Takes <paramref name="databaseFile"/> back to <see cref="MigrationId"/> with a table or column the
        /// latest migration adds already there, so migrating it, or any step opened from it, fails.
        /// </summary>
        public static async Task BreakAsync(string databaseFile)
        {
            var latest = ProjectMigrations.Value[^1];
            var early = latest.Up.Select(o => o switch
                {
                    CreateTableOperation create => $"CREATE TABLE \"{create.Name}\" (Broken INTEGER)",
                    AddColumnOperation add => $"ALTER TABLE \"{add.Table}\" ADD COLUMN \"{add.Name}\" INTEGER",
                    _ => null,
                }).FirstOrDefault(sql => sql is not null)
                ?? throw new InvalidOperationException(
                    $"The latest migration {latest.Id} adds no table or column, so {nameof(BreakAsync)} "
                    + "can't make it fail by adding one early. Give it another way to fail.");
            await MigrateAsync(databaseFile);
            await using var connection = new SqliteConnection($"Data Source={databaseFile};Pooling=false");
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = early;
            await command.ExecuteNonQueryAsync();
        }

        /// <summary>The tables an operation touches; null for one whose tables can't be told, like raw SQL.</summary>
        private static IEnumerable<string?> TablesOf(MigrationOperation operation) => operation switch
        {
            CreateTableOperation create => [create.Name],
            DropTableOperation drop => [drop.Name],
            RenameTableOperation rename => [rename.Name, rename.NewName],
            ITableMigrationOperation table => [table.Table],
            _ => [null],
        };

        private static IReadOnlyList<MigrationStep> ReadProjectMigrations()
        {
            using var db = Open(":memory:");
            var assembly = db.GetService<IMigrationsAssembly>();
            return assembly.Migrations.OrderBy(m => m.Key, StringComparer.Ordinal)
                .Select(m => new MigrationStep(m.Key, assembly.CreateMigration(m.Value, db.Database.ProviderName!).UpOperations))
                .ToList();
        }

        private static IReadOnlyList<string> ReadNotStateTables()
        {
            using var db = Open(":memory:");
            return
            [
                db.Model.FindEntityType(typeof(AudioReview))!.GetTableName()!,
                db.Model.FindEntityType(typeof(StepCheckpoint))!.GetTableName()!,
            ];
        }

        private static ProjectDbContext Open(string databaseFile) =>
            new(new DbContextOptionsBuilder<ProjectDbContext>().UseSqlite($"Data Source={databaseFile};Pooling=false").Options);
    }
}
