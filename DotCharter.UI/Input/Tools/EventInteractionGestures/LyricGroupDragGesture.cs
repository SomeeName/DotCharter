using Avalonia;
using DotCharter.Services.Editing.Lyrics;

namespace DotCharter.UI.Input.Tools.EventInteractionGestures;

/// <summary>
///     Drags every selected syllable together: the grabbed one snaps like a single drag and the rest
///     follow by the same amount (<see cref="LyricGroupDrag" />). The release is ONE undo step.
/// </summary>
public sealed class LyricGroupDragGesture : IEventGesture
{
    private readonly IHistoryService _historyManager;
    private readonly IConfigurationService _configService;
    private readonly IAppLogger _logger;
    private readonly GestureDragThreshold _threshold = new();
    private readonly List<(LyricEvent Lyric, FractionalPosition Position, FractionalPosition End)> _originals = [];

    private LyricEvent? _grabbed;
    private LyricEvent[] _members = [];
    private IList<LyricPhrase>? _phrases;
    private LyricGroupDrag.Plan _plan = LyricGroupDrag.Plan.Empty;
    private double _startMouseMs;

    public LyricGroupDragGesture(IHistoryService historyManager, IConfigurationService configService, IAppLogger logger)
    {
        _historyManager = historyManager;
        _configService = configService;
        _logger = logger;
    }

    public bool IsActive { get; private set; }
    public bool HasDragged => _threshold.HasDragged;
    public TrackEditorContext? Track { get; private set; }

    /// <summary>The syllable the press landed on.</summary>
    public LyricEvent? Grabbed => _grabbed;

    public void Start(TrackEditorContext track, IList<LyricPhrase> phrases, LyricEvent grabbed,
        IEnumerable<LyricEvent> members, double startMouseMs, Point pressOrigin)
    {
        Track = track;
        _phrases = phrases;
        _grabbed = grabbed;
        _members = members.ToArray();
        _startMouseMs = startMouseMs;
        _originals.Clear();
        foreach (var phrase in phrases)
        {
            foreach (var lyric in phrase.Lyrics) _originals.Add((lyric, lyric.Position, lyric.EndPosition));
        }

        IsActive = true;
        _threshold.Arm(pressOrigin);
    }

    public void OnMoved(ToolContext context)
    {
        if (!IsActive || _grabbed == null || _phrases == null) return;
        if (!_threshold.Observe(context.Position)) return;

        Restore();
        _plan = LyricGroupDrag.Plan.Empty;
        var editor = context.ViewModel.ChartEditor;
        var beats = editor.Beats;
        if (beats.Count == 0) return;

        var grabbedStart = _grabbed.Position;
        var startMs = Math.Max(0.0, grabbedStart.GetPositionMs(beats) + context.ExactTimeMs - _startMouseMs);
        var desired = editor.SnapLyricStartMs(startMs) - grabbedStart;
        var config = _configService.LoadAppConfig();
        var minimumLength = LyricPhraseSpacing.MinimumLength(context.ViewModel.Transport.GridDivisor);
        if (LyricGroupDrag.ClampShift(_phrases, _members, desired, beats, config, minimumLength) is not { } shift) return;

        _plan = LyricGroupDrag.Build(_phrases, _members, shift, beats, config, minimumLength);
        LyricGroupDrag.Apply(_plan);
    }

    public void Commit(ToolContext context)
    {
        if (!IsActive || _phrases == null || _plan.IsEmpty)
        {
            Cancel(context);
            return;
        }

        Restore();
        var action = new CompositeAction(LyricGroupDrag.Actions(_phrases, _plan));
        if (_historyManager.Do(action))
            _logger.Info(AppLogCategory.Events, $"Committed lyric group drag of {_members.Length} syllables.");
        Reset();
    }

    public void Cancel(ToolContext context)
    {
        if (IsActive) Restore();
        Reset();
    }

    private void Restore()
    {
        foreach (var (lyric, position, end) in _originals)
        {
            lyric.Position = position;
            lyric.EndPosition = end;
        }
    }

    private void Reset()
    {
        _grabbed = null;
        _members = [];
        _phrases = null;
        _plan = LyricGroupDrag.Plan.Empty;
        _originals.Clear();
        Track = null;
        IsActive = false;
        _threshold.Reset();
    }
}
