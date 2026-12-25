using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Read2Me.TestUtils
{
    /// <summary>
    /// EF Core's migration lock row, as a host killed (or still busy) in the middle of a migration leaves it.
    /// </summary>
    public static class MigrationLock
    {
        /// <summary>Adds the row to the database, creating the lock table as EF does.</summary>
        public static async Task LeaveAsync(string databaseFile, DateTimeOffset takenAt)
        {
            await using var connection = await OpenAsync(databaseFile);
            await using var command = connection.CreateCommand();
            // The table and the timestamp's form are EF's own (SqliteHistoryRepository).
            command.CommandText = """
                CREATE TABLE IF NOT EXISTS "__EFMigrationsLock" (
                    "Id" INTEGER NOT NULL CONSTRAINT "PK___EFMigrationsLock" PRIMARY KEY,
                    "Timestamp" TEXT NOT NULL
                );
                INSERT INTO "__EFMigrationsLock" ("Id", "Timestamp") VALUES (1, $at);
                """;
            command.Parameters.AddWithValue("$at", takenAt.ToString("yyyy-MM-dd HH:mm:ss.FFFFFFFzzz", CultureInfo.InvariantCulture));
            await command.ExecuteNonQueryAsync();
        }

        /// <summary>Whether the row is there.</summary>
        public static async Task<bool> IsHeldAsync(string databaseFile)
        {
            await using var connection = await OpenAsync(databaseFile);
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM \"__EFMigrationsLock\"";
            return (long)(await command.ExecuteScalarAsync())! > 0;
        }

        private static async Task<SqliteConnection> OpenAsync(string databaseFile)
        {
            var connection = new SqliteConnection($"Data Source={databaseFile};Pooling=false");
            await connection.OpenAsync();
            return connection;
        }
    }
}
