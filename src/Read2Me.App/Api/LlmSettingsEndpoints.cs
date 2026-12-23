using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Read2Me.App.Live;
using Read2Me.AppData.Entities;
using Read2Me.Services;
using Read2Me.Services.Llm;

namespace Read2Me.App.Api
{
    public sealed record LlmModelsResponse(IReadOnlyList<string> Models);

    /// <param name="ConnectionId">The live hub connection that receives the run's <c>llmTest</c> message.</param>
    public sealed record LlmTestRequest(string? Prompt = null, string? ConnectionId = null);
    public sealed record LlmTestStatusResponse(bool Running, int? ConfigId);

    /// <summary>One stored attribution chain rung.</summary>
    /// <param name="PromptStyle">Null stores no style: the rung inherits its config's own.</param>
    public sealed record AttributionChainStepDto(int ConfigId, bool Thinking, AttributionPromptStyle? PromptStyle = null);
    public sealed record AttributionChainRequest(IReadOnlyList<AttributionChainStepDto>? Steps = null, bool SelfConsistency = false);

    /// <summary>A rung as attribution runs it.</summary>
    /// <param name="PromptStyle">The <em>effective</em> style — the rung's own when it set one, else the config's.</param>
    public sealed record ResolvedChainStepDto(LlmConfigResponse Config, bool Thinking, AttributionPromptStyle PromptStyle);
    /// <summary>
    /// The stored chain, plus <paramref name="Resolved"/> (the chain attribution runs: deduped, and the default
    /// config alone when <paramref name="Steps"/> is empty) and every config a step may name.
    /// </summary>
    public sealed record AttributionChainResponse(
        IReadOnlyList<AttributionChainStepDto> Steps,
        bool SelfConsistency,
        IReadOnlyList<ResolvedChainStepDto> Resolved,
        IReadOnlyList<LlmConfigResponse> Available);

    /// <summary>The LLM settings page's endpoints beyond the generic config area (Angular ticket 21).</summary>
    public static class LlmSettingsEndpoints
    {
        public static void MapLlmSettingsEndpoints(this IEndpointRouteBuilder endpoints)
        {
            var group = endpoints.MapGroup("/api/settings/llm");

            group.MapPost("/models", GetModelsAsync)
                .WithSummary("Model ids the server behind a config offers. The body is an LLM config and need not be saved; its id names the saved config whose key an absent apiKey uses. 422 with the reason when the server cannot be asked, or when it isn't the server the saved key was entered for.");

            group.MapPost("/{id:int}/test", StartTestAsync).RefusedWhileSetupCheckRuns()
                .WithSummary("Send a free-text test prompt to one config (202). Tokens stream on /hubs/live group stream:llm, wrapped in runStarted/runEnded; llmTest { kind: done | failed | cancelled } goes to the connectionId in the body. 409 while a test is already running.");
            // One test runs at a time, so the id only addresses the route: whatever is running stops.
            group.MapPost("/{id:int}/test/cancel", (int id, LlmTestRunCoordinator runs) =>
                {
                    runs.Cancel();
                    return TypedResults.NoContent();
                })
                .WithSummary("Stop the running test send (one runs at a time, whichever config it targets). Harmless when nothing is running. 204.");
            group.MapGet("/test", (LlmTestRunCoordinator runs) =>
                    TypedResults.Ok(new LlmTestStatusResponse(runs.RunningConfigId is not null, runs.RunningConfigId)))
                .WithSummary("Whether a test send is in flight, for a client that missed its llmTest message.");

            group.MapGet("/attribution-chain", GetChainAsync)
                .WithSummary("The attribution escalation chain: stored steps in order, the self-consistency flag, the chain as attribution resolves it (an empty chain falls back to the default config) and every config a step may name.");
            group.MapPut("/attribution-chain", SetChainAsync)
                .WithSummary("Replace the attribution chain and the self-consistency flag. Exact duplicate steps collapse. 422 when a step names no config.");
        }

        private static async Task<Results<Ok<LlmModelsResponse>, ProblemHttpResult>> GetModelsAsync(
            LlmConfigRequest request, LlmSettingsService settings, ILlmClient client, CancellationToken ct)
        {
            var saved = (await settings.GetAllConfigsAsync()).Find(c => c.Id == request.Id);
            if (request.ToConfig(saved).Failed(out var config, out var refusal))
                return refusal;

            try
            {
                return TypedResults.Ok(new LlmModelsResponse(await client.GetModelsAsync(config, ct)));
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                return TypedResults.Problem(ex.Message, statusCode: StatusCodes.Status422UnprocessableEntity);
            }
        }

        private static async Task<Results<Accepted, NotFound, ProblemHttpResult>> StartTestAsync(
            int id, LlmTestRequest request, LlmSettingsService settings, LlmTestRunCoordinator runs)
        {
            if (string.IsNullOrWhiteSpace(request.Prompt))
                return TypedResults.Problem("A prompt is required.", statusCode: StatusCodes.Status400BadRequest);
            if ((await settings.GetAllConfigsAsync()).FirstOrDefault(c => c.Id == id) is not { } config)
                return TypedResults.NotFound();

            return runs.TryStart(config, request.Prompt, request.ConnectionId)
                ? TypedResults.Accepted((string?)null)
                : TypedResults.Problem("A test send is already running.", statusCode: StatusCodes.Status409Conflict);
        }

        private static async Task<Ok<AttributionChainResponse>> GetChainAsync(LlmSettingsService settings) =>
            TypedResults.Ok(await ReadChainAsync(settings));

        private static async Task<Results<Ok<AttributionChainResponse>, ProblemHttpResult>> SetChainAsync(AttributionChainRequest request, LlmSettingsService settings)
        {
            var steps = request.Steps ?? [];
            var known = (await settings.GetAllConfigsAsync()).Select(c => c.Id).ToHashSet();
            if (steps.FirstOrDefault(s => !known.Contains(s.ConfigId)) is { } orphan)
                return TypedResults.Problem($"No LLM config has id {orphan.ConfigId}.",
                    statusCode: StatusCodes.Status422UnprocessableEntity);

            // The walk dedupes on the exact triple anyway, so a stored duplicate would be a row the
            // chain never runs.
            var entries = steps
                .Select(s => new AttributionChainEntry(s.ConfigId, s.Thinking, s.PromptStyle))
                .Distinct()
                .ToList();
            await settings.SetAttributionChainEntriesAsync(entries);
            if (await settings.GetSelfConsistencyAsync() != request.SelfConsistency)
                await settings.SetSelfConsistencyAsync(request.SelfConsistency);
            return TypedResults.Ok(await ReadChainAsync(settings));
        }

        private static async Task<AttributionChainResponse> ReadChainAsync(LlmSettingsService settings)
        {
            var entries = await settings.GetAttributionChainEntriesAsync();
            var resolved = await settings.GetAttributionChainAsync();
            return new AttributionChainResponse(
                [.. entries.Select(e => new AttributionChainStepDto(e.ConfigId, e.Thinking, e.Style))],
                await settings.GetSelfConsistencyAsync(),
                [.. resolved.Select(s => new ResolvedChainStepDto(LlmConfigResponse.From(s.Config), s.Thinking, s.Style))],
                [.. (await settings.GetAllConfigsAsync()).Select(LlmConfigResponse.From)]);
        }
    }
}
