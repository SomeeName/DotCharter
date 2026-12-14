using Avalonia;
using Avalonia.Input;
using DotCharter.UI.Editing.Tempo;

namespace DotCharter.UI.Input.Tools.EventInteractionGestures;

/// <summary>
///     Drag a dot of the tempo lane up or down to change that tempo point's tempo. The beats move live while
///     dragging (<see cref="TempoLaneEdit" />: anchors never move, the point keeps its transition); the release commits
///     ONE <see cref="MutateBeatsAction" />, so the whole gesture is one undo step. A click without movement changes
///     nothing.
/// </summary>
public sealed class TempoPointDragGesture : IEventGesture
{
    private readonly IConfigurationService _configService;
    private readonly IHistoryService _history;
    private readonly IAppLogger _logger;
    private readonly GestureDragThreshold _threshold = new();

    private List<BeatMarker> _originalBeats = [];
    private BeatMarker[] _beatTargets = [];
    private TempoLane? _lane;
    private int _beat = -1;
    private double _startY;
    private double _startBpm;
    private double _bpmPerPixel;
    private double _appliedBpm;
    private TempoTransition _transition;

    public TempoPointDragGesture(IHistoryService history, IConfigurationService configService, IAppLogger logger)
    {
        _history = history;
        _configService = configService;
        _logger = logger;
    }

    public bool IsActive { get; private set; }

    public bool HasDragged => _threshold.HasDragged;

    public TrackEditorContext? Track { get; private set; }

    /// <summary>The tempo the drag would commit now.</summary>
    public double AppliedBpm => _appliedBpm;

    public void Start(TrackEditorContext track, TempoLane lane, int beat, Point press, double bpmPerPixel)
    {
        Track = track;
        _lane = lane;
        _beat = beat;
        _startY = press.Y;
        _bpmPerPixel = bpmPerPixel;
        _originalBeats = TempoMapRecalculator.Snapshot(track.Beats);
        _beatTargets = [.. track.Beats];
        _startBpm = _appliedBpm = _originalBeats[beat].Bpm;
        _transition = TempoPoints.TransitionAt(_originalBeats, beat);
        lane.DraggedBeat = beat;
        IsActive = true;
        _threshold.Arm(press);
        _logger.Info(AppLogCategory.Events,
            $"Started tempo point drag. BeatIndex={beat}, bpm={_startBpm:0.###}, transition={_transition}.");
    }

    public void OnMoved(ToolContext context)
    {
        if (!IsActive || Track == null || !HasOriginalBeatOrder())
        {
            Reset();
            return;
        }

        if (!_threshold.Observe(context.Position)) return;
        // Up is faster. Shift drags in hundredths for a fine change; otherwise the tempo moves in tenths.
        var raw = _startBpm - (context.Position.Y - _startY) * _bpmPerPixel;
        var step = context.Modifiers.HasFlag(KeyModifiers.Shift) ? 0.01 : 0.1;
        var bpm = Math.Clamp(Math.Round(raw / step) * step, TempoRampEdit.MinBpm, TempoRampEdit.MaxBpm);
        Preview(bpm);
    }

    /// <summary>Shows the beats at <paramref name="bpm" />; a tempo the edit refuses keeps the last one that fitted.</summary>
    public void Preview(double bpm)
    {
        if (Track == null) return;
        Restore();
        if (TempoLaneEdit.SetTempo(Track.Beats, _beat, bpm, _transition, keepLaterBeats: false))
        {
            _appliedBpm = bpm;
            return;
        }

        Restore();
        TempoLaneEdit.SetTempo(Track.Beats, _beat, _appliedBpm, _transition, keepLaterBeats: false);
    }

    public void Commit(ToolContext context)
    {
        if (!IsActive || Track == null || !HasOriginalBeatOrder())
        {
            Reset();
            return;
        }

        var vm = context.ViewModel;
        CommitTo(() =>
        {
            ChartSpacingEnforcer.EnforceProject(vm.ProjectState.ActiveProject, _configService.LoadAppConfig());
            vm.ChartEditor.RequestRedraw();
        });
    }

    /// <summary>Puts the live beats back, then does the edit as one history step that runs <paramref name="after" />.</summary>
    public void CommitTo(Action after)
    {
        if (Track == null) return;
        var beats = Track.Beats;
        var newBeats = TempoMapRecalculator.Snapshot(beats);
        Restore();
        var oldBeats = _originalBeats.ToList();
        var changed = Math.Abs(_appliedBpm - _startBpm) > 1e-9;
        if (changed && _history.Do(new MutateBeatsAction(beats, oldBeats, newBeats, after)))
        {
            _logger.Info(AppLogCategory.Events,
                $"Committed tempo point drag. BeatIndex={_beat}, oldBpm={_startBpm:0.###}, newBpm={_appliedBpm:0.###}, " +
                $"transition={_transition}.");
        }

        Reset();
    }

    public void Cancel(ToolContext context)
    {
        if (IsActive && Track != null && HasOriginalBeatOrder()) Restore();
        Reset();
    }

    private void Restore()
    {
        for (var i = 0; i < Track!.Beats.Count && i < _originalBeats.Count; i++)
        {
            Track.Beats[i].Time = _originalBeats[i].Time;
            Track.Beats[i].Bpm = _originalBeats[i].Bpm;
            Track.Beats[i].IsAnchor = _originalBeats[i].IsAnchor;
        }
    }

    private void Reset()
    {
        _lane?.DraggedBeat = -1;
        _lane = null;
        _originalBeats = [];
        _beatTargets = [];
        _beat = -1;
        Track = null;
        IsActive = false;
        _threshold.Reset();
    }

    // A structural edit during the drag owns the new grid; never restore the old snapshot over it.
    private bool HasOriginalBeatOrder() =>
        Track != null && Track.Beats.SequenceEqual(_beatTargets, ReferenceEqualityComparer.Instance);
}
