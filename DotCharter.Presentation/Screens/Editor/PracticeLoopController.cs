// PracticeLoopController: where a Live Play run plays - the punch-in/out and riff-repeater loops, the resume rewind and the loop's count-in and pass readouts.

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DotCharter.Localization;
using DotCharter.Services.Audio.LivePlay;
using DotCharter.Services.State;
using DotCharter.Tone.Audio.Abstractions;

namespace DotCharter.Presentation.Screens.Editor;

/// <summary>What the loop controller asks of the run it serves: re-arm the song-end completion (takes the
/// gate), republish the stats and dead-note horizon, and show a status hint (empty clears it).</summary>
public sealed record PracticeLoopHooks(Action RearmCompletion, Action PublishStats, Action<string> ShowStatus);

/// <summary>
///     The practice loop of a Live Play run: punch-in arms a start, punch-out closes the loop
///     and starts its first pass, a click on the section strip loops that section, and a
///     resume rewinds by the lead-in. Every command takes the session gate, so it is
///     serialized against the worker tick. The bound readouts (loop label, count-in, pass
///     summary) live here; the worker's snapshot feeds the last two.
/// </summary>
public sealed partial class PracticeLoopController : ObservableObject
{
    private readonly object _gate;
    private readonly IPracticeLoopSession _session;
    private readonly IPlaybackTransport _transport;
    private readonly ProjectState _projectState;
    private readonly ILocalizationService _localization;
    private readonly PracticeLoopHooks _hooks;
    private double? _pendingLoopStartMs;

    [ObservableProperty] private bool _loopActive;
    [ObservableProperty] private string _loopLabel = string.Empty;
    [ObservableProperty] private bool _loopStartArmed;
    [ObservableProperty] private int _countInRemaining;
    [ObservableProperty] private string _passSummary = string.Empty;

    public PracticeLoopController(object gate, IPracticeLoopSession session, IPlaybackTransport transport,
        ProjectState projectState, ILocalizationService localization, PracticeLoopHooks hooks)
    {
        _gate = gate;
        _session = session;
        _transport = transport;
        _projectState = projectState;
        _localization = localization;
        _hooks = hooks;
    }

    /// <summary>True while the loop pre-roll count-in is running (HUD badge).</summary>
    public bool IsCountingIn => CountInRemaining > 0;

    partial void OnCountInRemainingChanged(int value) => OnPropertyChanged(nameof(IsCountingIn));

    /// <summary>A run started: no loop, no pass yet.</summary>
    public void ResetForRunStart()
    {
        _pendingLoopStartMs = null;
        LoopActive = false;
        LoopStartArmed = false;
        LoopLabel = string.Empty;
        PassSummary = string.Empty;
        CountInRemaining = 0;
    }

    /// <summary>A run stopped: the loop ends with it.</summary>
    public void ResetForRunStop()
    {
        LoopActive = false;
        LoopStartArmed = false;
        CountInRemaining = 0;
    }

    /// <summary>Rocksmith-style resume: rewinds by <paramref name="leadInMs"/> as the session's own seek, so the
    /// replayed stretch is never judged twice and renders dimmed. Null when nothing was rewound.</summary>
    public double? BeginResumeRewind(double leadInMs)
    {
        lock (_gate) // serialized against the worker tick
        {
            if (!_session.IsActive) return null;
            if (_session.BeginResumeRewind(_projectState.CurrentTimeMs, leadInMs) is not { } target) return null;

            _transport.SeekTo(target);
            // No CQT bookkeeping: it is indexed on the raw capture-stream axis, which a
            // transport seek does not disturb, and its chart anchor is re-taken from the
            // playhead on the next playing tick.
            _hooks.PublishStats(); // republishes the dead-note horizon for the highway
            return target;
        }
    }

    /// <summary>Punch-in: arms the loop start at the current playhead.</summary>
    [RelayCommand]
    private void SetLoopStart()
    {
        lock (_gate)
        {
            if (!_session.IsActive) return;
            _pendingLoopStartMs = _projectState.CurrentTimeMs;
            LoopStartArmed = true;
            _hooks.ShowStatus(_localization["LivePlay_LoopArmed"]);
        }
    }

    /// <summary>Punch-out: closes the loop at the current playhead and starts
    /// the first pass (with count-in).</summary>
    [RelayCommand]
    private void SetLoopEnd()
    {
        lock (_gate)
        {
            if (!_session.IsActive || _pendingLoopStartMs is not { } start) return;
            ApplyLoop(_session.SetLoop(start, _projectState.CurrentTimeMs));
        }
    }

    [RelayCommand]
    private void ClearLoop()
    {
        lock (_gate)
        {
            _session.ClearLoop();
            if (_transport.IsPlaying) _hooks.RearmCompletion();
            _pendingLoopStartMs = null;
            LoopActive = false;
            LoopStartArmed = false;
            LoopLabel = string.Empty;
            CountInRemaining = 0;
            _hooks.ShowStatus(string.Empty);
        }
    }

    /// <summary>Riff-repeater pick: loops the chart section at the given time
    /// (wired to clicks on the section strip).</summary>
    public void LoopSectionAt(double timeMs)
    {
        lock (_gate)
        {
            if (!_session.IsActive) return;
            var section = _session.SectionAt(timeMs);
            if (section == null) return;
            ApplyLoop(_session.SetLoop(section));
        }
    }

    private void ApplyLoop(double? seekTarget)
    {
        if (seekTarget is not { } target || _session.Loop is not { } loop) return;
        _pendingLoopStartMs = null;
        LoopStartArmed = false;
        LoopActive = true;
        LoopLabel = $"{LiveMonitorText.TimeLabel(loop.StartMs)} - {LiveMonitorText.TimeLabel(loop.EndMs)}";
        _hooks.ShowStatus(string.Empty);
        _transport.SeekTo(target);
        _hooks.RearmCompletion();
        if (!_transport.IsPlaying) _transport.Play();
        _hooks.PublishStats();
    }
}
