using Avalonia;
using DotCharter.UI.Controls;

namespace DotCharter.UI.Input.Tools.EventInteractionGestures;

/// <summary>
///     A box drag from an empty spot on the lyric row: every syllable the box touches is selected while
///     it is dragged (added to the selection with Shift or Ctrl), and the box is drawn on the row the way
///     the note lanes draw theirs.
/// </summary>
public sealed class LyricMarqueeGesture : IEventGesture
{
    private readonly IAppLogger _logger;
    private readonly GestureDragThreshold _threshold = new();

    private IList<LyricPhrase>? _phrases;
    private LyricEvent[] _kept = [];
    private double _originMs;
    private Point _origin;
    private IChartViewport? _viewport;

    public LyricMarqueeGesture(IAppLogger logger) => _logger = logger;

    public bool IsActive { get; private set; }
    public bool HasDragged => _threshold.HasDragged;
    public TrackEditorContext? Track { get; private set; }

    public void Start(TrackEditorContext track, IList<LyricPhrase> phrases, IEnumerable<LyricEvent> kept,
        double originMs, Point origin)
    {
        Track = track;
        _phrases = phrases;
        _kept = kept.ToArray();
        _originMs = originMs;
        _origin = origin;
        IsActive = true;
        _threshold.Arm(origin);
    }

    public void OnMoved(ToolContext context)
    {
        if (!IsActive || _phrases == null || Track == null) return;
        if (!_threshold.Observe(context.Position)) return;

        var ribbon = context.Viewport.TopRibbon;
        var left = Math.Min(_origin.X, context.Position.X);
        var right = Math.Max(_origin.X, context.Position.X);
        _viewport = context.Viewport;
        _viewport.SetMarquee(new Rect(left, ribbon.LyricY, right - left, ribbon.Bar));
        LyricRowSelection.SelectSpan(context.ViewModel.ChartEditor.Selection, Track.Selection, _phrases,
            context.ViewModel.ChartEditor.Beats, _originMs, context.ExactTimeMs, _kept);
    }

    public void Commit(ToolContext context)
    {
        _logger.Info(AppLogCategory.Events,
            $"Box-selected {context.ViewModel.ChartEditor.Selection.SelectedLyrics.Count} lyric syllables.");
        Cancel(context);
    }

    public void Cancel(ToolContext context)
    {
        _viewport?.SetMarquee(null);
        _viewport = null;
        _phrases = null;
        _kept = [];
        Track = null;
        IsActive = false;
        _threshold.Reset();
    }
}
