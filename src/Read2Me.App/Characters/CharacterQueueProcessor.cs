using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Read2Me.Core.Models;
using Read2Me.Data;
using Read2Me.Services;
using Read2Me.Services.Characters;
using Read2Me.Services.History;
using Read2Me.Services.Llm;
using Read2Me.Services.Mutations;
using Read2Me.Services.Queueing;

namespace Read2Me.App.Characters
{
    internal sealed class CharacterQueueProcessor(
        ICharacterQueue queue,
        AttributionRun run,
        CharacterResolver resolver,
        IUnattributedItemCounter reader,
        IProjectCatalogReader catalog,
        BookMutations mutations,
        HistoryStepScope stepScope,
        ILogger<CharacterQueueProcessor> logger) : ICharacterQueueProcessor
    {
        public async Task ProcessItemAsync(QueuedParagraph item, CancellationToken hostCt)
        {
            // What attribution commits — the stamps, and the characters and aliases it creates for
            // itself — is its project's Background run step in History. A Delivery cue run commits
            // nothing but its cues, which the loop below marks as that run's.
            stepScope.JoinBackgroundRuns(BackgroundRunKind.Attribution);

            // One narrator read per drained batch, per folder — never per item. A drain spans
            // folders, so the cache is keyed by folder; it lives no longer than this batch, so a
            // link changed mid-book is picked up by the next one.
            var narrators = new NarratorCache(catalog);

            using var linked = CancellationTokenSource.CreateLinkedTokenSource(hostCt, queue.ItemCancellationToken);
            var ct = linked.Token;

            // Drained items that have not received an outcome yet — failed wholesale if processing
            // throws, so no drained item is silently dropped. Whittled down as the stream decides each.
            // One whose speakers are saved is held as its outcome carried it, so it runs again only for
            // its cues.
            var pending = new Dictionary<WorkItemKey, QueuedParagraph> { [item.Key] = item };

            try
            {
                // Drain the whole queue and run the primary across all of it before any escalation
                // (queue-wide escalation: one model burst per chain step, no per-item swap). The
                // drained items keep their Queued status; only the in-flight LLM chunk (batch size)
                // flips to Processing, via the ChunkStarted callback, so the tree shows the true
                // batch being worked rather than the whole queue. An item its chunk left suspect
                // drops back to Queued (ItemDeferred) — it is waiting on a later escalation step,
                // not being worked, so it must not linger on the Processing chip.
                IReadOnlyList<QueuedParagraph> queued = queue.DrainAll(item);
                pending = queued.ToDictionary(q => q.Key);

                logger.LogInformation("Processing {Count} paragraph(s) starting at {ParagraphId} in {Folder}",
                    queued.Count, item.ParagraphId, item.Folder);

                void MarkChunkProcessing(IReadOnlyList<QueuedParagraph> chunk)
                {
                    foreach (var c in chunk)
                        queue.MarkProcessing(c);
                }

                var callbacks = new AttributionQueueCallbacks(
                    ChunkStarted: MarkChunkProcessing,
                    ItemDeferred: queue.MarkDeferred,
                    IsSuperseded: queue.IsSuperseded);

                var sw = Stopwatch.StartNew();
                await foreach (var (streamItem, outcome) in
                    run.RunAsync(queued, callbacks, ct))
                {
                    // Attribution took its place while its question was out: that run decides it.
                    if (queue.IsSuperseded(streamItem))
                    {
                        pending.Remove(streamItem.Key);
                        continue;
                    }

                    stepScope.JoinBackgroundRuns(streamItem.RunKind);

                    // Its speakers are saved now; the paragraph stays pending until its cues are in.
                    if (outcome.IsPartial)
                    {
                        await ApplyAnswerAsync(streamItem, outcome.Answer!, narrators, ct);
                        pending[streamItem.Key] = streamItem;
                    }
                    else
                    {
                        var elapsed = sw.Elapsed.TotalSeconds;
                        sw.Restart();
                        await ApplyOutcomeAsync(streamItem, outcome, elapsed, narrators, ct);
                        pending.Remove(streamItem.Key);
                    }

                    stepScope.JoinBackgroundRuns(BackgroundRunKind.Attribution);
                }
            }
            catch (OperationCanceledException) when (hostCt.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException)
            {
                // item-level cancel (CancelAll) — items already removed from _status by CancelAll
                logger.LogInformation("Cancelled paragraph {ParagraphId}", item.ParagraphId);
            }
            // A write inside the run (the Chapter style's character discovery, or a partial outcome)
            // was refused because the project began a Restore: the undecided paragraphs run again after it.
            catch (ProjectRestoringException)
            {
                foreach (var p in pending.Values)
                {
                    Log(p, new Disposition.RetryAfterRestore());
                    queue.Apply(p, new Disposition.RetryAfterRestore());
                }
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Failed processing paragraph {ParagraphId}", item.ParagraphId);
                foreach (var p in pending.Values)
                    queue.Apply(p, new Disposition.Failed(ex.Message));
            }
        }

        /// <summary>
        /// Decides the paragraph's fate and executes it. The policy itself is not here: phase 1 is
        /// <see cref="QueueDisposition.Decide"/> — provider behaviour and retry budgets, shared with
        /// the audio queue — and phase 2 is <see cref="CharacterDisposition.DecideApplied"/>. What
        /// stays is the apply and the probe, which need this processor's collaborators.
        /// </summary>
        private async Task ApplyOutcomeAsync(
            QueuedParagraph item, AttributionOutcome outcome, double elapsedSeconds,
            NarratorCache narrators, CancellationToken ct)
        {
            // The queue decides from provider behaviour, not from the answer's quality: an Ok answer
            // that left a speaker unidentified is still an answer, and whether the paragraph is
            // finished is settled after the apply, from the items. See WorkOutcome. The second
            // argument is "the rung produced an answer", not "the answer stamped something" — an
            // answer that named no item is still an answer, and its trigger decides escalation.
            var plan = QueueDisposition.Decide(outcome.Work, outcome.Answer is not null, item.Attempts);

            var disposition = plan switch
            {
                Plan.ApplyFirst => await ApplyAndDecideAsync(item, outcome, elapsedSeconds, narrators, ct),

                // Phase 1's one settling arm is the empty paragraph.
                Plan.Now { D: Disposition.Unfinished unfinished } => EmptyParagraph(item, unfinished, elapsedSeconds),

                Plan.Now now => now.D,
            };

            Log(item, disposition);
            queue.Apply(item, disposition);
        }

        /// <summary>
        /// The <see cref="Plan.ApplyFirst"/> branch: apply the answer, probe what it left behind, and
        /// hand the residue to phase 2. The probe is only meaningful <em>after</em> a successful
        /// apply — which is why the decision that gates the apply runs first.
        /// </summary>
        private async Task<Disposition> ApplyAndDecideAsync(
            QueuedParagraph item, AttributionOutcome outcome, double elapsedSeconds,
            NarratorCache narrators, CancellationToken ct)
        {
            // A Restore that began under the answer is the shared step's: it asks again once the
            // Restore has finished.
            return await ApplyFirstStep.RunAsync(async () =>
            {
                await ApplyAnswerAsync(item, outcome.Answer!, narrators, ct);

                // A cue run leaves a line with no speaker as it found it: that isn't its work.
                if (item.IsCueRun)
                    return CharacterDisposition.DecideApplied(0, elapsedSeconds, outcome.Work.Reason);

                var unattributed = await reader.CountUnattributedCharacterItemsAsync(item.Folder, item.ParagraphId);
                if (unattributed > 0)
                    logger.LogInformation("Paragraph {ParagraphId} has {Count} unattributed item(s) after apply",
                        item.ParagraphId, unattributed);

                return CharacterDisposition.DecideApplied(unattributed, elapsedSeconds, outcome.Work.Reason);
            });
        }

        /// <summary>
        /// Narrates the decided transition. Running it is <see cref="ICharacterQueue.Apply"/>'s job;
        /// only the operator-facing story of why belongs to the processor.
        /// </summary>
        private void Log(QueuedParagraph item, Disposition disposition)
        {
            switch (disposition)
            {
                case Disposition.Complete complete:
                    logger.LogInformation("Completed paragraph {ParagraphId} in {Elapsed:F1}s",
                        item.ParagraphId, complete.Elapsed ?? 0);
                    break;

                case Disposition.Failed failed:
                    logger.LogWarning("Paragraph {ParagraphId} failed: {Reason}",
                        item.ParagraphId, failed.Reason);
                    break;

                case Disposition.RetryOnce:
                    logger.LogInformation("Paragraph {ParagraphId} service unavailable — requeuing",
                        item.ParagraphId);
                    break;

                case Disposition.RetryAfter retryAfter:
                    logger.LogInformation(
                        "Paragraph {ParagraphId} model still loading — requeuing in {Backoff:0.#}s (attempt {Attempt})",
                        item.ParagraphId, retryAfter.Delay.TotalSeconds, item.Attempts.Busies + 1);
                    break;

                case Disposition.RetryAfterRestore:
                    logger.LogInformation("Paragraph {ParagraphId} project is restoring — requeuing after the Restore",
                        item.ParagraphId);
                    break;
            }
        }

        /// <summary>
        /// The one settling disposition phase 1 can reach: an answer with nothing to apply, so
        /// nothing was attributed. Phase 1 cannot know this queue's elapsed figure — one stopwatch
        /// spans a whole drained batch here, rather than the store measuring from
        /// <c>MarkProcessing</c> — so the queue stamps it on the way past.
        /// </summary>
        private Disposition EmptyParagraph(
            QueuedParagraph item, Disposition.Unfinished unfinished, double elapsedSeconds)
        {
            logger.LogInformation("Paragraph {ParagraphId} speaker unknown", item.ParagraphId);
            return unfinished with { Elapsed = elapsedSeconds };
        }

        private Task ApplyAnswerAsync(
            QueuedParagraph item, AttributionAnswer answer, NarratorCache narrators, CancellationToken ct) =>
            item.IsCueRun ? ApplyCuesAsync(item, answer, ct) : ApplyAttributionsAsync(item, answer, narrators, ct);

        /// <summary>
        /// A <b>Delivery cue run</b>'s answer: only cues, each with the line as the question showed it,
        /// so the write can drop one whose line has changed since.
        /// </summary>
        private Task ApplyCuesAsync(QueuedParagraph item, AttributionAnswer answer, CancellationToken ct) =>
            CommitAsync(item, new WriteDeliveryCuesMutation(item.Folder, item.ParagraphId,
                [.. answer.Items.Select(a =>
                {
                    var asked = answer.Asked![a.Index];
                    return new CueAnswer(asked.ItemId, a.VoiceInstructions, asked.Text, asked.SpeakerId, asked.Cue);
                })]), ct);

        /// <summary>
        /// Turns the answer into one stamping command: each answered index becomes the item id it
        /// was recorded against at ask time, with its speaker resolved to a character id. Resolution
        /// happens here, not in the handler: an unlisted name that survived the escalation chain is
        /// the chain's final answer, so it earns a new Character.
        /// <para>
        /// An index with no id behind it — out of range, or naming a narration item, which nothing
        /// may stamp — is dropped without comment. Both mean the model answered about something that
        /// is not an attributable item, which the answer's own trigger has already accounted for.
        /// </para>
        /// </summary>
        private async Task ApplyAttributionsAsync(
            QueuedParagraph item, AttributionAnswer answer, NarratorCache narrators, CancellationToken ct)
        {
            // The map is the answer's own, recorded when its prompt was built — never re-resolved
            // positionally here, since the queue is asynchronous and the user may have edited the
            // paragraph since the ask (spec §1).
            var itemIds = answer.ItemIds;
            var narrator = await narrators.GetAsync(item.Folder, ct);
            var attributions = new List<ItemAttribution>(answer.Items.Count);
            foreach (var attributed in answer.Items)
            {
                if (attributed.Index < 0 || attributed.Index >= itemIds.Count) continue;
                if (itemIds[attributed.Index] is not { } itemId) continue;

                attributions.Add(new ItemAttribution(
                    itemId,
                    await ResolveSpeakerAsync(item.Folder, attributed.Speaker, narrator, ct),
                    string.IsNullOrWhiteSpace(attributed.VoiceInstructions)
                        ? null
                        : attributed.VoiceInstructions));
            }

            await CommitAsync(item, new AttributeParagraphItemsMutation(
                item.Folder, item.ParagraphId, attributions, answer.SpeakersOnly), ct);
        }

        /// <summary>
        /// Straight to the write side (ADR 0007): the receipt this commit publishes is how every
        /// open Book View — in this tab or any other — converges on the stamps, so the
        /// queue neither patches a view nor publishes an event of its own.
        /// </summary>
        private async Task CommitAsync(QueuedParagraph item, BookMutation mutation, CancellationToken ct)
        {
            var outcome = await mutations.CommitAsync(mutation, ct);

            // A cancelled apply is a cancelled item, not a settled one — the legacy command path
            // threw here, and the drain's own handler is what turns that into "cancelled paragraph".
            outcome.ThrowIfCancelled(ct);

            // Refused while the project restores: the caller runs the paragraph again afterwards.
            if (outcome is BookMutationOutcome.Rejected { Activity.Kind: ActivityRefusalKind.Restoring })
                throw UncommittedArtifact.AsException(outcome, $"paragraph {item.ParagraphId} attributions", ct);

            // Every other refusal is expected and not the queue's business to retry: the paragraph
            // the answer names can have been deleted while the ask was in flight, and an answer that
            // agreed with what is already stamped changes nothing.
            if (outcome is BookMutationOutcome.Rejected rejected)
                logger.LogInformation("The answer for paragraph {ParagraphId} was not applied: {Reason} — {Message}",
                    item.ParagraphId, rejected.Reason, rejected.Message);
        }

        /// <summary>
        /// The one name→id chokepoint in the attribution path. Unknown speaker → null (nobody to
        /// stamp). The narrator token on a dialog item is a wire alias of the linked character, so it
        /// stamps that character; unlinked it stamps <b>nobody</b>, rather than crediting a spoken
        /// line to the seed Narrator row — which by definition is not in the scene, and whose stamp
        /// would make the item look attributed and hide it from the re-queue filter forever. Any
        /// other name resolves or is created.
        /// <para>
        /// Unlinked this is not a behaviour change for ordinary names: <c>Unlinked.CharacterId</c>
        /// <em>is</em> the seed id that <c>ResolveOrCreateAsync("narrator")</c> already lands on by
        /// name — only the narrator token's own answer moves.
        /// </para>
        /// </summary>
        private async Task<Guid?> ResolveSpeakerAsync(
            ProjectFolderId folder, string speaker, NarratorIdentity narrator, CancellationToken ct)
        {
            if (AttributionWire.IsUnknownSpeaker(speaker))
                return null;

            if (AttributionWire.IsNarrator(speaker))
                return narrator.IsLinked ? narrator.CharacterId : null;

            return await resolver.ResolveOrCreateAsync(folder, speaker.Trim(), ct);
        }

        /// <summary>
        /// The drained batch's narrator links, one read per folder. A drain spans folders, so a single
        /// value would be wrong; a cache per batch keeps the read off the per-item path without
        /// outliving the work it was loaded for.
        /// </summary>
        private sealed class NarratorCache(IProjectCatalogReader catalog)
        {
            private readonly Dictionary<ProjectFolderId, NarratorIdentity> _byFolder = [];

            public async Task<NarratorIdentity> GetAsync(ProjectFolderId folder, CancellationToken ct)
            {
                if (_byFolder.TryGetValue(folder, out var known))
                    return known;

                var narrator = await catalog.GetNarratorAsync(folder, ct);
                _byFolder[folder] = narrator;
                return narrator;
            }
        }
    }
}
