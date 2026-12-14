// ChartSnapshotUndo: the snapshot-undo steps every chart maintenance service records through - whole-project and one-arrangement
// snapshots reconciled into the live graph, and the view-state re-resolve after a restore.
using DotCharter.Services.Editing.Improvement;
using DotCharter.Services.State;

namespace DotCharter.Services.Editing.Maintenance;

/// <summary>
///     The undo steps the chart maintenance services share: each tool clones the project (or one arrangement), edits
///     the copy and records the before/after pair as ONE step through these actions.
/// </summary>
internal sealed class ChartSnapshotUndo(ProjectState projectState, IChartEditorSurface chartEditor, IAppLogger logger)
{
    private readonly IChartEditorSurface _chartEditor = chartEditor;
    private readonly IAppLogger _logger = logger;
    private readonly ProjectState _projectState = projectState;

    internal int GetActiveArrangementIndex()
    {
        var project = _projectState.ActiveProject;
        var arrangement = _projectState.ActiveArrangement;
        return project != null && arrangement != null ? project.Arrangements.IndexOf(arrangement) : -1;
    }

    internal int GetActiveLevelIndex()
    {
        var arrangement = _projectState.ActiveArrangement;
        var level = _projectState.ActiveLevel;
        return arrangement != null && level != null ? arrangement.Levels.IndexOf(level) : -1;
    }

    internal int GetActiveVocalTrackIndex()
    {
        var project = _projectState.ActiveProject;
        var vocalTrack = _chartEditor.ActiveVocalTrack;
        return project != null && vocalTrack != null ? project.VocalTracks.IndexOf(vocalTrack) : -1;
    }

    /// <summary>
    ///     Puts a whole-project snapshot back on screen from inside an undoable
    ///     action.
    /// </summary>
    /// <remarks>
    ///     This must not clone the snapshot and hand the fresh graph to
    ///     <c>ApplyProject</c>: that would detach the ENTIRE undo history, because every
    ///     other action holds live references — <c>AddNotesAction</c> the
    ///     <c>ObservableCollection</c>, <c>MutateNotesAction</c> the individual
    ///     <c>GuitarNote</c> instances — so after Refret / level generation / a
    ///     tempo tool, Ctrl+Z would hit the orphaned graph and do nothing the user
    ///     could see, and redoing the tool would throw away every edit made after it.
    ///     <para>
    ///         <c>resetHistory: true</c> is not available here — this runs INSIDE
    ///         a history action, so clearing the stack would destroy the very
    ///         history being replayed. Instead the snapshot is reconciled INTO
    ///         the live graph (<see cref="ChartProjectRestorer" />), which keeps
    ///         the collection and element instances the captured references
    ///         point at. <c>ApplyProject</c> is therefore not called on
    ///         this path at all, and its documented <c>resetHistory</c> contract
    ///         is untouched.
    ///     </para>
    /// </remarks>
    internal void RestoreProjectSnapshot(
        ChartProject snapshot,
        int arrangementIndex,
        int levelIndex,
        int vocalTrackIndex)
    {
        var project = _projectState.ActiveProject;
        if (project == null)
        {
            // No live graph to reconcile into (nothing is open) — the swap is
            // all there is, and no history can be pointing anywhere yet.
            project = CloneProject(snapshot);
            _chartEditor.ApplyProject(project);
        }
        else
        {
            ChartProjectRestorer.Restore(project, snapshot);
        }

        ReresolveViewState(project, arrangementIndex, levelIndex, vocalTrackIndex);
    }

    /// <summary>
    /// The arrangement-scoped sibling of <see cref="RestoreProjectSnapshot" />: for a
    ///     tool that changes ONE arrangement and nothing else, the step holds that arrangement
    ///     twice instead of the whole project twice, so it costs a fraction of the history's byte
    ///     budget. Reconciled into the live arrangement (its instance survives, like the project's
    ///     does on the whole-project path), then the same view-state re-resolve.
    /// </summary>
    private void RestoreArrangementSnapshot(Arrangement snapshot, int arrangementIndex, int levelIndex,
        int vocalTrackIndex)
    {
        var project = _projectState.ActiveProject;
        if (project == null || arrangementIndex < 0 || arrangementIndex >= project.Arrangements.Count)
        {
            // The history only replays this step against the graph it was recorded on, whose
            // arrangement list the tool did not change; anything else is a bug, not a state.
            throw new InvalidOperationException(
                $"Arrangement snapshot {arrangementIndex} has no arrangement to restore into.");
        }

        ChartProjectRestorer.RestoreArrangement(project.Arrangements[arrangementIndex], snapshot);
        ReresolveViewState(project, arrangementIndex, levelIndex, vocalTrackIndex);
    }

    private void ReresolveViewState(ChartProject project, int arrangementIndex, int levelIndex, int vocalTrackIndex)
    {
        // WHICH ARRANGEMENT IS ON SCREEN IS VIEW STATE, NOT CHART STATE.
        // The recorded indices are a FALLBACK, used only when what the charter
        // is currently looking at did not survive the restore. Applying them
        // unconditionally teleported the user: switch Lead → Rhythm, press
        // Ctrl+Z, and undoing a tempo tool made minutes earlier on Lead threw
        // the view back to Lead — an arrangement switch is not an undo step,
        // and undo must never make one.
        //
        // The re-resolve below is a separate and necessary job: a SHRINKING
        // snapshot (undoing level generation, undoing a MIDI draft) drops the
        // instances the reconcile removes, and they would otherwise stay
        // selected as detached objects that every subsequent edit silently
        // writes into.
        var arrangement = _projectState.ActiveArrangement;
        if (arrangement == null || !project.Arrangements.Contains(arrangement))
        {
            arrangement = arrangementIndex >= 0 && arrangementIndex < project.Arrangements.Count
                ? project.Arrangements[arrangementIndex]
                : project.Arrangements.FirstOrDefault();
            _projectState.ActiveArrangement = arrangement;
        }

        if (arrangement != null)
        {
            var level = _projectState.ActiveLevel;
            if (level == null || !arrangement.Levels.Contains(level))
            {
                level = levelIndex >= 0 && levelIndex < arrangement.Levels.Count
                    ? arrangement.Levels[levelIndex]
                    : ChartLevels.Hardest(arrangement);
            }

            if (level != null) _projectState.ActiveLevel = level;
        }

        var vocalTrack = _chartEditor.ActiveVocalTrack;
        if (vocalTrack == null || !project.VocalTracks.Contains(vocalTrack))
        {
            _chartEditor.ActiveVocalTrack = vocalTrackIndex >= 0 && vocalTrackIndex < project.VocalTracks.Count
                ? project.VocalTracks[vocalTrackIndex]
                : project.VocalTracks.FirstOrDefault();
        }

        _chartEditor.Selection.ClearAll();
        _chartEditor.RequestRedraw();
    }

    // History clones retain identities; field copying stays shared with the save pipeline.
    internal static ChartProject CloneProject(ChartProject source) => ChartProjectCloner.Clone(source, retainIdentities: true);


    /// <summary>The arrangement the ACTIVE arrangement index names in the live project, or null.</summary>
    internal static Arrangement? LiveArrangementAt(ChartProject project, int arrangementIndex) =>
        arrangementIndex >= 0 && arrangementIndex < project.Arrangements.Count
            ? project.Arrangements[arrangementIndex]
            : null;

    /// <summary>
    ///     The ONE undo node of a whole-arrangement level operation (Squash levels, Generate
    ///     levels): the arrangement snapshot, plus the chord templates the operation left with no
    /// user (<see cref="LevelTemplateOrphans" /> holds the rule and the renumbering).
    ///     <para>
    ///         <see cref="LevelTemplateOrphans.Apply" /> writes the final ids into
    ///         <paramref name="after" /> and parks each declared orphan in its slot. The live
    ///         instances are removed after restore by <see cref="RemoveChordTemplatesAction" />
    ///         and return on undo.
    ///     </para>
    /// </summary>
    internal IChartAction LevelOperationAction(Arrangement live, int arrangementIndex, Arrangement before,
        Arrangement after, LevelTemplateOrphans templates, int levelIndex, int vocalTrackIndex)
    {
        var stale = templates.Apply(after, live.ChordTemplates);
        IChartAction snapshot = new ArrangementSnapshotAction(this, arrangementIndex, before, after, levelIndex,
            vocalTrackIndex);
        if (stale.Count == 0) return snapshot;

        _logger.Info(AppLogCategory.Editing,
            $"Level operation on '{live.Name}' drops {stale.Count} chord template(s) it left with no user.");
        return new CompositeAction([snapshot, new RemoveChordTemplatesAction(live.ChordTemplates, stale)]);
    }

    /// <summary>See <see cref="RestoreArrangementSnapshot" />. Only for a tool that changes nothing
    /// outside the one arrangement: <c>ArrangementSnapshotUndoTests</c> deep-compares the whole
    /// project across do/undo/redo for each tool that records one.</summary>
    internal sealed class ArrangementSnapshotAction(
        ChartSnapshotUndo service,
        int arrangementIndex,
        Arrangement oldArrangement,
        Arrangement newArrangement,
        int levelIndex,
        int vocalTrackIndex)
        : IChartAction, ILinkPolicyAction
    {
        public LinkPolicy LinkPolicy => LinkPolicy.UnlinkOnDivergence;

        public bool HasEffect => true;

        public long EstimatedBytes { get; } =
            ChartProjectFootprint.EstimateHistoryBytes(oldArrangement) + ChartProjectFootprint.EstimateHistoryBytes(newArrangement);

        public void Execute() =>
            service.RestoreArrangementSnapshot(newArrangement, arrangementIndex, levelIndex, vocalTrackIndex);

        public void Undo() =>
            service.RestoreArrangementSnapshot(oldArrangement, arrangementIndex, levelIndex, vocalTrackIndex);
    }

    internal sealed class ProjectSnapshotAction(
        ChartSnapshotUndo service,
        ChartProject oldProject,
        ChartProject newProject,
        int arrangementIndex,
        int levelIndex,
        int vocalTrackIndex)
        : IChartAction, ILinkPolicyAction
    {
        public LinkPolicy LinkPolicy => LinkPolicy.UnlinkOnDivergence;

        public bool HasEffect => true;

        /// <summary>Both clones stay alive for as long as the step is in the history.</summary>
        public long EstimatedBytes { get; } =
            ChartProjectFootprint.EstimateHistoryBytes(oldProject) + ChartProjectFootprint.EstimateHistoryBytes(newProject);

        public void Execute() => Restore(newProject);

        public void Undo() => Restore(oldProject);

        private void Restore(ChartProject snapshot)
        {
            var external = new ProjectSnapshotExternalState(service._projectState.ActiveProject, oldProject, newProject);
            service.RestoreProjectSnapshot(snapshot, arrangementIndex, levelIndex, vocalTrackIndex);
            external.Restore(service._projectState.ActiveProject!);
        }
    }
}
