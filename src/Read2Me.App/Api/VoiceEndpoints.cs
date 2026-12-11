using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.AspNetCore.Routing;
using Microsoft.OpenApi;
using Read2Me.App.Characters;
using Read2Me.App.Services;
using Read2Me.Core.Audio;
using Read2Me.Core.IO;
using Read2Me.Core.Models;
using Read2Me.Data.Enums;
using Read2Me.Services;
using Read2Me.Services.Audio;
using Read2Me.Services.Audio.VoiceDesign;
using Read2Me.Services.Events;
using Read2Me.Services.History;
using Read2Me.Services.Llm;
using Read2Me.Services.Mutations;
using VoiceEntity = Read2Me.Data.Entities.Voice;

namespace Read2Me.App.Api
{
    /// <summary>
    /// A voice as the cast page shows it. <see cref="IsEdited"/> is the on-disk invariant
    /// (<see cref="IVoiceOriginalStore.Exists"/>): the audio has been through the voice editor, so
    /// fresh audio would discard that edit. The two override JSONs are sparse patches over the
    /// active provider's settings, keyed as the provider's settings schema lists them.
    /// <see cref="ReferenceSeconds"/> is the stored audio's length (null without audio), and
    /// <see cref="ReferenceWarning"/> is set when it is over the Reference Limit's soft limit.
    /// </summary>
    public sealed record VoiceDto(
        Guid Id, Guid CharacterId, string Name, string? Description, VoiceSource Source,
        string? DesignPrompt, string? Transcript, string? AudioFileName, bool IsEdited,
        string? VoiceDesignSettingsOverrideJson, string? TtsSettingsOverrideJson,
        double? ReferenceSeconds, string? ReferenceWarning);
    public sealed record CharacterVoicesDto(Guid? DefaultVoiceId, IReadOnlyList<VoiceDto> Voices);
    public sealed record VoiceBatchStartRequest(bool RegenerateAll = false);
    public sealed record VoiceBatchStatusDto(
        bool IsRunning, int Processed, int Total, int Failed,
        string? CurrentVoiceName, string? CurrentOperation, string? LastError);
    /// <param name="DesignPrompt">An unsaved prompt to design from instead of the stored one; it is stored with the take.</param>
    public sealed record GenerateVoiceAudioRequest(string? DesignPrompt = null);
    /// <param name="ReferenceSeconds">The stored take's length, as <see cref="VoiceDto"/> reports it.</param>
    /// <param name="ReferenceWarning">Set over the 15 s soft Reference Limit: the take was kept.</param>
    public sealed record GenerateVoiceAudioResponse(
        string AudioFileName, string Transcript, double? ReferenceSeconds, string? ReferenceWarning);
    public sealed record TranscribeVoiceResponse(string Transcript);
    public sealed record RenderedDesignPromptResponse(string Prompt);
    public sealed record GenerateDesignPromptRequest(string Prompt);
    public sealed record GenerateDesignPromptResponse(string DesignPrompt);

    public static class VoiceEndpoints
    {
        /// <summary>The largest reference-audio upload accepted: 200 MB.</summary>
        public const long MaxAudioBytes = 200L * 1024 * 1024;

        private static readonly HashSet<string> AudioExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".wav", ".mp3", ".flac", ".ogg", ".m4a", ".aac", ".opus", ".webm",
        };

        public static void MapVoiceEndpoints(this IEndpointRouteBuilder endpoints)
        {
            endpoints.MapGet("/api/projects/{folder}/characters/{characterId:guid}/voices", GetVoicesAsync)
                .ReadsAt()
                .WithSummary("A character's voices and its default voice id.");
            endpoints.MapGet("/api/projects/{folder}/voices/{voiceId:guid}", GetVoiceAsync)
                .ReadsAt()
                .WithSummary("One voice by id, with isEdited (its audio has been through the voice editor), both settings overrides, and referenceSeconds / referenceWarning (set over the 15 s soft Reference Limit), read from the stored WAV.");
            endpoints.MapPut("/api/projects/{folder}/voices/{voiceId:guid}/audio", UploadAudioAsync)
                .RecordsStep("Upload voice audio", StepAction.Voice)
                .DisableAntiforgery()
                .WithSummary("Upload or replace a voice's reference audio: multipart field 'file' (audio, 200 MB max). Normalises, stores and commits in one step; answers the updated voice. Any earlier voice-editor edit is discarded. 422 when the normalised reference is over the Reference Limit's hard limit (30 s / 5 MiB), with nothing stored; over the soft limit (15 s) it is stored and the voice's referenceWarning is set.");
            endpoints.MapPost("/api/projects/{folder}/voices/{voiceId:guid}/transcribe", TranscribeAsync).RefusedWhileSetupCheckRuns()
                .RecordsStep("Transcribe voice", StepAction.Voice)
                .WithSummary("Transcribe a voice's reference audio with the active transcription service and store the result as its transcript. 422 without audio or an active service; 409 while the project is restoring; 404 when the voice is gone.");
            endpoints.MapPost("/api/projects/{folder}/characters/{characterId:guid}/design-prompt/render", RenderDesignPromptAsync)
                .RecordsNoStep("Renders a template; nothing is written.")
                .WithSummary("The voice-design prompt template rendered for this character (book, author, name). Nothing is persisted; edit it and send it to /generate.");
            endpoints.MapPost("/api/projects/{folder}/characters/{characterId:guid}/design-prompt/generate", GenerateDesignPromptAsync).RefusedWhileSetupCheckRuns()
                .RecordsNoStep("Asks the LLM; nothing is written.")
                .WithSummary("Ask the LLM for a voice design prompt from a rendered prompt. Synchronous; publishes the LLM run on the live hub. Nothing is persisted — set it on a voice with SetVoiceDesignPrompt.");
            endpoints.MapPost("/api/projects/{folder}/characters/{characterId:guid}/voices/{voiceId:guid}/generate-audio", GenerateAudioAsync).RefusedWhileSetupCheckRuns()
                .RecordsStep("Generate voice audio", StepAction.Voice)
                .WithSummary("Synthesise reference audio for one generated voice from its design prompt. An optional body { designPrompt } designs from that prompt instead and stores it with the take, so an unsaved prompt edit and its audio land in one request (nothing is stored if synthesis fails). Synchronous; takes tens of seconds. 503 \"TTS busy, try again\" when the TTS runtime is generating with another model; 422 when the take is over the 30 s hard Reference Limit (nothing stored). referenceWarning is set over the 15 s soft limit.")
                .AddOpenApiOperationTransformer(OptionalJsonBody<GenerateVoiceAudioRequest>);
            endpoints.MapPost("/api/projects/{folder}/voice-batch/prompts", StartPromptBatch).RefusedWhileSetupCheckRuns()
                .RecordsNoStep("Starts the voice batch; what it commits is recorded as it lands.")
                .WithSummary("Start the voice-plan batch: one LLM call per character without voices (regenerateAll replans every character). Poll /api/voice-batch/status.");
            endpoints.MapPost("/api/projects/{folder}/voice-batch/audio", StartAudioBatch).RefusedWhileSetupCheckRuns()
                .RecordsNoStep("Starts the voice batch; what it commits is recorded as it lands.")
                .WithSummary("Start the voice-audio batch: synthesise every generated voice that has a design prompt but no audio. Poll /api/voice-batch/status.");
            endpoints.MapGet("/api/voice-batch/status",
                    (VoiceBatchRunner runner) => TypedResults.Ok(new VoiceBatchStatusDto(
                        runner.IsRunning, runner.Processed, runner.Total, runner.Failed,
                        runner.CurrentVoiceName, runner.CurrentOperation, runner.LastError)))
                .WithSummary("Voice batch progress.");
            endpoints.MapPost("/api/voice-batch/cancel",
                    (VoiceBatchRunner runner) => { runner.Cancel(); return TypedResults.NoContent(); })
                .WithSummary("Cancel the running voice batch. 204, also when none is running.");
        }

        /// <summary>
        /// Describes a body the handler reads by hand (so a bodyless call still matches the route) as
        /// an optional JSON body, the way a bound parameter would have been described.
        /// </summary>
        private static async Task OptionalJsonBody<TBody>(
            OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken ct)
        {
            operation.RequestBody = new OpenApiRequestBody
            {
                Required = false,
                Content = new Dictionary<string, IOpenApiMediaType>
                {
                    ["application/json"] = new OpenApiMediaType { Schema = await context.GetOrCreateSchemaAsync(typeof(TBody), null, ct) },
                },
            };
        }

        /// <summary>
        /// The reference's duration is read from the stored WAV's header on every call, not from a
        /// column, so it applies to voices stored before the Reference Limit existed and stays true
        /// after the voice editor rewrites the audio.
        /// </summary>
        internal static VoiceDto ToDto(
            ProjectFolderId folderId, VoiceEntity v, IVoiceOriginalStore originals, IFileSystem fs)
        {
            var durationMs = WavHeader.TryReadDurationMs(fs, folderId, v.AudioFileName);
            return new(
                v.Id, v.CharacterId, v.Name, v.Description, v.Source,
                v.DesignPrompt, v.Transcript, v.AudioFileName,
                originals.Exists(folderId, v.CharacterId, v.Id),
                v.VoiceDesignSettingsOverrideJson, v.TtsSettingsOverrideJson,
                ReferenceLimit.ReportedSeconds(durationMs),
                ReferenceLimit.SoftWarning(durationMs));
        }

        private static async Task<Results<Ok<CharacterVoicesDto>, NotFound>> GetVoicesAsync(
            string folder, Guid characterId, IFileSystem fs, ICharacterReader reader, IVoiceOriginalStore originals)
        {
            if (!ProjectEndpoints.TryResolve(folder, fs, out var folderId))
                return TypedResults.NotFound();

            var voices = await reader.GetCharacterVoicesAsync(folderId, characterId);
            var defaultVoiceId = await reader.GetDefaultVoiceIdAsync(folderId, characterId);
            return TypedResults.Ok(new CharacterVoicesDto(
                defaultVoiceId,
                voices.Select(v => ToDto(folderId, v, originals, fs)).ToList()));
        }

        private static async Task<Results<Ok<VoiceDto>, NotFound>> GetVoiceAsync(
            string folder, Guid voiceId, IFileSystem fs, ICharacterReader reader, IVoiceOriginalStore originals)
        {
            if (!ProjectEndpoints.TryResolve(folder, fs, out var folderId))
                return TypedResults.NotFound();

            var voice = await reader.GetVoiceAsync(folderId, voiceId);
            return voice is null ? TypedResults.NotFound() : TypedResults.Ok(ToDto(folderId, voice, originals, fs));
        }

        /// The orchestrator stores the recording and commits the Book mutation that names it
        /// together (ADR 0007).
        private static async Task<Results<Ok<VoiceDto>, NotFound, ProblemHttpResult>> UploadAudioAsync(
            string folder, Guid voiceId, HttpRequest request, IFileSystem fs, ICharacterReader reader,
            IVoiceOriginalStore originals, VoiceOrchestrator orchestrator, MutationOrigin origin, CancellationToken ct)
        {
            if (!ProjectEndpoints.TryResolve(folder, fs, out var folderId))
                return TypedResults.NotFound();

            var voice = await reader.GetVoiceAsync(folderId, voiceId);
            if (voice is null)
                return TypedResults.NotFound();

            // Kestrel's default body cap is 30 MB; a voice upload may be up to 200 MB.
            var sizeFeature = request.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>();
            if (sizeFeature is { IsReadOnly: false })
                sizeFeature.MaxRequestBodySize = MaxAudioBytes;

            var (upload, refusal) = await UploadedFile.ReadAsync(
                request, AudioExtensions, MaxAudioBytes, "Voice audio must be 200 MB or smaller.", ct);
            if (upload is null)
                return refusal!;

            var character = (await reader.GetCharactersWithAliasesAsync(folderId))
                .SingleOrDefault(c => c.Id == voice.CharacterId);

            OriginHeader.Apply(request, origin);
            try
            {
                await using var stream = upload.File.OpenReadStream();
                await orchestrator.RecordUploadedAudioAsync(new AudioStoreRequest
                {
                    FolderId = folderId,
                    CharacterId = voice.CharacterId,
                    CharacterName = character?.Name ?? string.Empty,
                    CharacterAliases = character?.Aliases?.Select(a => a.Name).ToList() ?? [],
                    VoiceId = voice.Id,
                    VoiceName = voice.Name,
                    Source = stream,
                    Extension = upload.Extension,
                }, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return TypedResults.Problem(ex.Message, statusCode: StatusCodes.Status422UnprocessableEntity);
            }

            var updated = await reader.GetVoiceAsync(folderId, voiceId);
            return updated is null ? TypedResults.NotFound() : TypedResults.Ok(ToDto(folderId, updated, originals, fs));
        }

        /// Transcribe, then commit the transcript.
        private static async Task<Results<Ok<TranscribeVoiceResponse>, NotFound, ProblemHttpResult>> TranscribeAsync(
            string folder, Guid voiceId, HttpRequest request, IFileSystem fs, ICharacterReader reader,
            VoiceOrchestrator orchestrator, BookMutations mutations, MutationOrigin origin, CancellationToken ct)
        {
            if (!ProjectEndpoints.TryResolve(folder, fs, out var folderId))
                return TypedResults.NotFound();

            var voice = await reader.GetVoiceAsync(folderId, voiceId);
            if (voice is null)
                return TypedResults.NotFound();
            if (voice.AudioFileName is null)
                return TypedResults.Problem("Voice has no reference audio to transcribe.", statusCode: StatusCodes.Status422UnprocessableEntity);

            string transcript;
            try
            {
                using var stream = orchestrator.OpenAudioStream(folderId, voice.AudioFileName);
                if (stream is null)
                    return TypedResults.Problem("Could not open the voice audio file.", statusCode: StatusCodes.Status422UnprocessableEntity);
                transcript = await orchestrator.TranscribeAsync(
                    folderId, voice.Id, stream, Path.GetFileName(voice.AudioFileName), ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return TypedResults.Problem(ex.Message, statusCode: StatusCodes.Status422UnprocessableEntity);
            }

            OriginHeader.Apply(request, origin);
            return TranscriptAnswer(
                await mutations.CommitAsync(new SetVoiceTranscriptMutation(folderId, voice.Id, transcript), ct), transcript, ct);
        }

        /// <summary>
        /// What committing the transcript answers. A refusal answers by its kind (#357): a Restore
        /// begun mid-transcribe is 409, a voice deleted meanwhile 404, and a cancelled one never answers.
        /// </summary>
        internal static Results<Ok<TranscribeVoiceResponse>, NotFound, ProblemHttpResult> TranscriptAnswer(
            BookMutationOutcome outcome, string transcript, CancellationToken ct) =>
            outcome is BookMutationOutcome.Rejected rejected
                ? MutationRefusalProblem.From(rejected, ct)
                : TypedResults.Ok(new TranscribeVoiceResponse(transcript));

        /// The voice-design prompt template rendered for one character, with the book's title and author.
        private static async Task<Results<Ok<RenderedDesignPromptResponse>, NotFound>> RenderDesignPromptAsync(
            string folder, Guid characterId, IFileSystem fs, ICharacterReader reader,
            IProjectCatalogReader catalog, VoiceOrchestrator orchestrator)
        {
            if (!ProjectEndpoints.TryResolve(folder, fs, out var folderId))
                return TypedResults.NotFound();

            var character = (await reader.GetCharactersWithAliasesAsync(folderId))
                .SingleOrDefault(c => c.Id == characterId);
            if (character is null)
                return TypedResults.NotFound();

            var project = await catalog.GetProjectAsync(folderId);
            var prompt = await orchestrator.BuildRenderedPromptAsync(
                project?.BookTitle ?? string.Empty, project?.Author ?? string.Empty, character.Name);
            return TypedResults.Ok(new RenderedDesignPromptResponse(prompt));
        }

        /// A single voice design is a
        /// Throughput Run of one, bracketed so the live hub's LLM stream shows it as a run.
        private static async Task<Results<Ok<GenerateDesignPromptResponse>, NotFound, ProblemHttpResult>> GenerateDesignPromptAsync(
            string folder, Guid characterId, GenerateDesignPromptRequest? body, IFileSystem fs,
            ICharacterReader reader, VoiceOrchestrator orchestrator,
            EventBroadcaster<LlmStreamEvent> llmEvents, CancellationToken ct)
        {
            if (!ProjectEndpoints.TryResolve(folder, fs, out var folderId))
                return TypedResults.NotFound();
            if (string.IsNullOrWhiteSpace(body?.Prompt))
                return TypedResults.Problem("Field 'prompt' is required.", statusCode: StatusCodes.Status400BadRequest);

            if ((await reader.GetCharactersWithAliasesAsync(folderId)).All(c => c.Id != characterId))
                return TypedResults.NotFound();

            llmEvents.Publish(new RunStarted());
            try
            {
                var designPrompt = await orchestrator.GenerateWithPromptAsync(body.Prompt, ct);
                return TypedResults.Ok(new GenerateDesignPromptResponse(designPrompt));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return TypedResults.Problem(ex.Message, statusCode: StatusCodes.Status422UnprocessableEntity);
            }
            finally
            {
                llmEvents.Publish(new RunEnded());
            }
        }

        /// Mirrors GenerateAudioPhase.RunStepAsync for a single voice; the generator
        /// persists the result (SetVoiceGeneratedCommand) itself.
        private static async Task<Results<Ok<GenerateVoiceAudioResponse>, NotFound, ProblemHttpResult>> GenerateAudioAsync(
            string folder, Guid characterId, Guid voiceId, HttpRequest request, IFileSystem fs,
            ICharacterReader reader, VoiceOrchestrator orchestrator, CancellationToken ct)
        {
            if (!ProjectEndpoints.TryResolve(folder, fs, out var folderId))
                return TypedResults.NotFound();

            // Read by hand rather than bound: an endpoint that declares a JSON body is not matched by a
            // bodyless POST at all (the /api fallback answers it 404), and bodyless is the common call.
            GenerateVoiceAudioRequest? body = null;
            if (request.HasJsonContentType())
            {
                try
                {
                    body = await request.ReadFromJsonAsync<GenerateVoiceAudioRequest>(ct);
                }
                catch (JsonException ex)
                {
                    return TypedResults.Problem($"Invalid body: {ex.Message}", statusCode: StatusCodes.Status400BadRequest);
                }
            }

            var character = (await reader.GetCharactersWithAliasesAsync(folderId))
                .SingleOrDefault(c => c.Id == characterId);
            if (character is null)
                return TypedResults.NotFound();

            var voice = (await reader.GetCharacterVoicesAsync(folderId, characterId))
                .SingleOrDefault(v => v.Id == voiceId);
            if (voice is null)
                return TypedResults.NotFound();
            // An unsaved prompt from the caller wins: the take's commit stores whichever prompt it was designed from.
            var designPrompt = string.IsNullOrWhiteSpace(body?.DesignPrompt) ? voice.DesignPrompt : body.DesignPrompt;
            if (string.IsNullOrWhiteSpace(designPrompt))
                return TypedResults.Problem("Voice has no design prompt. Send one as designPrompt, or set one first (SetVoiceDesignPrompt command or the prompt batch).",
                    statusCode: StatusCodes.Status422UnprocessableEntity);

            var result = await orchestrator.GenerateVoiceAudioAsync(new VoiceGenerationRequest
            {
                FolderId = folderId,
                CharacterId = character.Id,
                CharacterName = character.Name,
                CharacterAliases = character.Aliases?.Select(a => a.Name).ToList() ?? [],
                VoiceId = voice.Id,
                VoiceName = voice.Name,
                DesignPrompt = designPrompt,
                SettingsOverrideJson = voice.VoiceDesignSettingsOverrideJson,
            }, ct);

            if (result.IsSuccess)
                return TypedResults.Ok(new GenerateVoiceAudioResponse(result.AudioFileName!, result.Transcript ?? string.Empty,
                    result.ReferenceSeconds, result.ReferenceWarning));
            // Busy is transient, not a failed generation: the caller should just try again.
            return TypedResults.Problem(result.ErrorMessage ?? "Voice audio generation failed.",
                statusCode: result.IsBusy ? StatusCodes.Status503ServiceUnavailable : StatusCodes.Status422UnprocessableEntity);
        }

        private static Results<Accepted<StartedResponse>, NotFound, ProblemHttpResult> StartPromptBatch(
            string folder, VoiceBatchStartRequest? body, IFileSystem fs, VoiceBatchRunner runner)
        {
            if (!ProjectEndpoints.TryResolve(folder, fs, out var folderId))
                return TypedResults.NotFound();

            return BatchStarted(runner.StartGeneratePrompts(folderId, body?.RegenerateAll ?? false));
        }

        private static Results<Accepted<StartedResponse>, NotFound, ProblemHttpResult> StartAudioBatch(string folder, IFileSystem fs, VoiceBatchRunner runner)
        {
            if (!ProjectEndpoints.TryResolve(folder, fs, out var folderId))
                return TypedResults.NotFound();

            return BatchStarted(runner.StartGenerateAudio(folderId));
        }

        private static Results<Accepted<StartedResponse>, NotFound, ProblemHttpResult> BatchStarted(VoiceBatchStart start) => start switch
        {
            VoiceBatchStart.Started => TypedResults.Accepted((string?)null, new StartedResponse(true)),
            VoiceBatchStart.AlreadyRunning => TypedResults.Problem("A voice batch is already running.", statusCode: StatusCodes.Status409Conflict),
            VoiceBatchStart.Refused(var refusal) => StepReads.Refused(refusal),
            var other => throw new InvalidOperationException($"Unhandled {other}."),
        };
    }
}
