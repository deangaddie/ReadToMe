using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Read2Me.App.Audio;
using Read2Me.App.Queueing;
using Read2Me.Core.Models;
using Read2Me.Services.History;
using Read2Me.Services.Audio;
using Read2Me.Services.Queueing;
using Read2Me.Tests.Fakes;
using Xunit;

namespace Read2Me.Tests.App.Audio
{
    public class AudioQueueWorkerTests
    {
        private static readonly ProjectFolderId Folder = new("test-book");

        [Fact]
        public async Task Worker_ContinuesAfterPerItemFailure()
        {
            var queue = new AudioQueueService(new ProjectActivity());
            var processed = new List<Guid>();
            var tcs = new TaskCompletionSource();

            var processor = new FakeProcessor(item =>
            {
                processed.Add(item.Item.ParagraphItemId);
                if (processed.Count == 1)
                    throw new InvalidOperationException("first item fails");
                if (processed.Count == 2)
                    tcs.TrySetResult();
            });

            var services = new ServiceCollection();
            services.AddSingleton<IAudioQueueProcessor>(processor);
            services.AddScoped<IQueueProcessor<QueuedAudioItem>>(
                sp => sp.GetRequiredService<IAudioQueueProcessor>());
            var provider = services.BuildServiceProvider();
            var scopeFactory = provider.GetRequiredService<IServiceScopeFactory>();

            var worker = new QueueWorker<QueuedAudioItem>(
                queue, new ProcessingGate<QueuedAudioItem>(), scopeFactory, NullLogger<QueueWorker<QueuedAudioItem>>.Instance);
            using var cts = new CancellationTokenSource();

            var item1 = new AudioItemRef(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
            var item2 = new AudioItemRef(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
            queue.Enqueue([new QueuedAudioItem(Folder, item1), new QueuedAudioItem(Folder, item2)]);

            var workerTask = worker.StartAsync(cts.Token);

            try
            {
                await tcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
            }
            finally
            {
                cts.Cancel();
                await worker.StopAsync(CancellationToken.None);
            }

            Assert.Equal(2, processed.Count);
        }

        private sealed class FakeProcessor(Action<QueuedAudioItem> handle) : IAudioQueueProcessor
        {
            public Task ProcessItemAsync(QueuedAudioItem item, CancellationToken ct)
            {
                handle(item);
                return Task.CompletedTask;
            }
        }
    }
}
