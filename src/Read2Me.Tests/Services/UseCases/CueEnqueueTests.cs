using Read2Me.Core.Models;
using Read2Me.Services;
using Read2Me.Services.Characters;
using Read2Me.Services.History;
using Read2Me.Services.Queueing;
using Read2Me.Services.UseCases;
using Read2Me.Tests.Fakes;
using Xunit;

namespace Read2Me.Tests.Services.UseCases;

/// <summary>
/// Enqueuing a Delivery cue run (#694) over a real Character Queue: what it counts, and what it does
/// with paragraphs already queued. Which lines a scope holds is <c>ProjectReaderTests</c>.
/// </summary>
public class CueEnqueueTests
{
    private static readonly ProjectFolderId Folder = new("the-ferry-inquiry");
    private static readonly CueRunScope Book = new CueRunScope.WholeBook();

    private readonly ProjectActivity _activity = new();
    private readonly Reader _reader = new();
    private readonly CharacterQueueService _queue;
    private readonly EnqueueUseCases _sut;

    public CueEnqueueTests()
    {
        _queue = new CharacterQueueService(_activity);
        _sut = new EnqueueUseCases(_reader, _reader, null!, _queue, null!);
    }

    [Fact]
    public async Task ItCountsLines_AndQueuesOnlyParagraphsWithALineToAsk()
    {
        var (two, nobody) = (Add(lines: 2, withAudio: 1, noSpeaker: 1), Add(lines: 0, noSpeaker: 4));

        Assert.Equal(new CueRunPreview(Unattributed: 5, Lines: 2, SkippedNoSpeaker: 5, LinesWithAudio: 1), await PreviewAsync());
        Assert.Equal(new CueEnqueueOutcome(2, 5), await _sut.EnqueueCuesAsync(Folder, Book));

        Assert.True(_queue.Reader.TryRead(out var queued));
        Assert.Equal((two, "the line", ParagraphAsk.WaitingCues), (queued.ParagraphId, queued.Preview, queued.Ask));
        Assert.Null(_queue.StatusOf(Folder, nobody));
    }

    [Fact]
    public async Task ASelection_AsksForEveryCue()
    {
        Add(lines: 1);

        await _sut.EnqueueCuesAsync(Folder, new CueRunScope.Paragraphs([Guid.NewGuid()]));

        Assert.True(_queue.Reader.TryRead(out var queued));
        Assert.Equal(ParagraphAsk.EveryCue, queued.Ask);
    }

    [Fact]
    public async Task AParagraphQueuedForAttribution_IsSkipped()
    {
        var attributed = Add(lines: 2, withAudio: 2, noSpeaker: 1);
        Add(lines: 3);
        _queue.Enqueue([new QueuedParagraph(Folder, attributed, "", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid())]);

        Assert.Equal(new CueRunPreview(Unattributed: 1, Lines: 3, SkippedNoSpeaker: 0, LinesWithAudio: 0), await PreviewAsync());
        Assert.Equal(new CueEnqueueOutcome(3, 0), await _sut.EnqueueCuesAsync(Folder, Book));

        Assert.Equal([attributed], _queue.PendingParagraphs()[(Folder, BackgroundRunKind.Attribution)]);
        // A second click finds everything queued.
        Assert.Equal(new CueEnqueueOutcome(0, 0), await _sut.EnqueueCuesAsync(Folder, Book));
    }

    [Fact]
    public async Task AnAttributionEnqueue_ReplacesAWaitingCueRequest()
    {
        var paragraph = Add(lines: 1);
        await _sut.EnqueueCuesAsync(Folder, Book);

        Assert.Equal(new EnqueueOutcome(1), await _sut.EnqueueAttributionAsync(Folder, [paragraph]));

        Assert.Equal([paragraph], _queue.PendingParagraphs()[(Folder, BackgroundRunKind.Attribution)]);
        Assert.Empty(_queue.PendingParagraphs()[(Folder, BackgroundRunKind.DeliveryCues)]);
        Assert.Equal(1, _queue.Snapshot().QueuedCount);
    }

    /// <summary>A run over a node keeps the speakers there are (#692); selected lines, or everything, are asked again.</summary>
    [Theory]
    [InlineData(true, ParagraphAsk.MissingSpeakers)]
    [InlineData(false, ParagraphAsk.Speakers)]
    public async Task AnAttributionEnqueueOverANode_SaysWhetherItReplacesSpeakers(bool unprocessedOnly, ParagraphAsk ask)
    {
        Add(lines: 1);

        await _sut.EnqueueAttributionAsync(Folder, BookNodeLevel.Volume, Guid.NewGuid(), unprocessedOnly);

        Assert.True(_queue.Reader.TryRead(out var queued));
        Assert.Equal(ask, queued.Ask);
    }

    [Fact]
    public async Task WhileTheProjectRestores_NothingIsQueued_AndTheRefusalIsAnswered()
    {
        Add(lines: 1);
        Assert.Null(_activity.TryBeginRestore(Folder));

        var outcome = await _sut.EnqueueCuesAsync(Folder, Book);

        Assert.Equal((0, 0, ActivityRefusalKind.Restoring), (outcome.Lines, outcome.SkippedNoSpeaker, outcome.Refusal!.Kind));
        Assert.False(_queue.Snapshot().IsBusy);
    }

    private Task<CueRunPreview> PreviewAsync() => _sut.PreviewCuesAsync(Folder, Book, TestContext.Current.CancellationToken);

    private Guid Add(int lines, int withAudio = 0, int noSpeaker = 0)
    {
        var id = Guid.NewGuid();
        _reader.Paragraphs.Add(new CueParagraphRef(id, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), lines, withAudio, noSpeaker));
        return id;
    }

    private sealed class Reader : ProjectReaderFakeBase
    {
        public List<CueParagraphRef> Paragraphs { get; } = [];

        public override Task<List<CueParagraphRef>> GetCueParagraphsAsync(
            ProjectFolderId folderId, CueRunScope scope, CancellationToken ct = default) => Task.FromResult(Paragraphs);

        public override Task<List<CharacterParagraphRef>> GetUnprocessedParagraphsAsync(
            ProjectFolderId folderId, BookNodeLevel level, Guid nodeId) => RefsAsync();

        public override Task<List<CharacterParagraphRef>> GetCharacterParagraphsAsync(
            ProjectFolderId folderId, BookNodeLevel level, Guid nodeId, bool unprocessedOnly = false) => RefsAsync();

        private Task<List<CharacterParagraphRef>> RefsAsync() =>
            Task.FromResult(Paragraphs.Select(p => new CharacterParagraphRef(p.ParagraphId, p.ChapterId, p.PartId, p.VolumeId)).ToList());

        public override Task<List<CharacterParagraphRef>> GetCharacterParagraphRefsAsync(
            ProjectFolderId folderId, IReadOnlyList<Guid> paragraphIds) =>
            Task.FromResult(paragraphIds.Select(id => new CharacterParagraphRef(id, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid())).ToList());

        public override Task<List<(Guid ParagraphId, string Preview)>> GetOrderedParagraphsAsync(
            ProjectFolderId folderId, IEnumerable<Guid> paragraphIds) =>
            Task.FromResult(paragraphIds.Select(id => (id, "the line")).ToList());
    }
}
