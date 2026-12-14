// A Play Mode run once started: pause, resume, Riff Repeater, restart, abort, the rock-meter fail-out, the results, the exits and Esc.

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DotCharter.Services.Audio.LivePlay;
using DotCharter.Tone.Infrastructure.Configuration;

namespace DotCharter.Presentation.Screens.PlayMode;

/// <summary>What the run's exits read from the screens around it.</summary>
public sealed record RunControlHooks(
    Func<bool> HasRunSong,
    Func<bool> HasPickedSong,
    Action RefreshSongStats,
    Action<LivePlaySessionReport> ShowResults,
    Func<Task> StopListenBack);

/// <summary>
///     Every way off a run unwinds it through <see cref="RunStarter.EndRun" />: the results screen, a countdown inside
///     a run chain (Retry, Restart, retry-from-section) and a pause menu that lost its session all still carry the
///     run's speed, scroll speed, pitch shift, backing mutes and in-game rig.
/// </summary>
public sealed partial class RunController : ObservableObject
{
    private readonly RunServices _services;
    private readonly RunSeams _seams;
    private readonly RunStarter _starter;
    private readonly PlayModeNavigator _navigator;
    private readonly IReadOnlyList<IPlayModeOverlay> _overlays;
    private readonly RunControlHooks _hooks;
    private LivePlaySessionReport? _lastReport;

    /// <summary>The retry target of a failed run; null on sectionless charts (a full restart).</summary>
    private double? _failedSectionStartMs;

    /// <summary>The pause header's figures, re-taken on every pause.</summary>
    [ObservableProperty] private PausedRunFacts _pausedRun = PausedRunFacts.Empty;

    public RunController(RunServices services, RunSeams seams, RunStarter starter, PlayModeNavigator navigator,
        IReadOnlyList<IPlayModeOverlay> overlays, RunControlHooks hooks)
    {
        _services = services;
        _seams = seams;
        _starter = starter;
        _navigator = navigator;
        _overlays = overlays;
        _hooks = hooks;
        _seams.Transport?.PlaybackStarted += OnPlaybackStarted;
        _seams.Live?.SessionCompleted += OnSessionCompleted;
        _seams.Meters?.RockMeterFailed += OnRockMeterFailed;
    }

    private PlayModeScreen Screen
    {
        get => _navigator.CurrentScreen;
        set => _navigator.CurrentScreen = value;
    }

    private bool IsLive => _seams.Live is { IsActive: true };

    /// <summary>Releases the old run before the shell presents a newly opened project.</summary>
    public void EndForProjectOpen()
    {
        _starter.StopCountdown();
        AbortRun(PlayModeScreen.SongSelect);
    }

    /// <summary>Esc during gameplay: pause over a frozen frame of the highway.</summary>
    public void PauseGameplay()
    {
        if (Screen != PlayModeScreen.Playing) return;
        _seams.Live?.ArmSongEnd(0);
        _seams.Transport?.PauseCommand.Execute(null);
        _seams.Shell.ClearBackdrop();
        _seams.Shell.FreezeBackdrop();
        // After the transport stops, so the clock matches the frozen frame.
        CapturePausedRun();
        Screen = PlayModeScreen.Paused;
        _seams.Shell.ShowPauseSurface();
    }

    // The transport started under a paused run (a play key, not the menu): the run resumes.
    private void OnPlaybackStarted()
    {
        if (!_starter.IsRunApplied || !IsLive) return;
        _seams.Live!.RearmCompletion();
        if (Screen != PlayModeScreen.Paused) return;
        _seams.Shell.ClearBackdrop();
        Screen = PlayModeScreen.Playing;
        _seams.Shell.ShowEditorSurface();
        _starter.StartEndWatch();
    }

    [RelayCommand]
    private void ResumeGameplay()
    {
        _seams.Shell.ClearBackdrop();
        if (!IsLive)
        {
            LeaveToSongSelect();
            return;
        }

        Screen = PlayModeScreen.Playing;
        _seams.Shell.ShowEditorSurface();
        // Back up a lead-in; replayed notes are dimmed and can neither score nor miss again.
        _seams.Live!.BeginResumeRewind(_services.Config.LoadAppConfig().GameplayResumeRewindMs);
        _seams.Transport?.PlayCommand.Execute(null);
        _starter.StartEndWatch();
    }

    /// <summary>Back to the paused highway with the loop strip; a drill has no rock or crowd meter.</summary>
    [RelayCommand]
    private void OpenRiffRepeater()
    {
        _seams.Shell.ClearBackdrop();
        if (!IsLive)
        {
            LeaveToSongSelect();
            return;
        }

        _seams.Meters?.DisarmRockMeter();
        _seams.Meters?.DisarmCrowdMeter();
        _seams.Shell.OpenRiffRepeater();
        Screen = PlayModeScreen.Playing;
        _seams.Shell.ShowEditorSurface();
        _starter.StartEndWatch();
    }

    // No session to go back to: this is an exit, and an exit unwinds the run.
    private void LeaveToSongSelect()
    {
        _starter.EndRun();
        Screen = PlayModeScreen.SongSelect;
        _seams.Shell.ShowPlayModeSurface();
    }

    /// <summary>The screen is Paused, so the session's stop shows no results before the countdown.</summary>
    [RelayCommand]
    private void RestartRun()
    {
        _seams.Shell.ClearBackdrop();
        _seams.Live?.IsActive = false;
        _seams.Transport?.StopCommand.Execute(null);
        _starter.BeginCountdown();
    }

    /// <summary>Abandons the run without results: the screen moves off Playing first, so no results flash.</summary>
    private void AbortRun(PlayModeScreen target)
    {
        _seams.Shell.ClearBackdrop();
        Screen = target;
        if (IsLive) _seams.Live!.IsActive = false;
        _seams.Transport?.StopCommand.Execute(null);
        _starter.EndRun();
        _seams.Shell.ShowPlayModeSurface();
        if (target == PlayModeScreen.SongSelect) _hooks.RefreshSongStats();
    }

    [RelayCommand]
    private void AbortToSongSelect() => AbortRun(PlayModeScreen.SongSelect);

    [RelayCommand]
    private void AbortToHome()
    {
        AbortRun(PlayModeScreen.SongSelect);
        _seams.Shell.GoHome();
    }

    /// <summary>The pause menu's End: straight to the results, or out when the session is already gone.</summary>
    [RelayCommand]
    private void EndRunFromPause()
    {
        _seams.Shell.ClearBackdrop();
        if (IsLive)
        {
            Screen = PlayModeScreen.Playing; // lets OnSessionCompleted accept the stop
            _seams.Live!.IsActive = false;
            _seams.Transport?.StopCommand.Execute(null);
            return;
        }

        _seams.Transport?.StopCommand.Execute(null);
        LeaveToSongSelect();
    }

    /// <summary>
    ///     The rock meter hit zero: end like an abort, screen first, and show the fail overlay over a frozen frame.
    ///     The session still records, marked failed.
    /// </summary>
    private void OnRockMeterFailed()
    {
        if (Screen != PlayModeScreen.Playing || !IsLive) return;

        _starter.StopEndWatch();
        _seams.Shell.ClearBackdrop();
        _seams.Shell.FreezeBackdrop();
        var live = _seams.Live!;
        var diedAtMs = _services.ProjectState.CurrentTimeMs;
        _failedSectionStartMs = live.Sections.FirstOrDefault(s => diedAtMs >= s.StartMs && diedAtMs < s.EndMs)?.StartMs;

        Screen = PlayModeScreen.Failed;
        _seams.Meters?.MarkRunFailed(); // before the stop: the record carries the mark
        live.IsActive = false;
        _seams.Transport?.StopCommand.Execute(null);
        _starter.EndRun();
        _seams.Shell.ShowPauseSurface();
        _services.Logger.Info(AppLogCategory.Application,
            $"Play Mode run failed out at {diedAtMs:0} ms (retry section start: " +
            $"{(_failedSectionStartMs is { } s ? s.ToString("0") : "none")}).");
    }

    /// <summary>A new run through the ordinary countdown, seeked to the failed section.</summary>
    [RelayCommand]
    private void RetryFromFailedSection()
    {
        if (!_hooks.HasRunSong()) return;
        _seams.Shell.ClearBackdrop();
        _starter.BeginCountdown(_failedSectionStartMs);
    }

    private void CapturePausedRun()
    {
        if (_seams.Live is not { IsActive: true } live)
        {
            PausedRun = PausedRunFacts.Empty;
            return;
        }

        var state = _services.ProjectState;
        PausedRun = PausedRunFacts.Capture(live.AccuracyPercent, live.Streak, live.Score,
            live.Sections.Select(s => (s.Name, s.StartMs, s.EndMs)), state.CurrentTimeMs, state.TotalAudioLengthMs);
    }

    /// <summary>Esc on a count-in: stop its timer first, unwind the run chain, back to the pre-play screen.</summary>
    private void CancelCountdown()
    {
        if (Screen != PlayModeScreen.Countdown) return;
        _starter.StopCountdown();
        _starter.EndRun();
        Screen = _hooks.HasPickedSong() ? PlayModeScreen.TuningCheck : PlayModeScreen.SongSelect;
    }

    /// <summary>Only a session this flow started; editor practice sessions end here too.</summary>
    internal void OnSessionCompleted(LivePlaySessionReport report)
    {
        if (Screen != PlayModeScreen.Playing) return;

        _starter.StopEndWatch();
        // A song end does not go through EndRun: restore the manual rig and kill the count-in here.
        _services.ToneCoordinator?.EndRun();
        _starter.CancelCountIn();
        _lastReport = report;
        _hooks.ShowResults(report);
        Screen = PlayModeScreen.Results;
        _seams.Shell.ShowPlayModeSurface();
    }

    [RelayCommand]
    private void Retry()
    {
        if (_hooks.HasRunSong()) _starter.BeginCountdown();
    }

    [RelayCommand]
    private void BackToSongSelect()
    {
        _seams.Transport?.StopCommand.Execute(null);
        _starter.EndRun();
        Screen = PlayModeScreen.SongSelect;
        _hooks.RefreshSongStats();
    }

    /// <summary>Into the editor at the last run's worst section, or the start when everything was clean.</summary>
    [RelayCommand]
    private Task OpenInEditor() => OpenInEditorAtAsync(_lastReport?.WorstSection?.StartMs ?? 0);

    /// <summary>Every editor bridge unwinds the run first, or its scroll speed and pitch shift read as settings.</summary>
    public async Task OpenInEditorAtAsync(double startMs)
    {
        await _hooks.StopListenBack();
        _starter.EndRun();
        _seams.Transport?.SeekTo(startMs);
        _seams.Shell.ExitToEditor();
    }

    /// <summary>Start's button and its Enter key: on to Home.</summary>
    [RelayCommand]
    private void EnterHome() => _seams.Shell.GoHome();

    [RelayCommand]
    private void Back() => NavigateBack();

    /// <summary>One level back (Esc). False on the Start screen: the caller decides what Esc means there.</summary>
    public bool NavigateBack()
    {
        switch (Screen)
        {
            case PlayModeScreen.SongSelect:
                _seams.Shell.GoHome();
                return true;
            case PlayModeScreen.TuningCheck:
                _starter.EndRun();
                Screen = PlayModeScreen.SongSelect;
                return true;
            case PlayModeScreen.Countdown:
                _starter.StopCountdown();
                _starter.EndRun();
                Screen = PlayModeScreen.SongSelect;
                // Restart-from-pause counts down with the chrome hidden.
                _seams.Shell.ShowPlayModeSurface();
                return true;
            case PlayModeScreen.Results:
                BackToSongSelect();
                return true;
            case PlayModeScreen.Paused:
                ResumeGameplay();
                return true;
            case PlayModeScreen.Failed:
                AbortRun(PlayModeScreen.SongSelect);
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    ///     Closes the topmost open overlay before Esc falls through to pause or back. The launch panels come first:
    ///     Esc on Start quits, and their name fields are inside them. A count-in is the last layer.
    /// </summary>
    public bool TryCloseOverlay()
    {
        foreach (var overlay in _overlays)
        {
            if (overlay.TryClose()) return true;
        }

        if (Screen != PlayModeScreen.Countdown) return false;
        CancelCountdown();
        return true;
    }

    /// <summary>True when no overlay over Get Ready is open (its keys stand down otherwise).</summary>
    public bool NoOverlayOpen() => !_overlays.Any(o => o.IsOpen);
}
