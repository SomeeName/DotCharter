using Avalonia;
using Avalonia.Input;
using DotCharter.Presentation.Contracts.Dialogs;
using DotCharter.Services.Editing.Maintenance;
using DotCharter.UI.Controls.Layers;
using DotCharter.UI.Editing.Linking;
using DotCharter.UI.Editing.Tracks;
using DotCharter.UI.Input.Tools.EventInteractionGestures;

namespace DotCharter.UI.Input.Tools;

public enum EventRowType
{
    Tone,
    Section,
    Phrase,
    Lyric,
    Link,
    Showlight,
    Tempo,
    StemPitch,
    Other
}

/// <summary>
/// Dispatcher for the event-ribbon pointer surface. Owns four mutually
/// exclusive gestures (beat-drag, the lyric row's <see cref="LyricRowInteraction"/>, event-point-drag, tone-change-drag) and the
/// double-click bookkeeping for opening dialogs. All actual mutation is
/// delegated to the gesture classes; this file is intentionally a router.
/// </summary>
public class EventInteractionTool : IEditorTool
{
    private const long DoubleClickTicks = 5_000_000; // 500 ms

    private readonly IConfigurationService _configService;
    private readonly IEventEditingService _eventEditingService;
    private readonly IHistoryService _historyManager;
    private readonly IAppLogger _logger;
    private readonly PinnedLabelHitRegistry _pinnedRegistry;
    private readonly ILocalizationService _localization;

    private readonly BeatDragGesture _beatDrag;
    private readonly LyricRowInteraction _lyrics;
    private readonly EventPointDragGesture _eventPointDrag;
    private readonly ToneChangeDragGesture _toneDrag;
    private readonly ShowlightRowInteraction _showlights;
    private readonly TempoLaneInteraction _tempoLane;
    private readonly StemPitchLaneInteraction _stemPitchLane;

    private BeatMarker? _lastClickedBeat;
    private long _lastBeatClickTicks;
    private EventPoint? _lastClickedEventPoint;
    private ToneChange? _lastClickedTone;
    private long _lastClickTicks;

    public EventInteractionTool(IEventEditingService eventEditingService,
        IHistoryService historyManager, IConfigurationService configService, IAppLogger logger,
        PinnedLabelHitRegistry pinnedRegistry, ILocalizationService localization,
        ITempoMapMaintenance maintenance, ProjectState projectState)
    {
        _eventEditingService = eventEditingService;
        _localization = localization;
        _historyManager = historyManager;
        _configService = configService;
        _logger = logger;
        _pinnedRegistry = pinnedRegistry;

        _beatDrag = new BeatDragGesture(historyManager, configService, logger,
            new WholeGridDrag(maintenance, projectState, localization));
        _lyrics = new LyricRowInteraction(historyManager, configService, logger);
        _eventPointDrag = new EventPointDragGesture(eventEditingService, logger);
        _toneDrag = new ToneChangeDragGesture(historyManager, logger);
        _showlights = new ShowlightRowInteraction(historyManager, logger, localization, ShowlightRowInteraction.FromWindow);
        _tempoLane = new TempoLaneInteraction(historyManager, configService, logger, localization);
        _stemPitchLane = new StemPitchLaneInteraction(logger);
    }

    private IEventGesture? ActiveGesture
    {
        get
        {
            if (_beatDrag.IsActive) return _beatDrag;
            if (_lyrics.Active is { } lyricGesture) return lyricGesture;
            if (_eventPointDrag.IsActive) return _eventPointDrag;
            if (_toneDrag.IsActive) return _toneDrag;
            if (_showlights.Gesture.IsActive) return _showlights.Gesture;
            if (_tempoLane.Gesture.IsActive) return _tempoLane.Gesture;
            if (_stemPitchLane.Gesture.IsActive) return _stemPitchLane.Gesture;
            return null;
        }
    }

    /// <summary>A left press on a sticky badge opens the event editor on the marker in effect (the
    /// badge's own time) of the clicked arrangement. Returns false when the press missed every badge.</summary>
    internal static bool TryOpenPinnedBadge(PinnedLabelHitRegistry registry, object viewport, Point position,
        bool leftPressed, Arrangement? arrangement, Action<double, Arrangement?> openEvent)
    {
        if (!leftPressed || !registry.TryHit(viewport, position, out var pinned) ||
            pinned.Kind == PinnedLabelHitRegistry.PinnedLabelKind.Showlight)
        {
            return false;
        }

        openEvent(pinned.TimeMs, arrangement);
        return true;
    }

    public void OnPointerPressed(PointerPressedEventArgs e, ToolContext context)
    {
        var vm = context.ViewModel;
        var track = context.Track;
        var selection = track.Selection;
        track.FocusArea = EditorFocusArea.TimelineEvents;
        vm.ChartEditor.FocusArea = EditorFocusArea.TimelineEvents;

        selection.ClearPreviews();
        selection.ClearHovers();

        // A pinned showlight block acts on its own cue (select, drag, double-click to edit).
        if (ShowlightRowInteraction.PinnedCueAt(_pinnedRegistry, context) is { } pinnedCue)
        {
            _showlights.Press(e, context, pinnedCue);
            context.Viewport.RequestNextFrameRendering();
            return;
        }

        if (TryOpenPinnedBadge(_pinnedRegistry, context.Viewport, context.Position,
                context.Properties.IsLeftButtonPressed, track.Arrangement, vm.ShellDialogs.OpenEvent))
        {
            _logger.Info(AppLogCategory.Events, "Clicked a pinned label; opened the event dialog.");
            context.Viewport.RequestNextFrameRendering();
            return;
        }

        var rowType = GetRowType(context.Position.Y, context);
        _logger.Info(AppLogCategory.Input,
            $"Pointer pressed in event area. Row={rowType}, snapped={FormatPosition(context.SnappedPosition, track)}, exactMs={context.ExactTimeMs:0.###}, left={context.Properties.IsLeftButtonPressed}, right={context.Properties.IsRightButtonPressed}, modifiers={context.Modifiers}.");

        if (rowType == EventRowType.Lyric)
        {
            _lyrics.Press(e, context);
            context.Viewport.RequestNextFrameRendering();
            return;
        }

        if (rowType == EventRowType.StemPitch)
        {
            _stemPitchLane.Press(context);
            context.Viewport.RequestNextFrameRendering();
            return;
        }

        if (rowType == EventRowType.Tempo)
        {
            // The lane takes only its chip and its dots; any other press there is a beat press, as before the lane.
            var handled = _tempoLane.Press(context);
            context.Viewport.RequestNextFrameRendering();
            if (handled) return;
            HandleBeatRowPress(context);
            return;
        }

        if (rowType == EventRowType.Showlight)
        {
            _showlights.Press(e, context);
            context.Viewport.RequestNextFrameRendering();
            return;
        }

        if (rowType == EventRowType.Link)
        {
            if (LinkAt(context) is { } span)
            {
                _logger.Info(AppLogCategory.Events, $"Clicked link chip {span.Letter}; opening the link panel.");
                vm.ChartEditor.LinkHighlight.RequestPanel(new LinkPanelRequest(span.Group.Id, context.Viewport,
                    context.Position, context.Track.Arrangement, span.Placement.Position));
            }

            return;
        }

        if (rowType == EventRowType.Other)
        {
            HandleBeatRowPress(context);
            return;
        }

        HandleEventRowPress(context, rowType);
    }

    private void HandleBeatRowPress(ToolContext context)
    {
        var vm = context.ViewModel;
        var track = context.Track;

        var hitBeat = track.Beats.FirstOrDefault(b =>
            Math.Abs(b.Time - context.ExactTimeMs) < 15 / vm.ProjectState.PixelsPerMs);
        if (hitBeat == null) return;

        var isLocked = vm.ProjectState.ActiveProject?.IsBeatMapLocked == true;
        if (context.Properties.IsLeftButtonPressed)
        {
            var nowTicks = DateTime.UtcNow.Ticks;
            if (nowTicks - _lastBeatClickTicks < DoubleClickTicks &&
                ReferenceEquals(_lastClickedBeat, hitBeat))
            {
                var beatIndex = track.Beats.IndexOf(hitBeat);
                _logger.Info(AppLogCategory.Events,
                    $"Double-clicked beat; opening dialog. BeatIndex={beatIndex}, timeMs={hitBeat.Time:0.###}, bpm={hitBeat.Bpm:0.###}.");
                vm.ShellDialogs.OpenBeat(hitBeat, beatIndex);
                _lastBeatClickTicks = 0;
                _lastClickedBeat = null;
                context.Viewport.RequestNextFrameRendering();
                return;
            }

            _lastBeatClickTicks = nowTicks;
            _lastClickedBeat = hitBeat;

            if (isLocked)
            {
                _logger.Info(AppLogCategory.Events, "Beat left-click drag blocked; tempo/beat map is locked.");
                vm.ProjectState.SetMessage(_localization["Status_BeatMapLocked"]);
                return;
            }

            // Shift+drag moves the whole grid, spacing kept.
            _beatDrag.Start(track, hitBeat, track.Beats.IndexOf(hitBeat), context.ExactTimeMs, context.Position,
                context.Modifiers.HasFlag(KeyModifiers.Shift));
            context.Viewport.RequestNextFrameRendering();
        }
        else if (context.Properties.IsRightButtonPressed)
        {
            var beatIndex = track.Beats.IndexOf(hitBeat);
            if (hitBeat.IsAnchor && !isLocked)
            {
                _logger.Info(AppLogCategory.Events,
                    $"Right-click delete anchor. BeatIndex={beatIndex}, timeMs={hitBeat.Time:0.###}.");
                DeleteAnchor(context, beatIndex);
                context.Viewport.RequestNextFrameRendering();
                return;
            }

            _logger.Info(AppLogCategory.Events,
                $"Opening beat dialog from right-click. BeatIndex={beatIndex}, timeMs={hitBeat.Time:0.###}, bpm={hitBeat.Bpm:0.###}.");
            vm.ShellDialogs.OpenBeat(hitBeat, beatIndex);
            context.Viewport.RequestNextFrameRendering();
        }
    }

    private void HandleEventRowPress(ToolContext context, EventRowType rowType)
    {
        var vm = context.ViewModel;
        var track = context.Track;
        var selection = track.Selection;

        var hitEp = EventInteractionHitTester.HitTestEvent(
            track.EventPoints, track.Beats, rowType, context.ExactTimeMs, vm.ProjectState.PixelsPerMs);
        var hitTone = EventInteractionHitTester.HitTestTone(
            track.Tones, track.Beats, rowType, context.ExactTimeMs, vm.ProjectState.PixelsPerMs);

        if (hitEp != null)
        {
            HandleEventPointPress(context, hitEp);
            return;
        }

        if (hitTone != null)
        {
            HandleTonePress(context, hitTone);
            return;
        }

        if (context.Properties.IsLeftButtonPressed)
        {
            _logger.Info(AppLogCategory.Events,
                $"Left-click empty event row {rowType}; selection unchanged, no event created.");
            context.Viewport.RequestNextFrameRendering();
            return;
        }

        if (context.Properties.IsRightButtonPressed)
        {
            selection.SelectedEventPoints.Clear();
            selection.SelectedTones.Clear();
            _logger.Info(AppLogCategory.Events,
                $"Right-click empty event row {rowType}; opening event dialog at exactMs={context.ExactTimeMs:0.###}, snapped={FormatPosition(context.SnappedPosition, track)}.");
            if (rowType == EventRowType.Section) vm.ShellDialogs.AddSectionInPlace(context.Viewport, context.ExactTimeMs, track.Arrangement);
            else if (rowType == EventRowType.Phrase) ShowPhraseRowMenu(context);
            else vm.ShellDialogs.OpenEvent(context.ExactTimeMs, track.Arrangement);
            context.Viewport.RequestNextFrameRendering();
        }
    }

    /// <summary>
    ///     An empty spot of the Phrases row offers Place phrase first and the full event dialog as "More…"; both
    ///     act on the clicked spot and arrangement, captured now because the context is shared and mutable.
    /// </summary>
    private static void ShowPhraseRowMenu(ToolContext context)
    {
        var vm = context.ViewModel;
        var viewport = context.Viewport;
        var timeMs = context.ExactTimeMs;
        var arrangement = context.Track.Arrangement;
        viewport.ShowContextMenu(TimelineContextMenuBuilder.ForPhraseRow(
            () => vm.ShellDialogs.PlaceMarkerAt(PlaceMarkerKind.Phrase, timeMs, arrangement),
            () => vm.ShellDialogs.OpenPhraseEvent(timeMs, arrangement),
            vm.ProjectState.Keybinds.PlacePhrase));
    }

    private void HandleEventPointPress(ToolContext context, EventPoint hitEp)
    {
        var vm = context.ViewModel;
        var track = context.Track;
        var selection = track.Selection;

        if (context.Properties.IsLeftButtonPressed)
        {
            var now = DateTime.UtcNow.Ticks;
            if (now - _lastClickTicks < DoubleClickTicks && _lastClickedEventPoint == hitEp)
            {
                vm.ShellDialogs.OpenEvent(hitEp.Position.GetPositionMs(track.Beats), track.Arrangement);
                _logger.Info(AppLogCategory.Events,
                    $"Double-clicked event point; opening dialog at {FormatPosition(hitEp.Position, track)}. Section='{hitEp.Section}', phrase='{hitEp.Phrase}'.");
                _eventPointDrag.Cancel(context);
                context.Viewport.RequestNextFrameRendering();
                return;
            }

            _lastClickTicks = now;
            _lastClickedEventPoint = hitEp;
            _lastClickedTone = null;

            if (!context.Modifiers.HasFlag(KeyModifiers.Control) &&
                !context.Modifiers.HasFlag(KeyModifiers.Shift))
            {
                if (!selection.SelectedEventPoints.Contains(hitEp))
                {
                    selection.SelectedEventPoints.Clear();
                    selection.SelectedTones.Clear();
                }
            }

            if (!selection.SelectedEventPoints.Contains(hitEp))
                selection.SelectedEventPoints.Add(hitEp);
            _logger.Info(AppLogCategory.Events,
                $"Selected event point at {FormatPosition(hitEp.Position, track)}. Section='{hitEp.Section}', phrase='{hitEp.Phrase}', selectedCount={selection.SelectedEventPoints.Count}.");

            _eventPointDrag.Start(track, hitEp, context.ExactTimeMs, context.Position);
        }
        else if (context.Properties.IsRightButtonPressed)
        {
            // Right-click on an EMPTY row opens the dialog, so right-click on a
            // marker opening it too is the only consistent reading. Deleting on a
            // plain right-click would lose markers silently, with nothing on screen
            // saying what happened. Deleting is still one
            // gesture, it just has to be deliberate: Shift+right-click, or the
            // Delete key on the selected marker.
            if (context.Modifiers.HasFlag(KeyModifiers.Shift))
            {
                _logger.Info(AppLogCategory.Events,
                    $"Shift+right-click delete event point at {FormatPosition(hitEp.Position, track)}. " +
                    $"Section='{hitEp.Section}', phrase='{hitEp.Phrase}'.");
                _eventEditingService.RemoveEventPoints(new[] { hitEp });
            }
            else
            {
                if (!selection.SelectedEventPoints.Contains(hitEp))
                {
                    selection.SelectedEventPoints.Clear();
                    selection.SelectedTones.Clear();
                    selection.SelectedEventPoints.Add(hitEp);
                }

                vm.ShellDialogs.OpenEvent(hitEp.Position.GetPositionMs(track.Beats), track.Arrangement);
                _logger.Info(AppLogCategory.Events,
                    $"Right-click event point; opening dialog at {FormatPosition(hitEp.Position, track)}. " +
                    $"Section='{hitEp.Section}', phrase='{hitEp.Phrase}'.");
            }
        }

        context.Viewport.RequestNextFrameRendering();
    }

    private void HandleTonePress(ToolContext context, ToneChange hitTone)
    {
        var vm = context.ViewModel;
        var track = context.Track;
        var selection = track.Selection;

        if (context.Properties.IsLeftButtonPressed)
        {
            var now = DateTime.UtcNow.Ticks;
            if (now - _lastClickTicks < DoubleClickTicks && _lastClickedTone == hitTone)
            {
                vm.ShellDialogs.OpenEvent(hitTone.Position.GetPositionMs(track.Beats), track.Arrangement);
                _logger.Info(AppLogCategory.Events,
                    $"Double-clicked tone change; opening dialog at {FormatPosition(hitTone.Position, track)}. Tone='{hitTone.ToneName}'.");
                _toneDrag.Cancel(context);
                context.Viewport.RequestNextFrameRendering();
                return;
            }

            _lastClickTicks = now;
            _lastClickedTone = hitTone;
            _lastClickedEventPoint = null;

            if (!context.Modifiers.HasFlag(KeyModifiers.Control) &&
                !context.Modifiers.HasFlag(KeyModifiers.Shift))
            {
                if (!selection.SelectedTones.Contains(hitTone))
                {
                    selection.SelectedEventPoints.Clear();
                    selection.SelectedTones.Clear();
                }
            }

            if (!selection.SelectedTones.Contains(hitTone))
                selection.SelectedTones.Add(hitTone);

            _logger.Info(AppLogCategory.Events,
                $"Selected tone change at {FormatPosition(hitTone.Position, track)}. Tone='{hitTone.ToneName}', selectedCount={selection.SelectedTones.Count}.");

            _toneDrag.Start(track, hitTone, context.ExactTimeMs, context.Position);
        }
        else if (context.Properties.IsRightButtonPressed)
        {
            _logger.Info(AppLogCategory.Events,
                $"Right-click delete tone change at {FormatPosition(hitTone.Position, track)}. Tone='{hitTone.ToneName}'.");
            // Out of the selection first — the left-click above put it there.
            selection.SelectedTones.Remove(hitTone);
            _historyManager.Do(new RemoveToneChangesAction(track.Tones, new[] { hitTone }));
            // Prune, exactly as the lyric branch does and as
            // EventEditingService.RemoveEventPoints does for markers: a stale
            // selection entry makes the next Delete push a node that removes
            // nothing and whose undo re-inserts the tone change.
            selection.SelectedTones.Remove(hitTone);
            if (ReferenceEquals(selection.HoveredTone, hitTone)) selection.HoveredTone = null;
            vm.ChartEditor.RequestRedraw();
        }

        context.Viewport.RequestNextFrameRendering();
    }

    /// <summary>
    ///     A lyric click REPLACES the selection, as a click on the note lane does. Setting
    ///     only <see cref="ISelectionService.SelectedLyric" /> would leave a note picked a moment earlier
    ///     still selected — and <c>TimelineWheelAdjuster</c> tries selected sounds before the
    ///     lyric, so wheeling to lengthen the lyric would lengthen the NOTE.
    ///     Clears the clicked track's selection too when it is a stacked row with its own.
    /// </summary>
    public static void SelectLyricAlone(ISelectionService editorSelection, ISelectionService trackSelection,
        LyricEvent lyric)
    {
        editorSelection.ClearSelections();
        if (!ReferenceEquals(trackSelection, editorSelection)) trackSelection.ClearSelections();
        editorSelection.SelectedLyric = lyric;
    }

    public void OnPointerMoved(PointerEventArgs e, ToolContext context)
    {
        var track = context.Track;
        var active = ActiveGesture;
        var dragTrack = (active as BeatDragGesture)?.Track
                        ?? _lyrics.ActiveTrack
                        ?? (active as EventPointDragGesture)?.Track
                        ?? (active as ToneChangeDragGesture)?.Track
                        ?? (active as ShowlightDragGesture)?.Track
                        ?? (active as TempoPointDragGesture)?.Track
                        ?? (active as StemPitchHeightDragGesture)?.Track
                        ?? track;
        dragTrack.Selection.ClearPreviews();
        if (!ReferenceEquals(dragTrack, track)) track.Selection.ClearPreviews();

        if (context.Properties.IsLeftButtonPressed && active != null)
        {
            active.OnMoved(context);
            context.Viewport.RequestNextFrameRendering();
            return;
        }

        var rowType = GetRowType(context.Position.Y, context);
        var selection = track.Selection;
        context.ViewModel.ChartEditor.LinkHighlight.SetHovered(
            rowType == EventRowType.Link ? LinkAt(context)?.Group.Id : null, context.Viewport, context.Position);

        selection.HoveredEventPoint = EventInteractionHitTester.HitTestEvent(
            track.EventPoints, track.Beats, rowType, context.ExactTimeMs, context.ViewModel.ProjectState.PixelsPerMs);
        selection.HoveredTone = EventInteractionHitTester.HitTestTone(
            track.Tones, track.Beats, rowType, context.ExactTimeMs, context.ViewModel.ProjectState.PixelsPerMs);
        ShowlightRowInteraction.Hover(context, rowType == EventRowType.Showlight,
            ShowlightRowInteraction.PinnedCueAt(_pinnedRegistry, context));
        TempoLaneInteraction.Hover(context, rowType == EventRowType.Tempo);
        StemPitchLaneInteraction.Hover(context, rowType == EventRowType.StemPitch);
        TempoLaneInteraction.HoverLine(context, rowType is EventRowType.Tempo or EventRowType.Other);
        if (rowType == EventRowType.Lyric)
        {
            var (lyric, _) = EventInteractionHitTester.HitTestLyric(
                context.ViewModel.ChartEditor.ActiveVocalTrack?.Phrases, context.ViewModel.ChartEditor.Beats,
                context.ExactTimeMs, context.ViewModel.ProjectState.PixelsPerMs);
            selection.HoveredLyric = lyric;
        }
        else
        {
            selection.HoveredLyric = null;
        }

        var ghostRow = HoverGhostRow(rowType, selection, context.ViewModel.ChartEditor.Selection.HoveredShowlight != null);
        if (RowHoverGhost.LabelKey(ghostRow) is { } labelKey)
            selection.PreviewEventPoints.Add(RowHoverGhost.Create(ghostRow, context.SnappedPosition, _localization[labelKey]));

        context.Viewport.RequestNextFrameRendering();
    }

    public void OnPointerReleased(PointerReleasedEventArgs e, ToolContext context)
    {
        if (_lyrics.Release(context))
        {
            ResetVisuals(context);
            return;
        }

        var active = ActiveGesture;
        if (active != null && active.HasDragged)
            active.Commit(context);
        else
            active?.Cancel(context);

        ResetVisuals(context);
    }

    public void OnPointerExited(PointerEventArgs e, ToolContext context)
    {
        if (ActiveGesture == null) ResetVisuals(context);
    }

    public void Cancel(ToolContext context)
    {
        ActiveGesture?.Cancel(context);
        ResetVisuals(context);
    }

    private void ResetVisuals(ToolContext context)
    {
        var track = context.Track;
        track.Selection.PreviewEventPoints.Clear();
        track.Selection.ClearHovers();
        context.ViewModel.ChartEditor.LinkHighlight.SetHovered(null);
        context.ViewModel.ChartEditor.Selection.HoveredShowlight = null;
        context.ViewModel.ChartEditor.TempoLane.HoveredBeat = -1;
        context.ViewModel.ChartEditor.StemPitchLane.ClearHover();
        context.ViewModel.ChartEditor.TempoLane.HoverLine(context.Track.Beats, -1);
        context.Viewport.RequestNextFrameRendering();
    }

    private void DeleteAnchor(ToolContext context, int beatIndex)
    {
        var vm = context.ViewModel;
        var track = context.Track;
        var beats = track.Beats;

        var result = AnchorRemovalMath.Compute(beats, beatIndex);
        if (result == null) return;

        var (oldBeats, newBeats) = result.Value;
        var action = new MutateBeatsAction(beats, oldBeats, newBeats,
            () =>
            {
                ChartSpacingEnforcer.EnforceProject(vm.ProjectState.ActiveProject,
                    _configService.LoadAppConfig());
                vm.ChartEditor.RequestRedraw();
            });
        _historyManager.Do(action);
    }

    /// <summary>
    ///     The row whose hover ghost an empty spot shows: the hovered row itself, unless the
    ///     pointer is over an item already there. LINKS and the band below the rows show none — a click
    ///     there adds nothing.
    /// </summary>
    internal static EventRow HoverGhostRow(EventRowType rowType, ISelectionService selection, bool overShowlight)
    {
        var onItem = selection.HoveredEventPoint != null || selection.HoveredTone != null;
        return rowType switch
        {
            EventRowType.Tone when !onItem => EventRow.Tone,
            EventRowType.Section when !onItem => EventRow.Section,
            EventRowType.Phrase when !onItem => EventRow.Phrase,
            EventRowType.Lyric when selection.HoveredLyric == null => EventRow.Lyric,
            EventRowType.Showlight when !overShowlight => EventRow.Showlight,
            _ => EventRow.None
        };
    }

    private static EventRowType GetRowType(double y, ToolContext context)
    {
        var ribbon = context.Viewport.TopRibbon;
        if (ribbon.IsInTempoLane(y)) return EventRowType.Tempo;
        if (ribbon.IsInStemPitchLane(y)) return EventRowType.StemPitch;
        return ribbon.HitTestRow(y) switch
        {
            EventRow.Tone => EventRowType.Tone,
            EventRow.Section => EventRowType.Section,
            EventRow.Phrase => EventRowType.Phrase,
            EventRow.Lyric => EventRowType.Lyric,
            EventRow.Link => EventRowType.Link,
            EventRow.Showlight => EventRowType.Showlight,
            _ => EventRowType.Other
        };
    }

    /// <summary>
    ///     The LINKS-row span under the pointer, in this track's arrangement: the drawn label
    ///     (chip and count) under it first, then the span whose time holds it.
    /// </summary>
    private static LinkSpan? LinkAt(ToolContext context) =>
        context.ViewModel.ChartEditor.LinkHighlight.RowSpanAt(context.Track.Arrangement,
            LinkLaneModel.Spans(context.ViewModel.ProjectState.ActiveProject, context.Track.Arrangement), context.ExactTimeMs);

    private static string FormatPosition(FractionalPosition position, TrackEditorContext track)
        => position.FormatWithMs(track.Beats);
}
