using Avalonia;
using DotCharter.Services.Editing.Showlights;
using DotCharter.UI.Editing.Showlights;

namespace DotCharter.UI.Input.Tools.EventInteractionGestures;

/// <summary>
///     Drag showlights (the pressed one, or every selected one when it is selected) along the
///     SHOWLIGHTS row, snapped to the grid. The row draws the blocks at their new place while the
///     pointer is held (<see cref="ShowlightRow.Drag" />); the release pushes ONE undo step through
///     <see cref="ShowlightDrag" />, a cancel changes nothing.
/// </summary>
public sealed class ShowlightDragGesture : IEventGesture
{
    private readonly IHistoryService _historyManager;
    private readonly IAppLogger _logger;
    private readonly DragState _dragState = new();
    private readonly GestureDragThreshold _threshold = new();

    private ShowlightDrag? _drag;
    private ShowlightRow? _row;

    public ShowlightDragGesture(IHistoryService historyManager, IAppLogger logger)
    {
        _historyManager = historyManager;
        _logger = logger;
    }

    public bool IsActive => _dragState.IsDragging;
    public bool HasDragged => _threshold.HasDragged;

    public TrackEditorContext? Track { get; private set; }

    public void Start(TrackEditorContext track, ShowlightRow row, IReadOnlyList<Showlight> all, IEnumerable<Showlight> moving,
        Showlight pressed, double startMouseMs, Point pressOrigin)
    {
        Track = track;
        _row = row;
        _drag = new ShowlightDrag(all, moving);
        row.Drag = _drag;
        _dragState.Start(startMouseMs, pressed.Position);
        _threshold.Arm(pressOrigin);
    }

    public void OnMoved(ToolContext context)
    {
        if (!IsActive || _drag == null) return;
        if (!_threshold.Observe(context.Position)) return;
        _drag.Preview(_dragState.GetDelta(context));
    }

    public void Commit(ToolContext context)
    {
        var project = context.ViewModel.ProjectState.ActiveProject;
        if (IsActive && _drag != null && project != null &&
            _drag.Commit(project.Showlights, context.ViewModel.ChartEditor.RequestRedraw) is { } action &&
            _historyManager.Do(action))
        {
            _logger.Info(AppLogCategory.Events, $"Moved showlights. Count={_drag.Count}, delta={_drag.Applied}.");
        }

        Reset();
    }

    public void Cancel(ToolContext context) => Reset();

    private void Reset()
    {
        _row?.Drag = null;
        _row = null;
        _drag = null;
        Track = null;
        _dragState.Stop();
        _threshold.Reset();
    }
}
