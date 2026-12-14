using DotCharter.Services.Editing.Tempo;
using DotCharter.Services.State;

namespace DotCharter.Services.Editing.Maintenance;

/// <summary>
///     Tempo map ▸ Anchor every measure and Tempo map ▸ Remove all anchors (<see cref="BeatAnchorEdit" />). A collaborator
///     <see cref="TempoMapMaintenance" /> owns and forwards to; each verb is one project snapshot, so one undo puts
///     the flags back, and the result says how many beats changed.
/// </summary>
internal sealed class BeatAnchorCommands(
    ProjectState projectState,
    IHistoryService historyService,
    IAppLogger logger,
    Func<ChartProject, ChartProject, IChartAction> projectSnapshot)
{
    public CommandResult AnchorEveryMeasure() =>
        Edit(BeatAnchorEdit.AnchorMeasures, "Status_MeasureAnchorsAddedOne", "Status_MeasureAnchorsAdded", "Status_NoMeasureAnchorsToAdd");

    public CommandResult RemoveAllAnchors() =>
        Edit(BeatAnchorEdit.ClearAnchors, "Status_AnchorsRemovedOne", "Status_AnchorsRemoved", "Status_NoAnchorsToRemove");

    // Runs an anchor-flag edit over the whole grid as one undo step and reports how many beats it changed.
    private CommandResult Edit(Func<IList<BeatMarker>, int, int, int> edit, string oneKey, string manyKey, string noneKey)
    {
        var project = projectState.ActiveProject;
        if (project == null) return CommandResult.NoChartLoaded();
        if (project.IsBeatMapLocked) return CommandResult.BeatMapLocked();

        var after = ChartProjectCloner.Clone(project, retainIdentities: true);
        var changed = edit(after.Beats, 0, after.Beats.Count);
        if (changed == 0) return CommandResult.NothingToDo(noneKey);

        historyService.Do(projectSnapshot(ChartProjectCloner.Clone(project, retainIdentities: true), after));
        logger.Info(AppLogCategory.Editing, $"Anchor flags changed on {changed} beat(s) ({manyKey}).");
        return CommandResult.Counted(CommandOutcome.Done, oneKey, manyKey, changed);
    }
}
