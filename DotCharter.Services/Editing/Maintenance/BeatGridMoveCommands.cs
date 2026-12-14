using System.Globalization;
using DotCharter.Services.Editing.Tempo;
using DotCharter.Services.State;

namespace DotCharter.Services.Editing.Maintenance;

/// <summary>
/// Moving the whole beat grid while every timed element keeps its time: Align beat
///     grid to notes and Shift+drag on a beat. A collaborator
///     <see cref="TempoMapMaintenance" /> owns and forwards to; the snapshot
///     action comes from it, so one undo puts grid and positions back.
/// </summary>
internal sealed class BeatGridMoveCommands(
    ProjectState projectState,
    IHistoryService historyService,
    IAppLogger logger,
    Func<ChartProject, ChartProject, IChartAction> projectSnapshot)
{
    private readonly IHistoryService _historyService = historyService;
    private readonly IAppLogger _logger = logger;
    private readonly ProjectState _projectState = projectState;
    private readonly Func<ChartProject, ChartProject, IChartAction> _projectSnapshot = projectSnapshot;

    /// <summary>
    /// Tempo map ▸ Align beat grid to notes. The grid moves; nothing that
    ///     is timed does — <see cref="BeatGridShift" /> re-places every element at
    ///     its unchanged time on the shifted grid. One project snapshot action,
    ///     like every sibling in the maintenance service, so one undo puts grid and positions back.
    /// </summary>
    public CommandResult AlignBeatGridToNotes(double offsetMs) =>
        ShiftWholeGrid(offsetMs, "Align beat grid",
            () => CommandResult.Done("Status_BeatGridAligned", offsetMs.ToString("+0.0;-0.0;0.0", CultureInfo.CurrentCulture)));

    /// <summary>
    /// Shift+drag on a beat marker: the Align move, after the one 0:00 check
    ///     a whole-grid move makes. A cut-short move still happens, and says so.
    /// </summary>
    public CommandResult MoveBeatGrid(double offsetMs)
    {
        var beats = _projectState.ActiveProject?.Beats;
        var (limited, clamped) = beats == null ? (offsetMs, false) : BeatGridShift.LimitAtZero(beats, offsetMs);
        if (clamped)
        {
            _logger.Info(AppLogCategory.Editing, $"Move beat grid: {offsetMs:0.0} ms cut to {limited:0.0} ms at 0:00.");
            if (Math.Abs(limited) < 1e-9 && _projectState.ActiveProject is { IsBeatMapLocked: false })
            {
                // Already at 0:00: nothing to move, but the user still hears why.
                return CommandResult.NothingToDo("Status_BeatGridMoveClamped");
            }
        }

        return ShiftWholeGrid(limited, "Move beat grid", () => clamped
            ? CommandResult.Done("Status_BeatGridMoveClamped")
            : CommandResult.Done("Status_BeatGridMoved", Seconds(limited), Seconds(_projectState.ActiveProject!.Beats[0].Time)));
    }

    private static string Seconds(double ms) =>
        (ms / 1000.0).ToString("0.000", CultureInfo.CurrentCulture);

    /// <summary>The one whole-grid move behind both verbs above: refusals, one undo step, the log line.</summary>
    private CommandResult ShiftWholeGrid(double offsetMs, string verb, Func<CommandResult> done)
    {
        var project = _projectState.ActiveProject;
        if (project == null) return CommandResult.NoChartLoaded();

        if (project.IsBeatMapLocked)
        {
            _logger.Info(AppLogCategory.Editing, $"{verb} refused: the beat map is locked.");
            return CommandResult.BeatMapLocked();
        }

        try
        {
            var before = ChartProjectCloner.Clone(project, retainIdentities: true);
            var after = ChartProjectCloner.Clone(project, retainIdentities: true);

            var result = BeatGridShift.Apply(after, offsetMs);
            if (!result.Applied) return CommandResult.NothingToDo("Status_TempoMapOperationNoChange");

            _historyService.Do(_projectSnapshot(before, after));
            var outcome = done();
            _logger.Info(AppLogCategory.Editing,
                $"{verb}: moved {offsetMs:0.0} ms, beats added at start " +
                $"{result.BeatsAddedAtStart}, at end {result.BeatsAddedAtEnd}, dropped before 0:00 {result.BeatsDropped}.");
            return outcome;
        }
        catch (Exception ex)
        {
            _logger.Error(AppLogCategory.Editing, $"{verb} failed.", ex);
            return CommandResult.Failed("Status_AlignBeatGridFailed", ex.Message);
        }
    }
}
