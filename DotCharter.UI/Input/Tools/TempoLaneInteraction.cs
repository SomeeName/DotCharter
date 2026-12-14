using DotCharter.UI.Editing.Tempo;
using DotCharter.UI.Input.Tools.EventInteractionGestures;

namespace DotCharter.UI.Input.Tools;

/// <summary>
///     The pointer on the tempo lane, asked first by <see cref="EventInteractionTool" /> for a press inside the lane. It
///     takes only what is drawn there: the "Tempo" chip opens and closes the lane; a press on a dot drags its tempo
///     (<see cref="TempoPointDragGesture" />); a double-click or a right-click on a dot opens the Beat dialog on that beat,
///     whose tempo point rows are the lane's popup. Everything else falls through to the beat handling the ribbon has
///     always had, so a beat line is grabbed in the lane as anywhere else in the ribbon, and the measure band above is
///     never touched.
/// </summary>
public sealed class TempoLaneInteraction
{
    private const long DoubleClickTicks = 5_000_000; // 500 ms

    private readonly IAppLogger _logger;
    private readonly ILocalizationService _localization;
    private int _lastClickedBeat = -1;
    private long _lastClickTicks;

    public TempoLaneInteraction(IHistoryService history, IConfigurationService config, IAppLogger logger,
        ILocalizationService localization)
    {
        _logger = logger;
        _localization = localization;
        Gesture = new TempoPointDragGesture(history, config, logger);
    }

    /// <summary>The dot drag, active between a press on a dot and the release.</summary>
    public TempoPointDragGesture Gesture { get; }

    /// <summary>Handles a press in the lane; false when it hit nothing of the lane's, for the caller to handle.</summary>
    public bool Press(ToolContext context)
    {
        var vm = context.ViewModel;
        var lane = vm.ChartEditor.TempoLane;
        var track = context.Track;
        var left = context.Properties.IsLeftButtonPressed;

        if (lane.ChipContains(context.Position))
        {
            if (!left) return true;
            track.Ribbon.ShowTempoLane = !track.Ribbon.ShowTempoLane;
            _logger.Info(AppLogCategory.Input, $"Tempo lane {(track.Ribbon.ShowTempoLane ? "opened" : "closed")}.");
            return true;
        }

        var hit = lane.DotAt(context.Position);
        if (hit < 0) return false;

        var now = DateTime.UtcNow.Ticks;
        var doubleClick = left && hit == _lastClickedBeat && now - _lastClickTicks < DoubleClickTicks;
        _lastClickedBeat = left ? hit : -1;
        _lastClickTicks = now;
        if (doubleClick || context.Properties.IsRightButtonPressed)
        {
            OpenBeat(context, hit);
            return true;
        }

        if (!left) return true;
        if (vm.ProjectState.ActiveProject?.IsBeatMapLocked == true)
        {
            _logger.Info(AppLogCategory.Events, "Tempo point drag blocked; tempo/beat map is locked.");
            vm.ProjectState.SetMessage(_localization["Status_BeatMapLocked"]);
            return true;
        }

        Gesture.Start(track, lane, hit, context.Position, lane.BpmPerPixel());
        return true;
    }

    /// <summary>Marks the dot under the pointer as hovered, or none when the pointer is off the lane.</summary>
    public static void Hover(ToolContext context, bool inLane)
    {
        var lane = context.ViewModel.ChartEditor.TempoLane;
        lane.HoveredBeat = inLane ? lane.DotAt(context.Position) : -1;
    }

    /// <summary>
    ///     Hovers the beat line under the pointer in the bar row or the lane, so its chip shows the beat's tempo and time
    ///     signature (<see cref="BeatLineHover" />). A tempo dot under the pointer wins: its own label already says it.
    /// </summary>
    public static void HoverLine(ToolContext context, bool inRow)
    {
        var lane = context.ViewModel.ChartEditor.TempoLane;
        var beats = context.Track.Beats;
        var index = inRow && lane.HoveredBeat < 0
            ? BeatLineHover.BeatAt(beats, context.ExactTimeMs, context.ViewModel.ProjectState.PixelsPerMs)
            : -1;
        lane.HoverLine(beats, index);
    }

    private void OpenBeat(ToolContext context, int beat)
    {
        var beats = context.Track.Beats;
        if (beat < 0 || beat >= beats.Count) return;
        _lastClickedBeat = -1;
        _logger.Info(AppLogCategory.Events, $"Opening the Beat dialog from the tempo lane. BeatIndex={beat}, bpm={beats[beat].Bpm:0.###}.");
        context.ViewModel.ShellDialogs.OpenBeat(beats[beat], beat);
    }
}
