using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Read2Me.App.Queueing;
using Read2Me.Core.Models;
using Read2Me.Services.History;
using Read2Me.Services.Characters;
using Read2Me.Services.Queueing;
using Read2Me.Tests.Fakes;
using Xunit;

namespace Read2Me.Tests.App.Queueing
{
    /// <summary>
    /// End-to-end at the worker level: a requeued item waits on the gate closed by "recovery" and is
    /// re-driven — and completes — once the gate reopens. Uses fakes only; no docker, HTTP, or delays.
    /// </summary>
    public class WatchdogRequeueWorkerTests
    {
        [Fact]
        public async Task RequeuedItem_WaitsOnClosedGate_ThenCompletesWhenReopened()
        {
            var queue = new CharacterQueueService(new ProjectActivity());
            var gate = new ProcessingGate<QueuedParagraph>();
            var completed = new TaskCompletionSource();
            var attempts = new List<int>(); // Retries budget observed per processing attempt

            var processor = new FakeProcessor((item, _) =>
            {
                attempts.Add(item.Attempts.Retries);
                if (item.Attempts.Retries == 0)
                {
                    // Simulate the ServiceUnavailable path: requeue the item and close the gate as
                    // recovery would, so the requeued item must wait.
                    queue.Apply(item, new Disposition.RetryOnce());
                    gate.Close(GateOwners.WatchdogFor("llama"), "recovering");
                }
                else
                {
                    completed.TrySetResult();
                }
                return Task.CompletedTask;
            });

            var services = new ServiceCollection();
            services.AddSingleton<IQueueProcessor<QueuedParagraph>>(processor);
            var provider = services.BuildServiceProvider();
            var scopeFactory = provider.GetRequiredService<IServiceScopeFactory>();

            var worker = new QueueWorker<QueuedParagraph>(
                queue, gate, scopeFactory, NullLogger<QueueWorker<QueuedParagraph>>.Instance);
            using var cts = new CancellationTokenSource();

            var item = new QueuedParagraph(
                new ProjectFolderId("test"), Guid.NewGuid(), "p",
                Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
            queue.Enqueue(new[] { item });

            await worker.StartAsync(cts.Token);

            // First attempt requeues + closes the gate; the requeued item must not complete yet.
            await Assert.ThrowsAsync<TimeoutException>(() => completed.Task.WaitAsync(TimeSpan.FromMilliseconds(300)));

            gate.Open(GateOwners.WatchdogFor("llama"));

            try
            {
                await completed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            }
            finally
            {
                cts.Cancel();
                await worker.StopAsync(CancellationToken.None);
            }

            Assert.Equal(new[] { 0, 1 }, attempts);
        }

        private sealed class FakeProcessor(Func<QueuedParagraph, CancellationToken, Task> handle)
            : IQueueProcessor<QueuedParagraph>
        {
            public Task ProcessItemAsync(QueuedParagraph item, CancellationToken ct) => handle(item, ct);
        }
    }
}
