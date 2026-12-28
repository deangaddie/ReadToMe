using Read2Me.Core.Models;

namespace Read2Me.Services.History;

/// <summary>
/// The work a <b>Background run</b> is made of: the Character Queue (attribution, or a Delivery cue
/// run) or the voice batch.
/// </summary>
public enum BackgroundRunKind { Attribution, DeliveryCues, VoiceBatch }

/// <summary>
/// Each project's open <b>Background run</b> (context/history.md) as a step scope: from the moment
/// the project goes idle → busy on the Character Queue or the voice batch until both have drained,
/// been cancelled or failed. The run tracker says when each kind starts and ends; run work commits
/// into the run through <see cref="HistoryStepScope.JoinBackgroundRuns"/>.
/// <para>
/// Like a request's scope, the step is created by the run's first state commit, so a run that
/// changed nothing leaves no step, and a commit from anyone else splits it into parts. Runs that
/// overlap share one step. Each step is labelled from the run work that landed in it, so
/// "Attribution and voice batch" names only a step both wrote to. Results the run commits record
/// nothing, so they never split it.
/// </para>
/// </summary>
public sealed class BackgroundRuns(ProjectHistory history)
{
    private readonly object _lock = new();
    private readonly Dictionary<ProjectFolderId, Run> _runs = [];

    /// <summary>
    /// <paramref name="kind"/> made <paramref name="folder"/> busy: opens the project's run, or
    /// joins the one already open.
    /// </summary>
    public void Started(ProjectFolderId folder, BackgroundRunKind kind)
    {
        lock (_lock)
        {
            if (!_runs.TryGetValue(folder, out var run))
            {
                var kinds = new HashSet<BackgroundRunKind> { kind };
                _runs[folder] = run = new Run(new HistoryStepScope.OpenScope(
                    folder, LabelOf(kinds), HistoryStepKind.BackgroundRun, ActionOf(kinds)));
            }
            run.Busy.Add(kind);
        }
    }

    /// <summary>
    /// <paramref name="kind"/> no longer keeps <paramref name="folder"/> busy. <paramref name="ending"/>
    /// says how it ended ("212 of 340 paragraphs, cancelled", "3 paragraphs failed"), or is null
    /// when it drained with nothing failed. Once no kind is busy the run closes its step, with every ending in its note.
    /// </summary>
    public Task EndedAsync(ProjectFolderId folder, BackgroundRunKind kind, string? ending = null)
    {
        Run? closing;
        lock (_lock)
        {
            if (!_runs.TryGetValue(folder, out var run) || !run.Busy.Remove(kind))
                return Task.CompletedTask;
            if (ending is not null)
                run.Endings.Add(ending);
            if (run.Busy.Count > 0)
                return Task.CompletedTask;
            _runs.Remove(folder);
            closing = run;
        }

        return history.CloseAsync(
            closing.Scope, closing.Endings.Count == 0 ? null : string.Join(StepNotes.Separator, closing.Endings));
    }

    /// <summary>The project's open run, as the scope its work commits into; null when none is open.</summary>
    internal HistoryStepScope.OpenScope? For(ProjectFolderId folder)
    {
        lock (_lock)
            return _runs.GetValueOrDefault(folder)?.Scope;
    }

    /// <summary>
    /// "Attribution", "Write delivery cues" or "Voice batch"; a step with work of several in it names
    /// each: "Attribution and voice batch", "Attribution, delivery cues and voice batch".
    /// </summary>
    internal static string LabelOf(IReadOnlySet<BackgroundRunKind> kinds)
    {
        if (kinds.Count == 1 && kinds.Contains(BackgroundRunKind.DeliveryCues))
            return "Write delivery cues";
        var names = kinds.Order().Select(k => k switch
        {
            BackgroundRunKind.Attribution => "attribution",
            BackgroundRunKind.DeliveryCues => "delivery cues",
            _ => "voice batch",
        }).ToList();
        var label = names.Count == 1 ? names[0] : $"{string.Join(", ", names.SkipLast(1))} and {names[^1]}";
        return char.ToUpperInvariant(label[0]) + label[1..];
    }

    /// <summary>Attribution for a step with work of the Character Queue in it, else Voice: the voice batch alone.</summary>
    internal static StepAction ActionOf(IReadOnlySet<BackgroundRunKind> kinds) =>
        kinds.Contains(BackgroundRunKind.Attribution) || kinds.Contains(BackgroundRunKind.DeliveryCues)
            ? StepAction.Attribution
            : StepAction.Voice;

    private sealed class Run(HistoryStepScope.OpenScope scope)
    {
        public HistoryStepScope.OpenScope Scope { get; } = scope;
        public HashSet<BackgroundRunKind> Busy { get; } = [];
        public List<string> Endings { get; } = [];
    }
}
