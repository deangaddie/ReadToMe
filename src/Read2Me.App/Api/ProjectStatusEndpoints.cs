using System.Threading;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Read2Me.Core.IO;
using Read2Me.Core.Models;
using Read2Me.Data.Enums;
using Read2Me.Services;
using Read2Me.Services.Characters;
using Read2Me.Services.Mutations;
using Read2Me.Services.NodeStatus;

namespace Read2Me.App.Api
{
    /// <summary>
    /// <see cref="NodeStatusSummary"/> on the wire: paragraph counts under one volume/part/chapter. The
    /// service's value is a struct, which the document can only describe with every field optional.
    /// </summary>
    public sealed record NodeStatusSummaryDto(
        int AttributionRemaining,
        int AudioRemaining,
        int Review,
        bool AttributionProcessing,
        int AttributionQueued,
        bool IsDone)
    {
        public static NodeStatusSummaryDto From(NodeStatusSummary s) =>
            new(s.AttributionRemaining, s.AudioRemaining, s.Review, s.AttributionProcessing, s.AttributionQueued, s.IsDone);
    }

    public sealed record ItemCountsDto(int Total, int WithAudio, int Unattributed);

    /// <summary>Paragraphs still needing attribution, plus what the queue has in flight for this project.</summary>
    public sealed record AttributionCountsDto(int Remaining, bool Processing, int Queued);

    /// <summary>
    /// Lines with a speaker other than the narrator, no delivery cue and never asked for one, and how
    /// many of them (<paramref name="ScriptLines"/>) have a Script label. They are not unattributed.
    /// </summary>
    public sealed record WaitingCueCountsDto(int Lines, int ScriptLines);

    /// <summary>Paragraphs with at least one item still missing audio.</summary>
    public sealed record AudioCountsDto(int Remaining);

    /// <summary>
    /// The whole-project roll-up behind the pipeline stepper and the reader tree badges.
    /// <see cref="Nodes"/> is keyed by Volume/Part/Chapter id and is the same map the live hub's
    /// <c>nodeStatus</c> deltas patch; <see cref="VolumeIds"/> are in book order. <see cref="Checkpoints"/>
    /// holds only the steps the user confirmed or skipped, keyed by step id. Served by
    /// <c>GET /api/projects/{folder}/status</c>. Item counts and <paramref name="WaitingCues"/> are items; <paramref name="Attribution"/>,
    /// <paramref name="Audio"/> and <paramref name="Review"/> count paragraphs, like the node summaries.
    /// <paramref name="Revision"/> is the book revision the reads started at.
    /// </summary>
    public sealed record ProjectStatusDto(
        bool HasContent,
        int Characters,
        int CharactersWithLines,
        int ReadyVoices,
        ItemCountsDto Items,
        AttributionCountsDto Attribution,
        WaitingCueCountsDto WaitingCues,
        AudioCountsDto Audio,
        int Review,
        IReadOnlyList<Guid> VolumeIds,
        IReadOnlyDictionary<string, NodeStatusSummaryDto> Nodes,
        int PauseParagraphs,
        IReadOnlyDictionary<PipelineStep, StepCheckpointDto> Checkpoints,
        long Revision);

    public static class ProjectStatusEndpoints
    {
        public static void MapProjectStatusEndpoints(this IEndpointRouteBuilder endpoints)
        {
            endpoints.MapGet("/api/projects/{folder}/status", GetProjectStatusAsync)
                .ReadsAt()
                .WithSummary("Whole-project roll-up: content, cast and voice counts, item/attribution/audio/review remaining, lines waiting for a delivery cue, per-node summaries, " +
                             "pause paragraphs, the confirmed or skipped Pipeline step checkpoints (step id → state, stale, at; only steps with a row) " +
                             "and the book revision they were read at.");
            endpoints.MapGet("/api/projects/{folder}/nodes/{level}/{id:guid}/status", GetNodeStatusAsync)
                .ReadsAt()
                .WithSummary("Roll-up for one volume/part/chapter: attribution/audio/review paragraphs remaining and attribution in flight. A node with no speech paragraphs answers zeros.");
        }

        private static async Task<Results<Ok<ProjectStatusDto>, NotFound>> GetProjectStatusAsync(
            string folder, IFileSystem fs, IProjectCatalogReader catalog, IBookContentReader content, IAudioItemReader audio,
            ICharacterReader characters, NodeStatusService liveStatus, ProjectDbSession session, BookRevisionSequence revisions,
            CancellationToken ct)
        {
            if (!ProjectEndpoints.TryResolve(folder, fs, out var folderId))
                return TypedResults.NotFound();
            var nodeStatus = RollUpFor(folderId, session, liveStatus);

            // Stamped before the reads, like a projection snapshot: a mutation that commits during
            // them carries a higher revision, so the client's gap check still refetches.
            var revision = revisions.Current(folderId);
            var seed = await SeedAsync(folderId, audio, nodeStatus);
            var volumeIds = (await content.GetVolumesAsync(folderId)).Select(v => v.Id).ToList();
            var itemCounts = await audio.GetNodeAudioItemCountsAsync(folderId);
            var cast = await characters.GetCastCountsAsync(folderId, ct);
            var waitingCues = await characters.GetWaitingCueCountsAsync(folderId, ct);

            var nodes = nodeStatus.NodeIds(folderId)
                .ToDictionary(id => id.ToString(), id => nodeStatus.StatusForNode(folderId, id));
            // Every paragraph sits under exactly one volume, so the volume summaries partition the book.
            var volumes = volumeIds
                .Select(id => nodes.GetValueOrDefault(id.ToString()))
                .ToList();

            var total = volumeIds.Sum(id => itemCounts.GetValueOrDefault(id));
            return TypedResults.Ok(new ProjectStatusDto(
                HasContent: await content.HasBookContentAsync(folderId),
                Characters: cast.Characters,
                CharactersWithLines: cast.CharactersWithLines,
                ReadyVoices: cast.ReadyVoices,
                Items: new ItemCountsDto(total, total - seed.Sum(r => r.MissingAudio), seed.Sum(r => r.Unattributed)),
                Attribution: new AttributionCountsDto(
                    seed.Count(r => r.Unattributed > 0),
                    volumes.Any(v => v.AttributionProcessing),
                    volumes.Sum(v => v.AttributionQueued)),
                WaitingCues: new WaitingCueCountsDto(waitingCues.Lines, waitingCues.ScriptLines),
                Audio: new AudioCountsDto(nodeStatus.AudioRemainingForFolder(folderId)),
                Review: seed.Count(r => r.Review > 0),
                VolumeIds: volumeIds,
                Nodes: nodes.ToDictionary(n => n.Key, n => NodeStatusSummaryDto.From(n.Value)),
                PauseParagraphs: await content.CountPauseParagraphsAsync(folderId, ct),
                Checkpoints: CheckpointEndpoints.StatusMap(await catalog.GetStepCheckpointsAsync(folderId, ct)),
                Revision: revision));
        }

        private static async Task<Results<Ok<NodeStatusSummaryDto>, NotFound, ProblemHttpResult>> GetNodeStatusAsync(
            string folder, string level, Guid id, IFileSystem fs, IAudioItemReader audio, NodeStatusService liveStatus,
            ProjectDbSession session)
        {
            if (!ProjectEndpoints.TryResolve(folder, fs, out var folderId))
                return TypedResults.NotFound();
            var nodeStatus = RollUpFor(folderId, session, liveStatus);
            if (!ApiJson.TryParseName<BookNodeLevel>(level, out _))
                return TypedResults.Problem($"Unknown level '{level}'. Expected Volume, Part or Chapter.",
                    statusCode: StatusCodes.Status400BadRequest);

            await SeedAsync(folderId, audio, nodeStatus);
            return TypedResults.Ok(NodeStatusSummaryDto.From(nodeStatus.StatusForNode(folderId, id)));
        }

        /// <summary>
        /// The live roll-up for the tip; for a read at a History step, a throwaway one, so seeding it
        /// from the past never pushes past counts to hub members. Nothing is in flight at a step: a
        /// busy project can't be read at one.
        /// </summary>
        private static NodeStatusService RollUpFor(ProjectFolderId folderId, ProjectDbSession session, NodeStatusService live) =>
            session.StateOf(folderId) is null ? live : new NodeStatusService(NothingQueued.Instance);

        private sealed class NothingQueued : IParagraphQueueProbe
        {
            public static readonly NothingQueued Instance = new();

            public ParagraphQueueStatus? StatusOf(ProjectFolderId folder, Guid paragraphId) => null;

            public event Action? Changed { add { } remove { } }
        }

        /// <summary>
        /// <see cref="NodeStatusService"/> holds persisted counts only as fresh as its last seed, and
        /// nothing else reseeds it from storage. Reseeding from the database here makes every
        /// read current and, through <c>Changed</c>, pushes the corrected roll-ups to hub members.
        /// </summary>
        private static async Task<IReadOnlyList<ParagraphStatusSeedRow>> SeedAsync(
            ProjectFolderId folderId, IAudioItemReader audio, NodeStatusService nodeStatus)
        {
            var seed = await audio.GetNodeStatusSeedAsync(folderId);
            nodeStatus.Seed(folderId, seed);
            return seed;
        }
    }
}
