using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Read2Me.TestUtils
{
    /// <summary>
    /// Counts the <c>Migrate</c>/<c>MigrateAsync</c> calls on one database file, from EF's own
    /// diagnostic events, for as long as it is alive.
    /// </summary>
    public sealed class MigrateCalls : IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>, IDisposable
    {
        private readonly string _databaseFile;
        private readonly ConcurrentBag<IDisposable> _subscriptions = [];
        private int _count;

        public MigrateCalls(string databaseFile)
        {
            _databaseFile = databaseFile;
            _subscriptions.Add(DiagnosticListener.AllListeners.Subscribe(this));
        }

        public int Count => Volatile.Read(ref _count);

        void IObserver<DiagnosticListener>.OnNext(DiagnosticListener listener)
        {
            if (listener.Name == "Microsoft.EntityFrameworkCore")
                _subscriptions.Add(listener.Subscribe(this));
        }

        void IObserver<KeyValuePair<string, object?>>.OnNext(KeyValuePair<string, object?> e)
        {
            if (e.Key == RelationalEventId.MigrateUsingConnection.Name
                && e.Value is MigratorConnectionEventData data
                && data.Connection.ConnectionString.Contains(_databaseFile, StringComparison.OrdinalIgnoreCase))
                Interlocked.Increment(ref _count);
        }

        void IObserver<DiagnosticListener>.OnCompleted() { }
        void IObserver<DiagnosticListener>.OnError(Exception error) { }
        void IObserver<KeyValuePair<string, object?>>.OnCompleted() { }
        void IObserver<KeyValuePair<string, object?>>.OnError(Exception error) { }

        public void Dispose()
        {
            foreach (var subscription in _subscriptions)
                subscription.Dispose();
        }
    }
}
