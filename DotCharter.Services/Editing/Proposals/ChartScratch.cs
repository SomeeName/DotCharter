namespace DotCharter.Services.Editing.Proposals;

/// <summary>One step run on a scratch: its id (s1, s2, ...), the step, and the apply_scratch_steps call it came in.</summary>
public sealed record ChartScratchStep(string Id, ChartOperationStep Step, int Batch);

/// <summary>
///     The song audio of the project a scratch was copied from: its length in ms (0 for none), the audio file as the
///     session declares it and the project file, so the scratch's audio reads find the audio and its stems even once
///     another project is open.
/// </summary>
public sealed record ChartScratchMedia(double AudioLengthMs, string AudioFile, string ProjectPath)
{
    /// <summary>No audio and no project file.</summary>
    public static ChartScratchMedia None { get; } = new(0, "", "");
}

/// <summary>A step dropped because it fails when the steps run again after an undo, and why.</summary>
public sealed record ChartScratchDrop(string Step, ChartProposalRejection Rejection);

/// <summary>
///     A private copy of the open project that an AI app tries chart steps on. The steps run with the same planners
///     as <c>propose_steps</c>, but on the copy only: the live project, its undo history and the disk never see them. The
///     scratch keeps the copy as it was opened (<c>base</c>) and the steps it ran, so a step can be taken back by running
///     the others again on a fresh copy of the base, and <see cref="ProposalSteps" /> hands over only the net change as
///     one normal proposal against the live chart. Use it from one thread at a time (the MCP tools use it on the UI thread).
/// </summary>
public sealed class ChartScratch
{
    /// <summary>
    ///     The most steps one scratch may run. A big clean-up fits in one scratch, and so in one proposal, instead of
    ///     several that go stale against each other once one is applied; the memory limit still bounds the copy.
    /// </summary>
    public const int MaxSteps = 1000;

    /// <summary>The most named restore points one scratch keeps; each holds a copy of the project.</summary>
    public const int MaxSnapshots = 8;

    /// <summary>
    ///     The most memory one scratch may hold, as <see cref="ChartProjectFootprint" /> estimates it: the base, the copy
    ///     and every restore point. The largest base-game song clones to about 33 MB, so that song fits with its base, its
    ///     copy and three restore points; a median song (about 10 MB) fits with all eight.
    /// </summary>
    public const long MaxBytes = 192L * 1024 * 1024;

    private readonly ChartProject _base;
    private readonly long _baseBytes;
    private readonly Dictionary<string, (List<ChartScratchStep> Steps, ChartProject Project, long Bytes)> _snapshots = new(StringComparer.Ordinal);
    private List<ChartScratchStep> _steps = [];
    private int _nextStep;
    private int _nextBatch;

    internal ChartScratch(string id, string source, ChartProject live, DateTimeOffset now, ChartScratchMedia? media = null)
    {
        Id = id;
        Media = media ?? ChartScratchMedia.None;
        Source = source;
        ProjectId = live.ProjectId;
        BaseRevision = live.GetRevision();
        _base = ChartProjectCloner.Clone(live, retainIdentities: true);
        _baseBytes = ChartProjectFootprint.EstimateBytes(_base);
        Project = ChartProjectCloner.Clone(_base, retainIdentities: true);
        LastUsed = now;
    }

    public string Id { get; }

    /// <summary>The client that opened it; no other client can read or change it.</summary>
    public string Source { get; }

    /// <summary>The project it was copied from.</summary>
    public string ProjectId { get; }

    /// <summary>The song audio of the project it was copied from, as it was then.</summary>
    public ChartScratchMedia Media { get; }

    /// <summary>The live project's revision when it was copied.</summary>
    public long BaseRevision { get; }

    /// <summary>The copy the steps run on; a new object after an undo or a restore.</summary>
    public ChartProject Project { get; private set; }

    /// <summary>Every step run on the copy so far and still kept, in order.</summary>
    public IReadOnlyList<ChartOperationStep> Steps => [.. _steps.Select(s => s.Step)];

    /// <summary>The ids of <see cref="Steps" />, in the same order.</summary>
    public IReadOnlyList<string> StepIds => [.. _steps.Select(s => s.Id)];

    /// <summary>The names of the restore points, in no order.</summary>
    public IReadOnlyCollection<string> Snapshots => _snapshots.Keys;

    public DateTimeOffset LastUsed { get; internal set; }

    /// <summary>The estimated memory the scratch holds now: its base, its copy and its restore points.</summary>
    public long Bytes => _baseBytes + ChartProjectFootprint.EstimateBytes(Project) + _snapshots.Values.Sum(s => s.Bytes);

    /// <summary>The memory limit this scratch keeps to; <see cref="MaxBytes" /> unless a test lowers it.</summary>
    internal long ByteLimit { get; set; } = MaxBytes;

    /// <summary>
    ///     Runs <paramref name="steps" /> on the copy, all or none: when any step cannot run, the copy stays as it was and
    ///     every refusal comes back. New findings do not stop a step here; read them with get_findings, and
    ///     <see cref="ProposalSteps" /> checks the whole proposal as usual.
    /// </summary>
    public IReadOnlyList<ChartProposalRejection> Apply(IReadOnlyList<ChartOperationStep> steps, ChartOperationRegistry operations)
    {
        ArgumentNullException.ThrowIfNull(steps);
        ArgumentNullException.ThrowIfNull(operations);
        if (Refusal(steps) is { } refused) return [refused];
        var rejections = new List<ChartProposalRejection>();
        var plan = operations.PlanAll(Project, steps, rejections);
        if (rejections.Count > 0 || plan is null) return rejections.Count > 0 ? rejections : [NoChange("the steps change nothing")];
        // Steps that write outside the chart (the riff library) write nothing on a scratch.
        using (PlanTrial.Enter()) plan.Action.Execute();
        if (Bytes > ByteLimit)
        {
            using (PlanTrial.Enter()) plan.Action.Undo();
            return [new ChartProposalRejection(ChartProposalRejectionCodes.TooMany, OverLimit("the steps"))];
        }

        var batch = ++_nextBatch;
        _steps.AddRange(steps.Select(s => new ChartScratchStep($"s{++_nextStep}", s, batch)));
        return [];
    }

    /// <summary>
    ///     Drops the step <paramref name="stepId" /> (the last one when null) and runs the others again on a fresh copy of
    ///     the base, each apply_scratch_steps call's steps together as they first ran. A step that fails on that rerun is
    ///     dropped too and comes back with its reason. Null with <paramref name="refusal" /> when there is no such step.
    /// </summary>
    public IReadOnlyList<ChartScratchDrop>? Undo(string? stepId, ChartOperationRegistry operations, out string? refusal)
    {
        ArgumentNullException.ThrowIfNull(operations);
        var at = stepId is null ? _steps.Count - 1 : _steps.FindIndex(s => string.Equals(s.Id, stepId, StringComparison.Ordinal));
        refusal = at >= 0 ? null : stepId is null ? "the scratch has no step to undo" : $"the scratch has no step \"{stepId}\"; its steps are {string.Join(", ", StepIds)}";
        if (refusal is not null) return null;
        _steps.RemoveAt(at);
        return Replay(operations);
    }

    /// <summary>Keeps the copy and its steps as they are now under <paramref name="name" /> (replacing a point of that name); the reason when it cannot.</summary>
    public string? Snapshot(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (!_snapshots.ContainsKey(name) && _snapshots.Count >= MaxSnapshots)
            return $"a scratch keeps at most {MaxSnapshots} restore points; reuse a name: {string.Join(", ", _snapshots.Keys.Order(StringComparer.Ordinal))}";
        var bytes = ChartProjectFootprint.EstimateBytes(Project);
        var replaced = _snapshots.TryGetValue(name, out var old) ? old.Bytes : 0;
        if (Bytes - replaced + bytes > ByteLimit) return OverLimit("a restore point");
        _snapshots[name] = ([.. _steps], ChartProjectCloner.Clone(Project, retainIdentities: true), bytes);
        return null;
    }

    /// <summary>Puts the copy and its steps back as they were at <paramref name="name" />; false when there is no such point. The point stays.</summary>
    public bool Restore(string name)
    {
        if (!_snapshots.TryGetValue(name, out var point)) return false;
        _steps = [.. point.Steps];
        Use(ChartProjectCloner.Clone(point.Project, retainIdentities: true));
        return true;
    }

    /// <summary>
    ///     The steps to propose against <paramref name="live" />: the net change of the steps run on the copy
    ///     (<see cref="ChartScratchNet" />, so a removal and a re-add of the same thing cancel out). Refused when the live
    ///     project is another one, when the steps change nothing in the end, or when the live chart changed since the copy
    ///     was made where those steps work (the same footprint check a held proposal gets); steps that work on the whole
    ///     project need the live project unchanged.
    /// </summary>
    public IReadOnlyList<ChartOperationStep>? ProposalSteps(ChartProject live, ChartOperationRegistry operations, out ChartProposalRejection? refusal)
    {
        ArgumentNullException.ThrowIfNull(live);
        ArgumentNullException.ThrowIfNull(operations);
        if (!string.Equals(live.ProjectId, ProjectId, StringComparison.Ordinal))
        {
            refusal = new ChartProposalRejection(ChartProposalRejectionCodes.StaleRevision, "the scratch was copied from another project");
            return null;
        }

        if (_steps.Count == 0)
        {
            refusal = NoChange("no step was applied to the scratch");
            return null;
        }

        var steps = ChartScratchNet.Of(_base, Project, Steps, operations);
        refusal = steps.Count == 0 ? NoChange("the scratch's steps cancel out: the copy is as it was opened") : StaleRefusal(live, steps);
        return refusal is null ? steps : null;
    }

    private ChartProposalRejection? StaleRefusal(ChartProject live, IReadOnlyList<ChartOperationStep> steps)
    {
        if (live.GetRevision() == BaseRevision) return null;
        return ChartOperationFootprint.Of(_base, steps) switch
        {
            null => Stale("the project changed since the scratch was opened, and its steps work on the whole project"),
            { } footprint when !footprint.StillMatches(live) => Stale("the chart changed where the scratch's steps work since the scratch was opened"),
            _ => null
        };
    }

    // The kept steps run again on a fresh copy of the base, each call's steps together, so template ids and the
    // add-silence rule read as they did the first time.
    private List<ChartScratchDrop> Replay(ChartOperationRegistry operations)
    {
        var project = ChartProjectCloner.Clone(_base, retainIdentities: true);
        var kept = new List<ChartScratchStep>(_steps.Count);
        var drops = new List<ChartScratchDrop>();
        foreach (var batch in _steps.GroupBy(s => s.Batch))
        {
            var steps = batch.ToList();
            var (rejections, failed) = (new List<ChartProposalRejection>(), new List<int>());
            var plan = operations.PlanAll(project, [.. steps.Select(s => s.Step)], rejections, failed);
            using (PlanTrial.Enter()) plan?.Action.Execute();
            for (var i = 0; i < steps.Count; i++)
            {
                if (!failed.Contains(i))
                {
                    kept.Add(steps[i]);
                    continue;
                }

                var why = rejections.First(r => r.Step == i + 1);
                drops.Add(new ChartScratchDrop(steps[i].Id, why with { Reason = $"step {steps[i].Id} no longer runs and was dropped: {why.Reason}", Step = null }));
            }
        }

        _steps = kept;
        Use(project);
        return drops;
    }

    // A new copy takes over; its stamps move, so nothing that keeps a read by revision mistakes it for the old one.
    private void Use(ChartProject project)
    {
        project.MarkEdited();
        foreach (var arrangement in project.Arrangements) arrangement.MarkEdited();
        Project = project;
    }

    private ChartProposalRejection? Refusal(IReadOnlyList<ChartOperationStep> steps)
    {
        if (steps.Count == 0) return NoChange("no steps were sent");
        if (_steps.Count + steps.Count > MaxSteps)
            return new ChartProposalRejection(ChartProposalRejectionCodes.TooMany, $"a scratch runs at most {MaxSteps} steps; turn it into a proposal or open a new one");
        if (steps.Any(s => s is IProjectMediaStep))
            return new ChartProposalRejection(ChartProposalRejectionCodes.StepFailed, "the app's audio commands do not run on a scratch; propose them with propose_steps");
        // The audio is padded before the other steps of a proposal run, so add silence may only be the very first step.
        if (steps.Skip(_steps.Count == 0 ? 1 : 0).Any(s => s is AddSilenceStep))
            return new ChartProposalRejection(ChartProposalRejectionCodes.StepFailed, "add silence must be the first step the scratch runs");
        return null;
    }

    // Why a step or a restore point was refused for memory, and what frees some.
    private string OverLimit(string what) =>
        $"{what} would take the scratch over its memory limit of {ByteLimit / (1024 * 1024)} MB (now about {Bytes / (1024 * 1024)} MB for its base, " +
        $"its copy and {_snapshots.Count} restore points); reuse a restore point's name, turn the scratch into a proposal, or close it and open a new one";

    private static ChartProposalRejection NoChange(string reason) => new(ChartProposalRejectionCodes.NoChange, reason);

    private static ChartProposalRejection Stale(string reason) =>
        new(ChartProposalRejectionCodes.StaleRevision, reason + "; open a new scratch");
}

/// <summary>
///     The open scratches: at most <see cref="MaxOpen" /> at a time, each dropped after
///     <see cref="IdleLimit" /> without use. They live in memory only and end with the app run. Thread-safe.
/// </summary>
public sealed class ChartScratchStore(TimeProvider? clock = null)
{
    /// <summary>How many scratches may be open at once, across all clients.</summary>
    public const int MaxOpen = 4;

    /// <summary>How long a scratch may sit unused before it is dropped.</summary>
    public static readonly TimeSpan IdleLimit = TimeSpan.FromMinutes(30);

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly Dictionary<string, ChartScratch> _open = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();
    private int _next;

    /// <summary>How many scratches are open now (expired ones not counted).</summary>
    public int Count
    {
        get
        {
            lock (_gate)
            {
                Sweep();
                return _open.Count;
            }
        }
    }

    /// <summary>Copies <paramref name="live" /> into a new scratch for <paramref name="source" />; null with the reason when too many are open.</summary>
    public ChartScratch? Open(string source, ChartProject live, out string? refusal, ChartScratchMedia? media = null)
    {
        ArgumentNullException.ThrowIfNull(live);
        lock (_gate)
        {
            Sweep();
            refusal = _open.Count >= MaxOpen ? $"{MaxOpen} scratches are open already; close one with close_scratch" : null;
            if (refusal is not null) return null;
            var scratch = new ChartScratch($"scratch-{++_next}", source, live, _clock.GetUtcNow(), media);
            _open.Add(scratch.Id, scratch);
            return scratch;
        }
    }

    /// <summary>The scratch <paramref name="id" /> of <paramref name="source" />, marked as used now; null when it is closed, expired or another client's.</summary>
    public ChartScratch? Get(string source, string id)
    {
        lock (_gate)
        {
            Sweep();
            if (!_open.TryGetValue(id, out var scratch) || !string.Equals(scratch.Source, source, StringComparison.Ordinal)) return null;
            scratch.LastUsed = _clock.GetUtcNow();
            return scratch;
        }
    }

    /// <summary>Drops the scratch; false when <paramref name="source" /> has no open scratch with that id.</summary>
    public bool Close(string source, string id)
    {
        lock (_gate)
        {
            Sweep();
            return _open.TryGetValue(id, out var scratch) && string.Equals(scratch.Source, source, StringComparison.Ordinal) && _open.Remove(id);
        }
    }

    private void Sweep()
    {
        var now = _clock.GetUtcNow();
        foreach (var id in _open.Where(kv => now - kv.Value.LastUsed > IdleLimit).Select(kv => kv.Key).ToList()) _open.Remove(id);
    }
}
