using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Read2Me.Core.IO;
using Read2Me.Core.Models;
using Read2Me.App.Live;
using Read2Me.Services;
using Read2Me.Services.Characters;
using Read2Me.Services.Queueing;
using Read2Me.Services.UseCases;

namespace Read2Me.App.Api
{
    public sealed record NodeEnqueueRequest(BookNodeLevel Level, Guid NodeId, bool UnprocessedOnly = true);
    /// <summary>The body of <c>POST …/attribution/enqueue-paragraphs</c>: an explicit selection. Ids that are not Character paragraphs are ignored.</summary>
    public sealed record ParagraphsEnqueueRequest(Guid[] ParagraphIds);
    public sealed record EnqueueResponse(int Enqueued)
    {
        /// <summary>
        /// 202 with the count, or 409 with the gate's reason when the queue refused the enqueue. The union is
        /// the enqueue endpoints' own (their unknown-folder 404 included), so a handler returns it as is.
        /// </summary>
        internal static Results<Accepted<EnqueueResponse>, NotFound, ProblemHttpResult> For(EnqueueOutcome outcome) =>
            outcome.Refusal is { } refusal
                ? StepReads.Refused(refusal)
                : TypedResults.Accepted((string?)null, new EnqueueResponse(outcome.Enqueued));
    }
    /// <summary>The body of <c>POST …/attribution/cues/enqueue</c>.</summary>
    public sealed record NodeCueEnqueueRequest(BookNodeLevel Level, Guid NodeId);

    /// <summary>
    /// The answer of both cue enqueues, in lines: <paramref name="Lines"/> were queued, and
    /// <paramref name="SkippedNoSpeaker"/> skipped for having no speaker. A paragraph already queued counts in neither.
    /// </summary>
    public sealed record CueEnqueueResponse(int Lines, int SkippedNoSpeaker)
    {
        internal static Results<Accepted<CueEnqueueResponse>, NotFound, ProblemHttpResult> For(CueEnqueueOutcome outcome) =>
            outcome.Refusal is { } refusal
                ? StepReads.Refused(refusal)
                : TypedResults.Accepted((string?)null, new CueEnqueueResponse(outcome.Lines, outcome.SkippedNoSpeaker));
    }

    /// <summary>
    /// The body of <c>POST …/attribution/cues/preview</c>: a node (<paramref name="Level"/> and
    /// <paramref name="NodeId"/>), a selection (<paramref name="ParagraphIds"/>), or neither for the whole book.
    /// </summary>
    public sealed record CuePreviewRequest(BookNodeLevel? Level = null, Guid? NodeId = null, Guid[]? ParagraphIds = null);

    /// <summary>
    /// What a delivery cue run would do now, in lines. <paramref name="Unattributed"/> is every line with no
    /// speaker; <paramref name="Lines"/> are those the run would queue, <paramref name="LinesWithAudio"/> of them
    /// with audio it discards where the cue changes; <paramref name="SkippedNoSpeaker"/> are those it would skip
    /// for having no speaker (lower than unattributed only while some are in paragraphs already queued).
    /// </summary>
    public sealed record CuePreviewDto(int Unattributed, int Lines, int SkippedNoSpeaker, int LinesWithAudio);

    /// <summary>
    /// Queue state only. Attribution results are per item now — read them from the book endpoint's
    /// paragraph items, which carry the stamped character.
    /// </summary>
    public sealed record ParagraphAttributionStatusDto(ParagraphQueueStatus? Status, QueueOutcome? Outcome);

    public static class AttributionEndpoints
    {
        public static void MapAttributionEndpoints(this IEndpointRouteBuilder endpoints)
        {
            endpoints.MapPost("/api/projects/{folder}/attribution/enqueue", EnqueueAsync)
                .RecordsNoStep("Enqueues queue work; what it commits is recorded as it lands.")
                .WithSummary("Queue LLM character attribution for the paragraphs under a node (level: Volume|Part|Chapter). unprocessedOnly (the default) takes those holding an unattributed line, or a script line with a speaker that was never asked for its delivery cue. Poll /api/attribution/queue.");
            endpoints.MapPost("/api/projects/{folder}/attribution/enqueue-paragraphs", EnqueueParagraphsAsync)
                .RecordsNoStep("Enqueues queue work; what it commits is recorded as it lands.")
                .WithSummary("Queue LLM character attribution for an explicit list of paragraph ids (a selection). Ids without dialog are ignored; the count answers with what was queued.");
            endpoints.MapPost("/api/projects/{folder}/attribution/cues/enqueue", EnqueueCuesAsync)
                .RecordsNoStep("Enqueues queue work; what it commits is recorded as it lands.")
                .WithSummary("Queue a delivery cue run for a node (level: Volume|Part|Chapter): the lines with a speaker other than the narrator, no cue, and never asked for one. It never changes a speaker. A changed cue discards the line's audio. Answers how many lines were queued and how many skipped for having no speaker. Poll /api/attribution/queue.");
            endpoints.MapPost("/api/projects/{folder}/attribution/cues/enqueue-paragraphs", EnqueueParagraphCuesAsync)
                .RecordsNoStep("Enqueues queue work; what it commits is recorded as it lands.")
                .WithSummary("Queue a delivery cue run for an explicit list of paragraph ids (a selection): every line with a speaker other than the narrator, even one with a cue or already asked, except a protected cue. Otherwise as cues/enqueue.");
            endpoints.MapPost("/api/projects/{folder}/attribution/cues/preview", PreviewCuesAsync)
                .RecordsNoStep("A preview; nothing is written.")
                .WithSummary("What a delivery cue run would do now for a node (level + nodeId), a selection (paragraphIds) or the whole book (an empty object): the lines it would queue, how many of them have audio, the lines it would skip for having no speaker, and every line with no speaker. 400 for half a node, or a node and a selection together.");
            endpoints.MapGet("/api/projects/{folder}/attribution/paragraphs/{paragraphId:guid}", GetParagraphStatus)
                .ReadsLive("a paragraph's place in the Character Queue is live progress.")
                .WithSummary("Per-paragraph attribution queue state: queued/processing status and any failure/unknown outcome. Results are on the paragraph's items.");
            endpoints.MapDelete("/api/projects/{folder}/attribution/paragraphs/{paragraphId:guid}/outcome", ClearOutcome)
                .RecordsNoStep("Clears the queue's in-memory outcome; nothing is written.")
                .WithSummary("Forget a paragraph's Failed/Unfinished attribution outcome (the chip goes away). 204 whether or not one was recorded.");
            endpoints.MapPost("/api/attribution/cancel",
                    (CharacterQueueService queue) => { queue.CancelAll(); return TypedResults.NoContent(); })
                .WithSummary("Cancel all queued attribution work. 204, also when nothing is queued.");
            endpoints.MapPost("/api/attribution/dismiss",
                    (AttributionProgressState progress) => { progress.Dismiss(); return TypedResults.NoContent(); })
                .WithSummary("Dismiss the finished attribution run's throughput summary (the status dock's Dismiss). 204 whether or not one was showing.");
        }

        private static async Task<Results<Accepted<EnqueueResponse>, NotFound, ProblemHttpResult>> EnqueueAsync(
            string folder, NodeEnqueueRequest request, IFileSystem fs, EnqueueUseCases useCases)
        {
            if (!ProjectEndpoints.TryResolve(folder, fs, out var folderId))
                return TypedResults.NotFound();

            var enqueued = await useCases.EnqueueAttributionAsync(folderId, request.Level, request.NodeId, request.UnprocessedOnly);
            return EnqueueResponse.For(enqueued);
        }

        private static async Task<Results<Accepted<EnqueueResponse>, NotFound, ProblemHttpResult>> EnqueueParagraphsAsync(
            string folder, ParagraphsEnqueueRequest request, IFileSystem fs, EnqueueUseCases useCases)
        {
            if (!ProjectEndpoints.TryResolve(folder, fs, out var folderId))
                return TypedResults.NotFound();

            var enqueued = await useCases.EnqueueAttributionAsync(folderId, request.ParagraphIds ?? []);
            return EnqueueResponse.For(enqueued);
        }

        private static async Task<Results<Accepted<CueEnqueueResponse>, NotFound, ProblemHttpResult>> EnqueueCuesAsync(
            string folder, NodeCueEnqueueRequest request, IFileSystem fs, EnqueueUseCases useCases)
        {
            if (!ProjectEndpoints.TryResolve(folder, fs, out var folderId))
                return TypedResults.NotFound();

            return CueEnqueueResponse.For(
                await useCases.EnqueueCuesAsync(folderId, new CueRunScope.Node(request.Level, request.NodeId)));
        }

        private static async Task<Results<Accepted<CueEnqueueResponse>, NotFound, ProblemHttpResult>> EnqueueParagraphCuesAsync(
            string folder, ParagraphsEnqueueRequest request, IFileSystem fs, EnqueueUseCases useCases)
        {
            if (!ProjectEndpoints.TryResolve(folder, fs, out var folderId))
                return TypedResults.NotFound();

            return CueEnqueueResponse.For(
                await useCases.EnqueueCuesAsync(folderId, new CueRunScope.Paragraphs(request.ParagraphIds ?? [])));
        }

        private static async Task<Results<Ok<CuePreviewDto>, NotFound, ProblemHttpResult>> PreviewCuesAsync(
            string folder, CuePreviewRequest request, IFileSystem fs, EnqueueUseCases useCases, CancellationToken ct)
        {
            if (!ProjectEndpoints.TryResolve(folder, fs, out var folderId))
                return TypedResults.NotFound();

            CueRunScope? scope = request switch
            {
                { Level: null, NodeId: null, ParagraphIds: null } => new CueRunScope.WholeBook(),
                { Level: null, NodeId: null, ParagraphIds: { } ids } => new CueRunScope.Paragraphs(ids),
                { Level: { } level, NodeId: { } nodeId, ParagraphIds: null } => new CueRunScope.Node(level, nodeId),
                _ => null,
            };
            if (scope is null)
                return TypedResults.Problem(
                    "Send level and nodeId for a node, paragraphIds for a selection, or neither for the whole book.",
                    statusCode: StatusCodes.Status400BadRequest);

            var preview = await useCases.PreviewCuesAsync(folderId, scope, ct);
            return TypedResults.Ok(new CuePreviewDto(
                preview.Unattributed, preview.Lines, preview.SkippedNoSpeaker, preview.LinesWithAudio));
        }

        private static Results<NoContent, NotFound> ClearOutcome(
            string folder, Guid paragraphId, IFileSystem fs, CharacterQueueService queue)
        {
            if (!ProjectEndpoints.TryResolve(folder, fs, out var folderId))
                return TypedResults.NotFound();

            queue.ClearOutcome(folderId, paragraphId);
            return TypedResults.NoContent();
        }

        private static Results<Ok<ParagraphAttributionStatusDto>, NotFound> GetParagraphStatus(
            string folder, Guid paragraphId, IFileSystem fs, CharacterQueueService queue)
        {
            if (!ProjectEndpoints.TryResolve(folder, fs, out var folderId))
                return TypedResults.NotFound();

            return TypedResults.Ok(new ParagraphAttributionStatusDto(
                queue.StatusOf(folderId, paragraphId),
                queue.OutcomeOf(folderId, paragraphId)));
        }
    }
}
