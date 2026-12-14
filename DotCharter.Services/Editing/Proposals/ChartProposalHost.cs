using DotCharter.Services.Editing.Fingering;
using DotCharter.Services.Editing.Maintenance;
using DotCharter.Services.Editing.Quality;
using DotCharter.Services.Editing.Tones;
using DotCharter.Services.State;
using DotCharter.Tone.Audio.Dsp.Tones;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     The held chart proposals of one editor, from any source (an AI client today). A proposal is
///     checked when it arrives (strict shape, echo, the inspector's rules on a scratch copy) and then
///     waits; only the charter applies it (one undo step) or rejects it, and the client that sent it
///     may withdraw it. Nothing here writes the chart except <see cref="Apply" />.
///     <para>
///         <b>Threading.</b> The store is locked, so any thread may list, withdraw or reject.
///         <see cref="Propose" /> reads the project it is given and writes nothing to it: pass a
///         copy when calling off the UI thread. <see cref="Apply" /> and <see cref="Marks" /> read
///         the live chart and belong on the UI thread.
///     </para>
/// </summary>
public sealed partial class ChartProposalHost(
    IFingeringGenerationService fingering,
    ChartQualityReporter reporter,
    IFretAnchorGenerationService anchors,
    IAppLogger? logger = null,
    Func<DotCharter.Services.Editing.Quality.QualityFinding, string>? findingText = null)
{
    /// <summary>The most proposals one source may have waiting; past that a new one is refused, nothing is evicted.</summary>
    public const int MaxHeldPerSource = 25;

    /// <summary>The most changes (anchors, echoed sounds, chords, structure changes) one proposal may carry.</summary>
    public const int MaxChanges = 1000;

    /// <summary>How many finished proposals (applied, rejected, withdrawn) are kept for the list.</summary>
    public const int MaxFinished = 50;

    /// <summary>How many of the newest applied proposals keep what they changed, so they can be reverted.</summary>
    public const int MaxRevertable = 10;

    /// <summary>The most characters a charter's reason keeps.</summary>
    public const int MaxReasonLength = 200;

    /// <summary>Why a revert turned stale: the places the proposal changed were edited after it went in.</summary>
    public const string StaleEditedSince = "the places it changed were edited since";

    /// <summary>Why Apply turned a proposal stale: the charter edited a sound or marker it guards.</summary>
    public const string StaleChartChanged = "the chart changed under it";

    /// <summary>Why Apply turned a proposal stale: its arrangement or level is gone.</summary>
    public const string StaleArrangementGone = "its arrangement is gone";

    /// <summary>Why Apply turned a proposal stale: written now, it would change nothing.</summary>
    public const string StaleNoChange = "it no longer changes anything";

    /// <summary>Why Apply turned a tone proposal stale: the tone, or what the proposal relies on, changed.</summary>
    public const string StaleToneChanged = "the tone changed under it";

    /// <summary>Why Apply turned a tone proposal stale: it was made for another project.</summary>
    public const string StaleOtherProject = "it was made for another project";

    /// <summary>Why Apply turned a chart-steps proposal stale: the project was edited since it was checked.</summary>
    public const string StaleProjectChanged = "the project changed since it was proposed";

    /// <summary>Why Apply turned a chart-steps proposal stale after its silence was added: the later steps cannot plan on the padded project.</summary>
    public const string StaleAfterSilence = "the silence was added, but the later steps no longer fit";

    /// <summary>Starts the reason of a proposal whose base was rejected or withdrawn: "its base p1-abcd was rejected".</summary>
    public const string StaleBasePrefix = "its base ";

    /// <summary>Starts the reason a proposal cannot be applied yet: its base is still waiting.</summary>
    public const string WaitingBasePrefix = "it builds on ";

    private readonly IFingeringGenerationService _fingering = fingering ?? throw new ArgumentNullException(nameof(fingering));
    private readonly ChartQualityReporter _reporter = reporter ?? throw new ArgumentNullException(nameof(reporter));
    private readonly IFretAnchorGenerationService _anchors = anchors ?? throw new ArgumentNullException(nameof(anchors));
    private readonly IAppLogger? _logger = logger;
    private readonly object _gate = new();
    private readonly List<ChartProposal> _items = [];
    private readonly HashSet<string> _padding = new(StringComparer.Ordinal);
    private int _nextId;

    /// <summary>
    ///     A short tag new for each host, so for each app run: every proposal id ends with it ("p3-k7qz"). Ids count from 1
    ///     again after a restart, and the tag keeps an id from the last run from ever naming a proposal of this one.
    /// </summary>
    public string RunTag { get; } = NewRunTag();

    /// <summary>
    ///     The hashes of the project parts the held proposals' footprints compare, read once per project revision and shared
    ///     by every proposal's staleness check.
    /// </summary>
    public ChartPartHashes PartHashes { get; } = new();

    /// <summary>
    ///     Told when the project holds a change that no undo step carries (a history entry from a reject or a withdraw), so
    ///     the project reads as unsaved; the app points it at the session's dirty mark. It never moves the project's revision.
    /// </summary>
    public Action? ProjectChanged { get; init; }

    /// <summary>The clock that stamps when a proposal was made and when it finished; the system's unless a test swaps it.</summary>
    public TimeProvider Clock { get; init; } = TimeProvider.System;

    /// <summary>The chart steps a proposal may carry; the app's own list unless a test swaps it.</summary>
    public ChartOperationRegistry Operations { get; init; } = ChartOperationRegistry.Default;

    /// <summary>
    ///     The words of a cleared finding (<see cref="HeldChartOperations.Cleared" />); the finding's code when none is set.
    ///     The app passes the MCP server's English text when it builds the host.
    /// </summary>
    public Func<DotCharter.Services.Editing.Quality.QualityFinding, string>? FindingText { get; } = findingText;

    /// <summary>Raised after any proposal is added or changes status (on the caller's thread).</summary>
    public event EventHandler? Changed;

    /// <summary>
    ///     Checks <paramref name="request" /> against <paramref name="project" /> and holds it, or lists every reason why
    ///     not. A dry run (<see cref="ChartProposalRequest.DryRun" />) runs the same checks and holds nothing.
    /// </summary>
    public ChartProposalVerdict Propose(ChartProject project, ChartProposalRequest request)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(request);
        var verdict = Check(project, request);
        if (!request.DryRun) return HoldChecked(verdict);
        var preview = PreviewOf(project, request, verdict, out var previewError);
        return verdict with { IsDryRun = true, Preview = preview, PreviewError = previewError };
    }

    // A dry run's preview: the checked proposal's own action run on a copy, as Apply would build it; for chart steps that
    // were refused, the steps that could run. Tones change no hand shape, anchor or template, so they preview nothing.
    // A chart that does not fit the proposal any more previews nothing; any other failure is a bug in a planner, logged and
    // handed back as the error, never shown as "no change".
    private ChartChangePreview PreviewOf(ChartProject project, ChartProposalRequest request, ChartProposalVerdict verdict,
        out string? error)
    {
        error = null;
        try
        {
            var copy = BasisOf(project, request.BaseId, request.Source, out _) ?? ChartProjectCloner.Clone(project, retainIdentities: true);
            var action = verdict.Proposal switch
            {
                { Tone: not null } => null,
                { Operations: { } held } => Operations.Plan(copy, held.Steps, out _)?.Action,
                { } proposal => Build(proposal, copy, out _),
                null when request is { Kind: ChartProposalKind.Operations, Operations: { } steps } => Operations.PlanAll(copy, steps, [])?.Action,
                _ => null
            };
            return action is null ? ChartChangePreview.None : ChartChangePreview.Of(copy, action);
        }
        catch (Exception ex) when (IsStaleChart(ex))
        {
            return ChartChangePreview.None;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            error = Fault("the dry run's preview", request.Kind, verdict.Proposal?.Operations?.Steps ?? request.Operations, ex);
            return ChartChangePreview.None;
        }
    }

    private ChartProposalVerdict Check(ChartProject project, ChartProposalRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Source))
            return ChartProposalVerdict.Refused(ChartProposalRejectionCodes.Malformed, "the proposal names no source");
        // A dry run holds nothing, so a full queue does not stop it.
        if (!request.DryRun && HeldCount(request.Source) >= MaxHeldPerSource)
            return ChartProposalVerdict.Refused(ChartProposalRejectionCodes.TooMany, "too many proposals are waiting for review");
        // Project tones quote their own tone's revision, not the chart's, so nothing is checked on a chart a base leaves.
        if (request.BaseId is not null && request.Kind.IsProjectTone())
            return ChartProposalVerdict.Refused(ChartProposalRejectionCodes.BadBase, "a project tone proposal cannot build on another proposal");
        if (ChartProposalShape.Check(request) is { } shape) return ChartProposalVerdict.Refused(shape);
        if (request.Kind.IsProjectTone()) return CheckTone(project, null, request);
        if (request.Kind == ChartProposalKind.Operations) return CheckOperations(project, request);
        if (!TryResolve(project, request.ArrangementIndex, request.ArrangementName, request.LevelIndex, out var arrangement,
                out var level))
        {
            return ChartProposalVerdict.Refused(ChartProposalRejectionCodes.UnknownArrangement,
                $"there is no arrangement {request.ArrangementIndex} named \"{request.ArrangementName}\" with level {request.LevelIndex}");
        }

        if (arrangement!.GetRevision() != request.Revision)
        {
            return ChartProposalVerdict.Refused(ChartProposalRejectionCodes.StaleRevision,
                "the arrangement changed since it was read; read it again");
        }

        // The revision quotes the live arrangement; the checks run on the chart as the base would leave it.
        if (BasisOf(project, request.BaseId, request.Source, out var refusal) is { } basis)
        {
            if (!TryResolve(basis, request.ArrangementIndex, request.ArrangementName, request.LevelIndex, out arrangement, out level))
            {
                return ChartProposalVerdict.Refused(ChartProposalRejectionCodes.BadBase,
                    $"there is no arrangement {request.ArrangementIndex} named \"{request.ArrangementName}\" once its base is applied");
            }

            project = basis;
        }
        else if (refusal is not null)
        {
            return refusal;
        }

        return request.Kind switch
        {
            ChartProposalKind.Structure => CheckStructure(project, arrangement!, request),
            ChartProposalKind.ToneSlots => CheckTone(project, arrangement, request),
            _ => CheckSounds(project, arrangement!, level!, request)
        };
    }

    /// <summary>The proposals, oldest first; only <paramref name="source" />'s when given.</summary>
    public IReadOnlyList<ChartProposal> List(string? source = null)
    {
        lock (_gate) return [.. _items.Where(p => source is null || p.Source == source)];
    }

    /// <summary>
    ///     Takes back one of <paramref name="source" />'s held proposals; when <paramref name="project" /> is given, its
    ///     history notes it as discarded by the AI app.
    /// </summary>
    public bool Withdraw(string source, string id, ChartProject? project = null) =>
        Withdraw(source, id, project, ProposalOutcome.Discarded);

    /// <summary>
    ///     Takes back one of <paramref name="source" />'s held proposals because a newer one replaces it; when
    ///     <paramref name="project" /> is given, its history notes it as superseded.
    /// </summary>
    public bool Supersede(string source, string id, ChartProject? project = null) =>
        Withdraw(source, id, project, ProposalOutcome.Superseded);

    private bool Withdraw(string source, string id, ChartProject? project, ProposalOutcome outcome)
    {
        var done = Finish(id, p => p.Source == source && p.Status is ChartProposalStatus.Held or ChartProposalStatus.Stale,
            ChartProposalStatus.Withdrawn);
        if (done) Record(project, id, outcome, ProposalActor.Mcp);
        return done;
    }

    /// <summary>
    ///     Notes a finished proposal in <paramref name="project" />'s history (<see cref="ChartProject.ProposalHistory" />), so
    ///     an AI app can still tell after a restart how it ended. Call on the UI thread; nothing when no project is given.
    /// </summary>
    private void Record(ChartProject? project, string id, ProposalOutcome outcome, ProposalActor by)
    {
        if (project is null || Find(id) is not { } proposal) return;
        ProposalHistoryEntry.Record(project,
            new ProposalHistoryEntry(proposal.Id, ChartProposalTitle.Of(proposal), proposal.Created, outcome, Clock.GetUtcNow(), by));
        ProjectChanged?.Invoke();
    }

    /// <summary>
    ///     Copies of the project at the revisions an AI app may ask about: each apply keeps one, and the MCP server keeps one
    ///     when the project is read.
    /// </summary>
    public ChartRevisionKeeper Revisions { get; } = new();

    /// <summary>
    ///     The charter rejects a held or stale proposal, with an optional one-line reason; when <paramref name="project" />
    ///     is given, its history notes it.
    /// </summary>
    public bool Reject(string id, string? reason = null, ChartProject? project = null)
    {
        var line = OneLine(reason);
        var done = Finish(id, p => p.Status is ChartProposalStatus.Held or ChartProposalStatus.Stale, ChartProposalStatus.Rejected,
            p => p with { Reason = line });
        if (done) Record(project, id, ProposalOutcome.Rejected, ProposalActor.Charter);
        return done;
    }

    /// <summary>
    ///     Waits until <paramref name="source" />'s proposal <paramref name="id" /> is applied, rejected or withdrawn, or
    ///     <paramref name="timeout" /> passes. Answers at once for a proposal already decided, and with null for an
    ///     id that is not the sender's. A timeout answers the proposal as it is then (held or stale). Waits on
    ///     <see cref="Changed" />, never polls and holds no thread; safe from any thread.
    /// </summary>
    public async Task<ChartProposal?> WaitAnsweredAsync(string source, string id, TimeSpan timeout, CancellationToken cancel = default)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        EventHandler handler = (_, _) =>
        {
            if (IsAnswered(Find(id))) done.TrySetResult();
        };
        Changed += handler;
        try
        {
            if (Find(id) is { } held && held.Source == source && !IsAnswered(held))
            {
                try
                {
                    await done.Task.WaitAsync(timeout, Clock, cancel);
                }
                catch (TimeoutException)
                {
                    // The answer is the proposal as it stands.
                }
            }
        }
        finally
        {
            Changed -= handler;
        }

        return Find(id) is { } found && found.Source == source ? found : null;
    }

    private static bool IsAnswered(ChartProposal? p) =>
        p?.Status is ChartProposalStatus.Applied or ChartProposalStatus.Rejected or ChartProposalStatus.Withdrawn;

    /// <summary>A charter's reason as one trimmed line of at most <see cref="MaxReasonLength" /> characters; null when blank.</summary>
    public static string? OneLine(string? reason)
    {
        if (string.IsNullOrWhiteSpace(reason)) return null;
        var line = string.Join(' ', reason.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return line.Length <= MaxReasonLength ? line : line[..MaxReasonLength];
    }

    /// <summary>
    ///     The charter applies a held proposal to the live chart as ONE undo step. The guards are checked
    ///     first: when the chart changed under the proposal, nothing is written and it turns stale.
    /// </summary>
    public ChartProposalApplyResult Apply(string id, ChartProject project, IHistoryService history)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(history);
        var proposal = Find(id);
        if (proposal is null) return ChartProposalApplyResult.NotFound;
        if (proposal.Status != ChartProposalStatus.Held) return ChartProposalApplyResult.NotHeld;
        if (WaitingForBase(id) is not null) return ChartProposalApplyResult.BaseNotApplied;
        if (AddsSilence(proposal) || RunsMedia(proposal) is not null)
            throw new InvalidOperationException("A proposal that adds silence or runs an audio command changes audio files; apply it with ApplyAsync.");
        var action = Build(proposal, project, out var staleReason);
        var before = proposal.Operations?.Footprint is { } footprint ? ChartProposalRevert.Capture(project, footprint.Spans) : null;
        if (action is null || !history.Do(action))
        {
            Update(id, p => p with { Status = ChartProposalStatus.Stale, StaleReason = staleReason ?? StaleNoChange });
            return ChartProposalApplyResult.Stale;
        }

        var applied = before is not null && ChartOperationFootprint.Over(project, proposal.Operations!.Footprint!.Spans) is { } after
            ? new ChartAppliedChange(after.Spans, before, after.Content)
            : null;
        MarkApplied(id, project, p => p with { Applied = applied });
        if (proposal.Revert is { } revert) Update(revert.Of, p => p with { RevertedBy = id, Reason = proposal.Reason ?? p.Reason });
        return ChartProposalApplyResult.Applied;
    }

    /// <summary>
    ///     The charter accepts only some steps of a held chart-steps proposal: <paramref name="kept" /> are the 1-based
    ///     numbers of the ticked steps, <paramref name="notes" /> the charter's one-line notes by the number of an unticked
    ///     step. The ticked steps are checked on their own (the chart findings read before and after) and written as one undo
    ///     step; a ticked step that needs an unticked one is refused naming both, and nothing is written. The proposal then
    ///     reads Applied with <see cref="ChartProposal.Partial" />, and every proposal stacked on it turns stale.
    /// </summary>
    public ChartProposalPartialResult ApplySelected(string id, ChartProject project, IHistoryService history, IEnumerable<int> kept,
        IReadOnlyDictionary<int, string?>? notes = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(kept);
        var proposal = Find(id);
        if (proposal is null) return new(ChartProposalApplyResult.NotFound);
        if (proposal.Status != ChartProposalStatus.Held) return new(ChartProposalApplyResult.NotHeld);
        if (WaitingForBase(id) is not null) return new(ChartProposalApplyResult.BaseNotApplied);
        if (proposal.Operations is not { Steps.Count: > 1 } operations || AddsSilence(proposal) || RunsMedia(proposal) is not null || proposal.Revert is not null)
            return new(ChartProposalApplyResult.PartialRefused, "only a proposal of several chart steps can be accepted in part");
        var ticked = kept.Distinct().Order().ToList();
        if (ticked.Count == 0 || ticked.Any(i => i < 1 || i > operations.Steps.Count))
            return new(ChartProposalApplyResult.PartialRefused, "tick at least one step, each from the proposal's own steps");
        if (ticked.Count == operations.Steps.Count) return new(Apply(id, project, history));
        if (OperationsOutOfDate(operations, project) is { } stale)
        {
            Update(id, p => p with { Status = ChartProposalStatus.Stale, StaleReason = stale });
            return new(ChartProposalApplyResult.Stale);
        }

        var subset = ChartPartialPlanner.Check(project, operations.Steps, ticked, Operations, Reporter(operations.AudioLengthMs), FindingText, out var refusal);
        if (subset is null) return new(ChartProposalApplyResult.PartialRefused, refusal);
        var plan = Operations.Plan(project, subset, out _);
        var before = operations.Footprint is { } footprint ? ChartProposalRevert.Capture(project, footprint.Spans) : null;
        if (plan is null || !history.Do(plan.Action))
        {
            Update(id, p => p with { Status = ChartProposalStatus.Stale, StaleReason = StaleNoChange });
            return new(ChartProposalApplyResult.Stale);
        }

        var applied = before is not null && ChartOperationFootprint.Over(project, operations.Footprint!.Spans) is { } after
            ? new ChartAppliedChange(after.Spans, before, after.Content)
            : null;
        var dropped = Enumerable.Range(1, operations.Steps.Count).Where(i => !ticked.Contains(i))
            .Select(i => new ChartDroppedStep(i, operations.Steps[i - 1].Op, OneLine(notes?.GetValueOrDefault(i)))).ToList();
        MarkApplied(id, project, p => p with { Applied = applied, ChangeCount = plan.Changes, Partial = new ChartPartialAccept(ticked, dropped) });
        return new(ChartProposalApplyResult.Applied);
    }

    /// <summary>
    ///     Holds a revert of the applied proposal <paramref name="id" /> for the charter: when applied, it puts back
    ///     what that proposal changed in the places it worked on, and nothing else. Refused when the proposal is not an applied
    ///     chart-steps proposal with a footprint, is already reverted or has a revert waiting, or when anything in its places
    ///     changed after it went in. Reads the live project: call on the UI thread.
    /// </summary>
    public ChartProposalVerdict ProposeRevert(ChartProject project, string source, string id, string? reason = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (string.IsNullOrWhiteSpace(source))
            return ChartProposalVerdict.Refused(ChartProposalRejectionCodes.Malformed, "the proposal names no source");
        if (Find(id) is not { Status: ChartProposalStatus.Applied } proposal)
            return ChartProposalVerdict.Refused(ChartProposalRejectionCodes.NotRevertable, $"no applied proposal has the id \"{id}\"");
        if (proposal.Applied is not { } change)
        {
            return ChartProposalVerdict.Refused(ChartProposalRejectionCodes.NotRevertable,
                "it cannot be reverted: only chart steps that work on one place keep what they changed, and only the newest few");
        }

        if (proposal.RevertedBy is not null || List().Any(p => p.Revert?.Of == id && p.Status == ChartProposalStatus.Held))
            return ChartProposalVerdict.Refused(ChartProposalRejectionCodes.NotRevertable, "it is already reverted, or a revert of it is waiting");
        if (ChartProposalRevert.Build(project, change, out var changes) is null)
        {
            return ChartProposalVerdict.Refused(ChartProposalRejectionCodes.NotRevertable,
                "the places it changed were edited since it went in; undo those edits first or revert by hand");
        }

        var first = change.Spans.MinBy(s => s.Start)!;
        var revert = new ChartProposal("", source, ChartProposalKind.Operations, first.Arrangement.Index, first.Arrangement.Name, 0,
            first.Start, change.Spans.Max(s => s.End), changes);
        return Hold(revert with { Revert = new HeldRevert(id, change), Reason = OneLine(reason) });
    }

    /// <summary>The audio command <paramref name="proposal" /> runs (its only step), so only <see cref="ApplyAsync" /> can apply it; else null.</summary>
    public static IProjectMediaStep? RunsMedia(ChartProposal proposal) =>
        proposal.Operations is { Steps: [IProjectMediaStep media] } ? media : null;

    /// <summary>True when <paramref name="proposal" /> adds silence, so only <see cref="ApplyAsync" /> can apply it.</summary>
    public static bool AddsSilence(ChartProposal proposal) => proposal.Operations is { Steps: [AddSilenceStep, ..] };

    /// <summary>
    ///     Applies a held proposal like <see cref="Apply" />, and one that starts with an <see cref="AddSilenceStep" />
    ///     the way the design asks: the whole proposal is re-planned on the live project first; then the menu's own Add
    ///     silence pads the audio and its stems (<paramref name="padding" />, its own undo step, as from the menu); then the
    ///     steps after it are planned on the padded project and pushed as one more undo step. When the padding fails no
    ///     later step runs and the proposal stays held (<see cref="ChartProposalApplyResult.SilenceFailed" />).
    /// </summary>
    public async Task<ChartProposalApplyResult> ApplyAsync(string id, ChartProject project, IHistoryService history,
        IProjectSilencePadding padding, IProjectMediaCommands? media = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(padding);
        var proposal = Find(id);
        if (proposal is { Status: ChartProposalStatus.Held } && WaitingForBase(id) is not null) return ChartProposalApplyResult.BaseNotApplied;
        if (proposal is not null && RunsMedia(proposal) is { } step) return await ApplyMediaAsync(proposal, step, project, media);
        if (proposal is null || !AddsSilence(proposal)) return Apply(id, project, history);
        if (proposal.Status != ChartProposalStatus.Held) return ChartProposalApplyResult.NotHeld;
        var operations = proposal.Operations!;
        if (BuildOperations(proposal, operations, project, out var staleReason) is null)
        {
            Update(id, p => p with { Status = ChartProposalStatus.Stale, StaleReason = staleReason ?? StaleNoChange });
            return ChartProposalApplyResult.Stale;
        }

        lock (_gate)
        {
            if (!_padding.Add(id)) return ChartProposalApplyResult.NotHeld;
        }

        try
        {
            var silence = (AddSilenceStep)operations.Steps[0];
            if (!(await padding.AddSilenceAsync(silence.Seconds, silence.AtStart)).Succeeded) return ChartProposalApplyResult.SilenceFailed;
            var rest = operations.Steps.Skip(1).ToList();
            if (rest.Count > 0 && (Operations.Plan(project, rest, out _) is not { } plan || !history.Do(plan.Action)))
            {
                Update(id, p => p with { Status = ChartProposalStatus.Stale, StaleReason = StaleAfterSilence });
                return ChartProposalApplyResult.Stale;
            }

            MarkApplied(id, project, p => p);
            return ChartProposalApplyResult.Applied;
        }
        finally
        {
            lock (_gate) _padding.Remove(id);
        }
    }

    /// <summary>
    ///     "Apply all": applies the held proposals oldest first, each as <see cref="ApplyAsync" /> does (its own undo
    ///     step), and stops at the first one that does not go in. That one is left as a single Apply would leave it (a
    ///     proposal that does not fit any more turns stale); the ones after it keep waiting.
    /// </summary>
    public async Task<ChartProposalApplyAllResult> ApplyAllAsync(ChartProject project, IHistoryService history,
        IProjectSilencePadding padding, IProjectMediaCommands? media = null)
    {
        var applied = new List<string>();
        foreach (var proposal in List().Where(p => p.Status == ChartProposalStatus.Held))
        {
            var result = await ApplyAsync(proposal.Id, project, history, padding, media);
            if (result != ChartProposalApplyResult.Applied) return new ChartProposalApplyAllResult(applied, proposal.Id, result);
            applied.Add(proposal.Id);
        }

        return new ChartProposalApplyAllResult(applied, null, ChartProposalApplyResult.Applied);
    }

    /// <summary>
    ///     Runs the audio command of a held proposal (<see cref="IProjectMediaStep" />): the step is checked again on the live
    ///     project, then the app's own command runs once. It writes no undo step (the commands cannot be undone); when it does
    ///     not finish, the proposal keeps waiting.
    /// </summary>
    private async Task<ChartProposalApplyResult> ApplyMediaAsync(ChartProposal proposal, IProjectMediaStep step, ChartProject project,
        IProjectMediaCommands? media)
    {
        if (proposal.Status != ChartProposalStatus.Held) return ChartProposalApplyResult.NotHeld;
        if (BuildOperations(proposal, proposal.Operations!, project, out var staleReason) is null)
        {
            Update(proposal.Id, p => p with { Status = ChartProposalStatus.Stale, StaleReason = staleReason ?? StaleNoChange });
            return ChartProposalApplyResult.Stale;
        }

        if (media is null) return ChartProposalApplyResult.MediaFailed;
        lock (_gate)
        {
            if (!_padding.Add(proposal.Id)) return ChartProposalApplyResult.NotHeld;
        }

        try
        {
            var done = step switch
            {
                AttachAudioStep attach => await media.AttachAudioAsync(attach.FilePath),
                AttachYoutubeAudioStep youtube => media.YoutubeRefusal(youtube.Url) is null && await media.AttachYoutubeAudioAsync(youtube.Url),
                SeparateStemsStep => media.StemsRefusal() is null && await media.SeparateStemsAsync(),
                _ => false
            };
            if (!done) return ChartProposalApplyResult.MediaFailed;
            Update(proposal.Id, p => p with { Status = ChartProposalStatus.Applied });
            Record(project, proposal.Id, ProposalOutcome.Applied, ProposalActor.Charter);
            return ChartProposalApplyResult.Applied;
        }
        finally
        {
            lock (_gate) _padding.Remove(proposal.Id);
        }
    }

    /// <summary>What <see cref="Apply" /> would change on the live chart; none when it is not held or stale.</summary>
    public ChartProposalMarks Marks(string id, ChartProject project)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (WaitingForBase(id) is not null || Find(id) is not { Status: ChartProposalStatus.Held, Tone: null, Operations: null, Revert: null } proposal ||
            !TryResolve(project, proposal.ArrangementIndex, proposal.ArrangementName, proposal.LevelIndex, out var arrangement,
                out var level))
        {
            return ChartProposalMarks.None;
        }

        if (proposal.StructureChanges is { } changes)
        {
            var structure = ChartStructureApplier.Preview(arrangement!, changes, out _);
            return new ChartProposalMarks(ChartSoundApplyTargets.None, structure);
        }

        var sounds = ChartSoundProposalApplier.Preview(arrangement!, level!, [proposal.SoundPlan!], _fingering, out var summary);
        return summary.StalePlans > 0 ? ChartProposalMarks.None : new ChartProposalMarks(sounds, ChartStructureApplyTargets.None);
    }

    /// <summary>
    ///     Why <see cref="Apply" /> would find a held proposal stale on the live project, null when it would not or the
    ///     proposal is not held. Read off the preview and never written, so the status stays Held and an undo that
    ///     restores what it relies on makes it current again.
    /// </summary>
    public string? OutOfDateReason(string id, ChartProject project)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (Find(id) is not { Status: ChartProposalStatus.Held } proposal) return null;
        if (WaitingForBase(id) is { } waiting) return waiting;
        if (proposal.Tone is { } tone) return BuildTone(proposal, tone, project, out var toneReason) is null ? toneReason : null;
        if (proposal.Operations is { } operations) return OperationsOutOfDate(operations, project);
        if (proposal.Revert is { } revert) return ChartProposalRevert.StillAsApplied(project, revert.Change) ? null : StaleEditedSince;
        if (!TryResolve(project, proposal.ArrangementIndex, proposal.ArrangementName, proposal.LevelIndex, out var arrangement,
                out var level))
        {
            return StaleArrangementGone;
        }

        if (proposal.StructureChanges is { } changes)
        {
            ChartStructureApplier.Preview(arrangement!, changes, out var applied);
            return applied < changes.Count ? StaleChartChanged : null;
        }

        ChartSoundProposalApplier.Preview(arrangement!, level!, [proposal.SoundPlan!], _fingering, out var summary);
        return summary.StalePlans > 0 ? StaleChartChanged : null;
    }

    private IChartAction? Build(ChartProposal proposal, ChartProject project, out string? staleReason)
    {
        if (proposal.Tone is { } tone) return BuildTone(proposal, tone, project, out staleReason);
        if (proposal.Operations is { } operations) return BuildOperations(proposal, operations, project, out staleReason);
        staleReason = StaleEditedSince;
        if (proposal.Revert is { } revert) return ChartProposalRevert.Build(project, revert.Change, out _);
        staleReason = StaleChartChanged;
        if (!TryResolve(project, proposal.ArrangementIndex, proposal.ArrangementName, proposal.LevelIndex, out var arrangement,
                out var level))
        {
            staleReason = StaleArrangementGone;
            return null;
        }

        if (proposal.StructureChanges is { } changes)
        {
            var structure = ChartStructureApplier.Build(arrangement!, changes, out _, out var stale);
            return stale > 0 || structure is null ? null : PhraseStartHandShapeSplits.With(Operations.Naming, project, arrangement!, changes, structure);
        }

        var action = ChartSoundProposalApplier.Build(arrangement!, level!, [proposal.SoundPlan!], _fingering, out var summary);
        return summary.StalePlans > 0 ? null : action;
    }

    // The whole check runs again on the live project: a tone edited, renamed, used or deleted since is found here.
    private static CompositeAction? BuildTone(ChartProposal proposal, HeldToneProposal tone, ChartProject project, out string? staleReason)
    {
        staleReason = StaleOtherProject;
        if (!string.Equals(project.ProjectId, tone.ProjectId, StringComparison.Ordinal)) return null;
        Arrangement? arrangement = null;
        if (tone.SlotsBefore is { } slots)
        {
            staleReason = StaleArrangementGone;
            if (!TryResolve(project, proposal.ArrangementIndex, proposal.ArrangementName, proposal.LevelIndex, out arrangement, out _)) return null;
            staleReason = StaleToneChanged;
            if (!slots.SameAs(ToneSlotAssignment.Capture(arrangement!))) return null;
        }

        staleReason = StaleToneChanged;
        var plan = ToneProposalPlanner.Plan(project, arrangement, proposal.Kind, tone.Request, RsGearCatalog.Shared, out _);
        return plan is null ? null : new CompositeAction([plan.Action]) { LabelKey = ChartSoundProposalApplier.HistoryLabelKey };
    }

    // Apply re-plans the steps on the live project. When the project moved on after the check, the steps must have a
    // footprint whose content did not change, and the full check runs again on the live project: a step that cannot
    // run any more, a new finding or a different number of changes turns the proposal stale.
    private CompositeAction? BuildOperations(ChartProposal proposal, HeldChartOperations operations, ChartProject project,
        out string? staleReason)
    {
        staleReason = OperationsOutOfDate(operations, project);
        if (staleReason is not null) return null;
        staleReason = StaleChartChanged;
        if (project.GetRevision() != operations.ProjectRevision &&
            ChartOperationGate.Check(project, operations.Steps, Operations, Reporter(operations.AudioLengthMs), out _)?.Changes != proposal.ChangeCount)
        {
            return null;
        }

        return Operations.Plan(project, operations.Steps, out _)?.Action;
    }

    // Steps checked against this very revision are current. After any edit, steps with a footprint are out of date only
    // when something inside it changed; whole-project steps only when a part of the project they declare changed; and
    // steps with no declared footprint at all on any edit.
    private string? OperationsOutOfDate(HeldChartOperations operations, ChartProject project)
    {
        if (project.GetRevision() == operations.ProjectRevision) return null;
        if (operations.Footprint is { } footprint) return footprint.StillMatches(project) ? null : StaleChartChanged;
        if (operations.ProjectFootprint is { } parts) return parts.StillMatches(project, PartHashes) ? null : StaleProjectChanged;
        return StaleProjectChanged;
    }

    private ChartProposalVerdict CheckOperations(ChartProject project, ChartProposalRequest request)
    {
        if (project.GetRevision() != request.Revision)
        {
            return ChartProposalVerdict.Refused(ChartProposalRejectionCodes.StaleRevision,
                "the project changed since it was read; read it again");
        }

        // A stacked proposal is checked, and its footprint taken, on the chart as the base would leave it.
        var stacked = request.BaseId is not null;
        var basis = project;
        if (stacked)
        {
            var made = BasisOf(project, request.BaseId, request.Source, out var refusal);
            if (refusal is not null) return refusal;
            basis = made!;
        }

        var plan = ChartOperationGate.Check(basis, request.Operations!, Operations, Reporter(request.AudioLengthMs), out var rejections, FindingText);
        if (plan is null && request.SkipFailingSteps && WithoutFailingSteps(basis, request) is { } partial) return partial;
        if (plan is null) return ChartProposalVerdict.Refused(rejections);
        var footprint = ChartOperationFootprint.Of(basis, request.Operations!);
        var held = new HeldChartOperations(request.Revision, request.Operations!)
        {
            AudioLengthMs = request.AudioLengthMs,
            Cleared = plan.Cleared,
            Footprint = footprint,
            // The shared part hashes belong to the live project; a stacked proposal reads its own basis.
            ProjectFootprint = footprint is null ? ChartProjectPartsFootprint.Of(basis, request.Operations!, stacked ? null : PartHashes) : null,
            StepFootprints = request.DryRun ? null : ChartOperationFootprint.PerStep(basis, request.Operations!)
        };
        return new ChartProposalVerdict(New(request, FractionalPosition.Zero, null, plan.Changes) with { Operations = held, BaseId = request.BaseId }, []) { Notes = plan.Notes };
    }

    // A stacked request's chart: a copy of the project with the base (and the proposals it builds on that are still held)
    // applied in order, as Apply would write them; null with no base. A base that is not the sender's held chart
    // proposal (a project tone never is), that adds silence or runs an audio command, or that cannot run on the chart any more, is refused.
    private ChartProject? BasisOf(ChartProject project, string? baseId, string source, out ChartProposalVerdict? refusal)
    {
        refusal = null;
        if (baseId is null) return null;
        var chain = new List<ChartProposal>();
        for (var id = baseId; id is not null;)
        {
            var item = Find(id);
            // An applied (or already trimmed) base is part of the live chart: the chain ends there.
            if (item is null && chain.Count > 0 || item is { Status: ChartProposalStatus.Applied }) break;
            if (item is not { Status: ChartProposalStatus.Held, Revert: null } || item.Source != source || item.Kind.IsProjectTone())
            {
                refusal = ChartProposalVerdict.Refused(ChartProposalRejectionCodes.BadBase,
                    $"\"{id}\" is not one of your held chart proposals; call list_proposals");
                return null;
            }

            if (AddsSilence(item) || RunsMedia(item) is not null)
            {
                refusal = ChartProposalVerdict.Refused(ChartProposalRejectionCodes.BadBase,
                    $"\"{id}\" adds silence or runs an audio command, so nothing can be checked on top of it");
                return null;
            }

            chain.Insert(0, item);
            id = item.BaseId;
        }

        var basis = ChartProjectCloner.Clone(project, retainIdentities: true);
        using var trial = PlanTrial.Enter();
        foreach (var item in chain)
        {
            var action = item.Operations is { } held ? Operations.PlanAll(basis, held.Steps, [])?.Action : Build(item, basis, out _);
            if (action is not null)
            {
                action.Execute();
                continue;
            }

            refusal = ChartProposalVerdict.Refused(ChartProposalRejectionCodes.BadBase, $"\"{item.Id}\" cannot run on the chart any more");
            return null;
        }

        return basis;
    }

    /// <summary>
    ///     Why proposal <paramref name="id" /> cannot be applied yet: it builds on a proposal still waiting (held or stale);
    ///     null when it stands alone or its base is applied.
    /// </summary>
    public string? WaitingForBase(string id) => Find(id) is { BaseId: { } baseId } && Find(baseId) is { Status: ChartProposalStatus.Held or ChartProposalStatus.Stale }
        ? $"{WaitingBasePrefix}{baseId}, which is not applied yet"
        : null;

    // The chart checks with the song audio's length bound in when the steps came with one, so D12 is judged at the audio's end.
    private ChartQualityReporter Reporter(double? audioLengthMs) => audioLengthMs is { } length && length > 0 ? _reporter.WithAudioLength(length) : _reporter;

    // skipFailingSteps: the steps that cannot run are left out and the rest checked again on their own. Null when
    // none or all of them fail, or when the rest still fail a check (a new finding): then the whole refusal stands.
    private ChartProposalVerdict? WithoutFailingSteps(ChartProject project, ChartProposalRequest request)
    {
        var steps = request.Operations!;
        var failed = new List<int>();
        var skipped = new List<ChartProposalRejection>();
        Operations.PlanAll(ChartProjectCloner.Clone(project, retainIdentities: true), steps, skipped, failed);
        if (failed.Count == 0 || failed.Count == steps.Count) return null;
        var kept = steps.Where((_, i) => !failed.Contains(i)).ToList();
        // project is already the basis of a stacked request, so the base is not applied again.
        var verdict = CheckOperations(project, request with { Operations = kept, SkipFailingSteps = false, BaseId = null });
        return verdict.Proposal is null ? null : verdict with
        {
            Proposal = verdict.Proposal with { BaseId = request.BaseId },
            Skipped = skipped.Take(failed.Count).ToList()
        };
    }

    private static ChartProposalVerdict CheckTone(ChartProject project, Arrangement? arrangement, ChartProposalRequest request)
    {
        var plan = ToneProposalPlanner.Plan(project, arrangement, request.Kind, request.Tone!, RsGearCatalog.Shared, out var rejection);
        if (plan is null) return ChartProposalVerdict.Refused(rejection!);
        var tone = new HeldToneProposal(project.ProjectId, request.Tone!, plan.Subject, plan.Changes)
        {
            SlotsBefore = arrangement is null ? null : ToneSlotAssignment.Capture(arrangement)
        };
        return new ChartProposalVerdict(New(request, FractionalPosition.Zero, null, plan.Changes.Sum(c => c.Count)) with { Tone = tone }, []);
    }

    private ChartProposalVerdict CheckSounds(ChartProject project, Arrangement arrangement, ChartLevel level,
        ChartProposalRequest request)
    {
        var rejections = new List<ChartProposalRejection>();
        if (!TryPlan(request, arrangement, level, out var plan, rejections))
            return ChartProposalVerdict.Refused(rejections);
        var gate = new ChartProposalRuleGate(arrangement, level, project.Beats, _fingering, request.Kind);
        if (!gate.TryAccept(plan!, rejections)) return ChartProposalVerdict.Refused(rejections);
        // A chord proposal's row and jump use the chords' own span; the plan keeps the anchor span the stale check needs.
        var shown = request.Kind == ChartProposalKind.Anchors
            ? (plan!.Start, plan.End)
            : (plan!.Chords.Min(c => c.Position), plan.Chords.Max(c => c.Position));
        return new ChartProposalVerdict(New(request, shown.Item1, shown.Item2, plan.ChangeCount) with { SoundPlan = plan, ClearedFindings = gate.Cleared }, []);
    }

    private static bool TryPlan(ChartProposalRequest request, Arrangement arrangement, ChartLevel level,
        out ChartSoundPlan? plan, List<ChartProposalRejection> rejections) =>
        request.Kind == ChartProposalKind.Anchors
            ? ChartAnchorProposalValidator.TryPlan(request, arrangement, level, out plan, rejections)
            : ChartChordProposalValidator.TryPlan(request, arrangement, level, out plan, rejections);

    private ChartProposalVerdict CheckStructure(ChartProject project, Arrangement arrangement, ChartProposalRequest request)
    {
        // Every bad change is listed, and the good ones still run through the chart checks, so one answer names the
        // findings they would add as well.
        var rejections = new List<ChartProposalRejection>();
        ChartStructureProposalValidator.TryPlan(request, arrangement, project.Beats, out var changes, rejections);
        var gate = new ChartStructureGate(project, arrangement, _reporter, _anchors, Operations.Naming, FindingText);
        var accepted = new List<ChartStructureChange>(changes.Count);
        foreach (var change in changes)
        {
            if (gate.TryAccept(change, out var withAnchors, out var rejection)) accepted.Add(withAnchors);
            else rejections.Add(rejection!);
        }

        if (!gate.TryFinish(out var findings)) rejections.AddRange(findings);
        if (rejections.Count > 0) return ChartProposalVerdict.Refused(rejections);
        var start = accepted.Min(c => c.At);
        var end = accepted.Max(c => c.At);
        return new ChartProposalVerdict(New(request, start, end, accepted.Count) with { StructureChanges = accepted, ClearedFindings = gate.Cleared }, []);
    }

    private static ChartProposal New(ChartProposalRequest request, FractionalPosition start, FractionalPosition? end,
        int changes) =>
        new("", request.Source, request.Kind, request.ArrangementIndex, request.ArrangementName, request.LevelIndex, start,
            end, changes)
        {
            BaseId = request.BaseId
        };

    private ChartProposalVerdict HoldChecked(ChartProposalVerdict verdict)
    {
        if (verdict.Proposal is not { } proposal) return verdict;
        var held = Hold(proposal);
        return held.Proposal is null ? held : held with { Skipped = verdict.Skipped, Notes = verdict.Notes };
    }

    private ChartProposalVerdict Hold(ChartProposal proposal)
    {
        lock (_gate)
        {
            // Re-counted under the lock: two requests from one source may be checked at once.
            if (_items.Count(p => p.Source == proposal.Source && p.Status == ChartProposalStatus.Held) >= MaxHeldPerSource)
                return ChartProposalVerdict.Refused(ChartProposalRejectionCodes.TooMany, "too many proposals are waiting for review");
            proposal = proposal with
            {
                Id = "p" + (++_nextId).ToString(System.Globalization.CultureInfo.InvariantCulture) + "-" + RunTag,
                Created = Clock.GetUtcNow()
            };
            _items.Add(proposal);
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return new ChartProposalVerdict(proposal, []);
    }

    private static string NewRunTag()
    {
        const string letters = "abcdefghijkmnpqrstuvwxyz23456789";
        return string.Create(4, letters, (span, set) =>
        {
            for (var i = 0; i < span.Length; i++) span[i] = set[System.Security.Cryptography.RandomNumberGenerator.GetInt32(set.Length)];
        });
    }

    private int HeldCount(string source)
    {
        lock (_gate) return _items.Count(p => p.Source == source && p.Status == ChartProposalStatus.Held);
    }

    private ChartProposal? Find(string id)
    {
        lock (_gate) return _items.FirstOrDefault(p => p.Id == id);
    }

    // Applied: the project as it now stands is kept, so the app can ask what the charter changed after it.
    private void MarkApplied(string id, ChartProject project, Func<ChartProposal, ChartProposal> change)
    {
        Revisions.Record(project);
        var revision = project.GetRevision();
        Update(id, p => change(p) with { Status = ChartProposalStatus.Applied, AppliedRevision = revision });
        Record(project, id, ProposalOutcome.Applied, ProposalActor.Charter);
    }

    private bool Finish(string id, Func<ChartProposal, bool> allowed, ChartProposalStatus status, Func<ChartProposal, ChartProposal>? change = null)
    {
        lock (_gate)
        {
            var index = _items.FindIndex(p => p.Id == id);
            if (index < 0 || !allowed(_items[index])) return false;
            _items[index] = (change?.Invoke(_items[index]) ?? _items[index]) with { Status = status };
            if (status is ChartProposalStatus.Rejected or ChartProposalStatus.Withdrawn)
                StaleDependents(id, status == ChartProposalStatus.Rejected ? "rejected" : "withdrawn");
            TrimFinished();
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    private void Update(string id, Func<ChartProposal, ChartProposal> change)
    {
        lock (_gate)
        {
            var index = _items.FindIndex(p => p.Id == id);
            if (index < 0) return;
            var was = _items[index].Status;
            _items[index] = change(_items[index]);
            if (was != ChartProposalStatus.Stale && _items[index].Status == ChartProposalStatus.Stale) StaleDependents(id, "turned stale");
            else if (was != ChartProposalStatus.Applied && _items[index] is { Status: ChartProposalStatus.Applied, Partial: not null }) StaleDependents(id, "partly accepted");
            TrimFinished();
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    // Every held proposal stacked on <baseId> turns stale, naming the base, and so do the ones stacked on those. Under _gate.
    private void StaleDependents(string baseId, string how)
    {
        for (var i = 0; i < _items.Count; i++)
        {
            if (_items[i] is not { Status: ChartProposalStatus.Held } stacked || stacked.BaseId != baseId) continue;
            _items[i] = stacked with { Status = ChartProposalStatus.Stale, StaleReason = $"{StaleBasePrefix}{baseId} {(how.StartsWith("turned", StringComparison.Ordinal) ? "" : "was ")}{how}" };
            StaleDependents(stacked.Id, "turned stale");
        }
    }

    private void TrimFinished()
    {
        var finished = _items.Where(p => p.Status is ChartProposalStatus.Applied or ChartProposalStatus.Rejected
            or ChartProposalStatus.Withdrawn).ToList();
        foreach (var old in finished.Take(Math.Max(0, finished.Count - MaxFinished))) _items.Remove(old);
        // Only the newest applied proposals keep their copies of the arrangements, so the memory stays bounded.
        var keeping = _items.Where(p => p.Applied is not null).ToList();
        foreach (var old in keeping.Take(Math.Max(0, keeping.Count - MaxRevertable))) _items[_items.FindIndex(p => ReferenceEquals(p, old))] = old with { Applied = null };
    }

    private static bool TryResolve(ChartProject project, int arrangementIndex, string name, int levelIndex,
        out Arrangement? arrangement, out ChartLevel? level)
    {
        arrangement = null;
        level = null;
        if (arrangementIndex < 0 || arrangementIndex >= project.Arrangements.Count) return false;
        var candidate = project.Arrangements[arrangementIndex];
        if (!string.Equals(candidate.Name, name, StringComparison.Ordinal)) return false;
        if (levelIndex < 0 || levelIndex >= candidate.Levels.Count) return false;
        arrangement = candidate;
        level = candidate.Levels[levelIndex];
        return true;
    }
}
