using System.Collections.Concurrent;
using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using SQLitePCL;

namespace Read2Me.Data
{
    /// <summary>
    /// Migrates one of the app's databases (a project's, a series registry, app.db) as it is opened,
    /// around EF Core's lock row in <c>__EFMigrationsLock</c>. EF takes the row on every
    /// <c>Migrate</c>, pending or not, and waits for one it finds without limit, so a row left by a
    /// killed app would hang every later open (#649). Here the lock matters only while a migration
    /// is pending, a row older than <see cref="StaleAfter"/> is a leftover and is cleared, and
    /// waiting for a younger one, which another host may hold, ends at the wait limit.
    /// </summary>
    public sealed class DatabaseMigrator(TimeProvider? clock = null, TimeSpan? waitLimit = null)
    {
        /// <summary>How old a lock row is before it counts as left behind by a host that died.</summary>
        public static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(1);

        /// <summary>The migrator a request opens its databases with.</summary>
        public static DatabaseMigrator Default { get; } = new();

        private const string LockTable = "__EFMigrationsLock";

        private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(250);

        /// <summary>
        /// One gate per database file, for the whole process: whoever opens the file, only one caller
        /// migrates it. Only a file that needed migrating gets one.
        /// </summary>
        private static readonly ConcurrentDictionary<string, SemaphoreSlim> Gates = new(StringComparer.OrdinalIgnoreCase);

        private readonly TimeProvider _clock = clock ?? TimeProvider.System;
        /// <summary>
        /// Short, because the Projects list can meet a locked project twice in one request (its row and
        /// its series), and the next try recovers anyway.
        /// </summary>
        private readonly TimeSpan _waitLimit = waitLimit ?? TimeSpan.FromSeconds(2);

        /// <summary>
        /// Answers <paramref name="db"/> at the current schema (<see cref="MigrateIfPendingAsync"/>). A
        /// failed open disposes it, so it doesn't hold on to a file someone then wants to delete.
        /// </summary>
        public async Task<TContext> OpenAsync<TContext>(TContext db, CancellationToken ct = default) where TContext : DbContext
        {
            try
            {
                await MigrateIfPendingAsync(db, ct);
                return db;
            }
            catch
            {
                await db.DisposeAsync();
                throw;
            }
        }

        /// <summary>
        /// Brings <paramref name="db"/> to the current schema, creating the database when its
        /// connection may. Answers whether this call migrated it. Throws
        /// <see cref="DatabaseLockedException"/> when a migration is pending and the lock stays held.
        /// </summary>
        public async Task<bool> MigrateIfPendingAsync(DbContext db, CancellationToken ct = default)
        {
            if (!await IsPendingAsync(db, ct))
                return false;

            var file = new SqliteConnectionStringBuilder(db.Database.GetConnectionString()).DataSource;
            // From before the gate, so callers queued behind one blocked by the lock don't each wait in turn.
            var started = _clock.GetTimestamp();
            var gate = Gates.GetOrAdd(Path.GetFullPath(file), _ => new SemaphoreSlim(1, 1));
            await gate.WaitAsync(ct);
            try
            {
                if (!await IsPendingAsync(db, ct))
                    return false;

                // Created here because opening the connection below would create an empty file, which EF
                // then takes for an existing database and leaves out of WAL mode.
                var creator = db.GetService<IRelationalDatabaseCreator>();
                if (!await creator.ExistsAsync(ct))
                    await creator.CreateAsync(ct);

                await db.Database.OpenConnectionAsync(ct);
                try
                {
                    var connection = (SqliteConnection)db.Database.GetDbConnection();
                    if (await WaitForLockAsync(connection, file, started, ct) && !await IsPendingAsync(db, ct))
                        return false;
                    await MigrateAsync(db, connection, file, ct);
                    return true;
                }
                finally
                {
                    await db.Database.CloseConnectionAsync();
                }
            }
            finally
            {
                gate.Release();
            }
        }

        private static async Task<bool> IsPendingAsync(DbContext db, CancellationToken ct) =>
            (await db.Database.GetPendingMigrationsAsync(ct)).Any();

        /// <summary>
        /// Returns once no lock row is there, clearing a stale one; answers whether it had to wait, in
        /// which case the row's owner may have done the migrating.
        /// </summary>
        private async Task<bool> WaitForLockAsync(SqliteConnection connection, string file, long started, CancellationToken ct)
        {
            var waited = false;
            while (await ReadLockAsync(connection, ct) is { } takenAt)
            {
                if (IsStale(takenAt))
                {
                    await ClearLockAsync(connection, takenAt, ct);
                    continue;
                }

                var left = _waitLimit - _clock.GetElapsedTime(started);
                if (left <= TimeSpan.Zero)
                    throw new DatabaseLockedException(file);
                await Task.Delay(left < PollInterval ? left : PollInterval, _clock, ct);
                waited = true;
            }
            return waited;
        }

        /// <summary>A timestamp nobody can read is never stale: the row may be another host's.</summary>
        private bool IsStale(string takenAt) =>
            DateTimeOffset.TryParse(takenAt, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at)
            && _clock.GetUtcNow() - at > StaleAfter;

        /// <summary>The lock row's timestamp as stored, or null when nobody holds the lock.</summary>
        private static async Task<string?> ReadLockAsync(SqliteConnection connection, CancellationToken ct)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = $"SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = '{LockTable}'";
            if ((long)(await command.ExecuteScalarAsync(ct))! == 0)
                return null;
            command.CommandText = $"SELECT \"Timestamp\" FROM \"{LockTable}\" LIMIT 1";
            return await command.ExecuteScalarAsync(ct) as string;
        }

        /// <summary>Deletes the row as it was read, so never one another host has taken since.</summary>
        private static async Task ClearLockAsync(SqliteConnection connection, string takenAt, CancellationToken ct)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = $"DELETE FROM \"{LockTable}\" WHERE \"Timestamp\" = $takenAt";
            command.Parameters.AddWithValue("$takenAt", takenAt);
            await command.ExecuteNonQueryAsync(ct);
        }

        /// <summary>
        /// EF's own migrate. Another host can still take the lock just before EF does, and EF would wait
        /// for it without limit, so the time limit covers EF's wait too. It ends when EF's lock row
        /// goes in on this connection: a migration that has started is never cut short.
        /// </summary>
        private async Task MigrateAsync(DbContext db, SqliteConnection connection, string file, CancellationToken ct)
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            raw.sqlite3_update_hook(connection.Handle, (object _, int type, string _, string table, long _) =>
            {
                if (type == raw.SQLITE_INSERT && table == LockTable)
                    limit.CancelAfter(Timeout.InfiniteTimeSpan);
            }, null);
            try
            {
                // In real time, as EF's wait is, whatever clock a test gave.
                limit.CancelAfter(_waitLimit);
                await db.Database.MigrateAsync(limit.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new DatabaseLockedException(file);
            }
            finally
            {
                raw.sqlite3_update_hook(connection.Handle, (strdelegate_update?)null, null);
            }
        }
    }

    /// <summary>
    /// A database needs migrating and its migration lock stayed held for the whole wait. An
    /// <see cref="InvalidOperationException"/>, which Series code reads as an unreadable registry.
    /// </summary>
    public sealed class DatabaseLockedException(string file) : InvalidOperationException(
        $"The database '{file}' needs a migration, but its migration lock is held. Another copy of the app may be migrating it; "
        + $"a lock left behind by a crash is cleared once it is {DatabaseMigrator.StaleAfter.TotalMinutes:0} minute old.");
}
