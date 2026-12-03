using DotCharter.Services.Editing.Fingering;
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
public sealed class ChartProposalHost(
    IFingeringGenerationService fingering,
    ChartQualityReporter reporter,
    IFretAnchorGenerationService anchors)
{
    /// <summary>The most proposals one source may have waiting; past that a new one is refused, nothing is evicted.</summary>
    public const int MaxHeldPerSource = 25;

    /// <summary>The most changes (anchors, echoed sounds, chords, structure changes) one proposal may carry.</summary>
    public const int MaxChanges = 1000;

    /// <summary>How many finished proposals (applied, rejected, withdrawn) are kept for the list.</summary>
    public const int MaxFinished = 50;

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

    private readonly IFingeringGenerationService _fingering = fingering ?? throw new ArgumentNullException(nameof(fingering));
    private readonly ChartQualityReporter _reporter = reporter ?? throw new ArgumentNullException(nameof(reporter));
    private readonly IFretAnchorGenerationService _anchors = anchors ?? throw new ArgumentNullException(nameof(anchors));
    private readonly object _gate = new();
    private readonly List<ChartProposal> _items = [];
    private int _nextId;

    /// <summary>Raised after any proposal is added or changes status (on the caller's thread).</summary>
    public event EventHandler? Changed;

    /// <summary>Checks <paramref name="request" /> against <paramref name="project" /> and holds it, or says why not.</summary>
    public ChartProposalVerdict Propose(ChartProject project, ChartProposalRequest request)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.Source))
            return ChartProposalVerdict.Refused(ChartProposalRejectionCodes.Malformed, "the proposal names no source");
        if (HeldCount(request.Source) >= MaxHeldPerSource)
            return ChartProposalVerdict.Refused(ChartProposalRejectionCodes.TooMany, "too many proposals are waiting for review");
        if (ChartProposalShape.Check(request) is { } shape) return ChartProposalVerdict.Refused(shape);
        if (request.Kind.IsProjectTone()) return HoldChecked(CheckTone(project, null, request));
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

        return HoldChecked(request.Kind switch
        {
            ChartProposalKind.Structure => CheckStructure(project, arrangement, request),
            ChartProposalKind.ToneSlots => CheckTone(project, arrangement, request),
            _ => CheckSounds(project, arrangement, level!, request)
        });
    }

    /// <summary>The proposals, oldest first; only <paramref name="source" />'s when given.</summary>
    public IReadOnlyList<ChartProposal> List(string? source = null)
    {
        lock (_gate) return [.. _items.Where(p => source is null || p.Source == source)];
    }

    /// <summary>Takes back one of <paramref name="source" />'s held proposals.</summary>
    public bool Withdraw(string source, string id) =>
        Finish(id, p => p.Source == source && p.Status is ChartProposalStatus.Held or ChartProposalStatus.Stale,
            ChartProposalStatus.Withdrawn);

    /// <summary>The charter rejects a held or stale proposal.</summary>
    public bool Reject(string id) =>
        Finish(id, p => p.Status is ChartProposalStatus.Held or ChartProposalStatus.Stale, ChartProposalStatus.Rejected);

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
        var action = Build(proposal, project, out var staleReason);
        if (action is null || !history.Do(action))
        {
            Update(id, p => p with { Status = ChartProposalStatus.Stale, StaleReason = staleReason ?? StaleNoChange });
            return ChartProposalApplyResult.Stale;
        }

        Update(id, p => p with { Status = ChartProposalStatus.Applied });
        return ChartProposalApplyResult.Applied;
    }

    /// <summary>What <see cref="Apply" /> would change on the live chart; none when it is not held or stale.</summary>
    public ChartProposalMarks Marks(string id, ChartProject project)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (Find(id) is not { Status: ChartProposalStatus.Held, Tone: null } proposal ||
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
        if (proposal.Tone is { } tone) return BuildTone(proposal, tone, project, out var toneReason) is null ? toneReason : null;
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
            return stale > 0 ? null : structure;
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
        if (!TryPlan(request, arrangement, level, out var plan, out var rejection))
            return ChartProposalVerdict.Refused(rejection!);
        var gate = new ChartProposalRuleGate(arrangement, level, project.Beats, _fingering, request.Kind);
        if (!gate.TryAccept(plan!, out rejection)) return ChartProposalVerdict.Refused(rejection!);
        // A chord proposal's row and jump use the chords' own span; the plan keeps the anchor span the stale check needs.
        var shown = request.Kind == ChartProposalKind.Anchors
            ? (plan!.Start, plan.End)
            : (plan!.Chords.Min(c => c.Position), plan.Chords.Max(c => c.Position));
        return new ChartProposalVerdict(New(request, shown.Item1, shown.Item2, plan.ChangeCount) with { SoundPlan = plan }, []);
    }

    private static bool TryPlan(ChartProposalRequest request, Arrangement arrangement, ChartLevel level,
        out ChartSoundPlan? plan, out ChartProposalRejection? rejection) =>
        request.Kind == ChartProposalKind.Anchors
            ? ChartAnchorProposalValidator.TryPlan(request, arrangement, level, out plan, out rejection)
            : ChartChordProposalValidator.TryPlan(request, arrangement, level, out plan, out rejection);

    private ChartProposalVerdict CheckStructure(ChartProject project, Arrangement arrangement, ChartProposalRequest request)
    {
        if (!ChartStructureProposalValidator.TryPlan(request, arrangement, project.Beats, out var changes, out var rejection))
            return ChartProposalVerdict.Refused(rejection!);
        var gate = new ChartStructureGate(project, arrangement, _reporter, _anchors);
        var accepted = new List<ChartStructureChange>(changes!.Count);
        foreach (var change in changes)
        {
            if (!gate.TryAccept(change, out var withAnchors, out rejection)) return ChartProposalVerdict.Refused(rejection!);
            accepted.Add(withAnchors);
        }

        var start = accepted.Min(c => c.At);
        var end = accepted.Max(c => c.At);
        return new ChartProposalVerdict(New(request, start, end, accepted.Count) with { StructureChanges = accepted }, []);
    }

    private static ChartProposal New(ChartProposalRequest request, FractionalPosition start, FractionalPosition? end,
        int changes) =>
        new("", request.Source, request.Kind, request.ArrangementIndex, request.ArrangementName, request.LevelIndex, start,
            end, changes);

    private ChartProposalVerdict HoldChecked(ChartProposalVerdict verdict) => verdict.Proposal is { } proposal ? Hold(proposal) : verdict;

    private ChartProposalVerdict Hold(ChartProposal proposal)
    {
        lock (_gate)
        {
            // Re-counted under the lock: two requests from one source may be checked at once.
            if (_items.Count(p => p.Source == proposal.Source && p.Status == ChartProposalStatus.Held) >= MaxHeldPerSource)
                return ChartProposalVerdict.Refused(ChartProposalRejectionCodes.TooMany, "too many proposals are waiting for review");
            proposal = proposal with { Id = "p" + (++_nextId).ToString(System.Globalization.CultureInfo.InvariantCulture) };
            _items.Add(proposal);
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return new ChartProposalVerdict(proposal, []);
    }

    private int HeldCount(string source)
    {
        lock (_gate) return _items.Count(p => p.Source == source && p.Status == ChartProposalStatus.Held);
    }

    private ChartProposal? Find(string id)
    {
        lock (_gate) return _items.FirstOrDefault(p => p.Id == id);
    }

    private bool Finish(string id, Func<ChartProposal, bool> allowed, ChartProposalStatus status)
    {
        lock (_gate)
        {
            var index = _items.FindIndex(p => p.Id == id);
            if (index < 0 || !allowed(_items[index])) return false;
            _items[index] = _items[index] with { Status = status };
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
            _items[index] = change(_items[index]);
            TrimFinished();
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void TrimFinished()
    {
        var finished = _items.Where(p => p.Status is ChartProposalStatus.Applied or ChartProposalStatus.Rejected
            or ChartProposalStatus.Withdrawn).ToList();
        foreach (var old in finished.Take(Math.Max(0, finished.Count - MaxFinished))) _items.Remove(old);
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
