// Starting a Play Mode run: the 3-2-1 countdown, arming the transport, judging and meters, the count-in clicks and the end-of-song watch.

using CommunityToolkit.Mvvm.ComponentModel;
using DotCharter.Core.Charts;
using DotCharter.Core.Graphics;
using DotCharter.Localization;
using DotCharter.Services.Audio.Coordination;
using DotCharter.Services.Gameplay;
using DotCharter.Services.Infrastructure.Configuration;
using DotCharter.Services.State;
using DotCharter.Tone.Audio.Abstractions;
using DotCharter.Tone.Infrastructure.Configuration;
using DotCharter.Tone.Logging;

namespace DotCharter.Presentation.Screens.PlayMode;

/// <summary>The services a run reads. <c>SchedulePeriodic</c> is the UI dispatcher's timer seam.</summary>
public sealed record RunServices(
    ProjectState ProjectState,
    IConfigurationService Config,
    ILocalizationService Localization,
    IAppLogger Logger,
    IPlaybackTransport Audio,
    RsTonePlaybackCoordinator? ToneCoordinator,
    Func<TimeSpan, Action, IDisposable> SchedulePeriodic);

/// <summary>The run's seams to the shell, the transport and the judging session. Null transport or session: a headless host.</summary>
public sealed record RunSeams(IRunShell Shell, IRunPlayback? Transport, ILiveRun? Live, IRunMeters? Meters);

/// <summary>What the run start reads from the screens around it.</summary>
public sealed record RunStartHooks(
    Func<RunAudioSettings> AudioSettings,
    Action ResetListenBack,
    Action<string> ShowRefusal,
    Action ToneRunSkipped,
    Func<string> DescribeRun,
    Func<string> DescribeTones);

public sealed partial class RunStarter : ObservableObject
{
    private static readonly TimeSpan CountdownStep = TimeSpan.FromSeconds(1);

    // The tick is a few property reads.
    private static readonly TimeSpan EndWatchStep = TimeSpan.FromMilliseconds(125);

    private readonly RunServices _services;
    private readonly RunSeams _seams;
    private readonly PlayModeNavigator _navigator;
    private readonly RunSideEffects _sideEffects;
    private readonly RunStartHooks _hooks;
    private IDisposable? _countdownTimer;
    private IDisposable? _endWatchTimer;

    /// <summary>Never disposed: an abandoned count-in may still wait in a <c>Task.Delay</c> on its token.</summary>
    private CancellationTokenSource? _countInCts;

    /// <summary>Retry-from-section's start, consumed once by <see cref="BeginGameplay" />. Only
    /// <see cref="BeginCountdown" /> sets it, so a stale target never leaks into a later run.</summary>
    private double? _pendingRunStartOverrideMs;

    [ObservableProperty] private int _countdownValue;
    [ObservableProperty] private string _countdownLabel = "";

    public RunStarter(RunServices services, RunSeams seams, PlayModeNavigator navigator, RunSideEffects sideEffects, RunStartHooks hooks)
    {
        _services = services;
        _seams = seams;
        _navigator = navigator;
        _sideEffects = sideEffects;
        _hooks = hooks;
    }

    public IReadOnlyList<CountInPip> CountdownPips => CountInPip.Build(CountdownValue);

    public bool IsEndWatchRunning => _endWatchTimer != null;

    /// <summary>True while a run chain's side effects are applied.</summary>
    public bool IsRunApplied => _sideEffects.IsApplied;

    partial void OnCountdownValueChanged(int value) => OnPropertyChanged(nameof(CountdownPips));

    /// <summary>Every countdown states its start target (default: the chart start).</summary>
    public void BeginCountdown(double? runStartOverrideMs = null)
    {
        _pendingRunStartOverrideMs = runStartOverrideMs;
        CountdownValue = 3;
        CountdownLabel = "3";
        _navigator.CurrentScreen = PlayModeScreen.Countdown;
        _countdownTimer?.Dispose();
        _countdownTimer = _services.SchedulePeriodic(CountdownStep, CountdownTick);
    }

    /// <summary>Stops the countdown before its next tick can start a run behind another screen.</summary>
    public void StopCountdown()
    {
        _countdownTimer?.Dispose();
        _countdownTimer = null;
        _pendingRunStartOverrideMs = null;
    }

    internal void CountdownTick()
    {
        CountdownValue--;
        if (CountdownValue > 0)
        {
            CountdownLabel = CountdownValue.ToString();
            return;
        }

        _countdownTimer?.Dispose();
        _countdownTimer = null;
        CountdownLabel = _services.Localization["PlayMode_Countdown_Go"];
        BeginGameplay();
    }

    /// <summary>Ends the run chain: the end watch, a count-in still ticking, and every side effect.</summary>
    public void EndRun()
    {
        StopEndWatch();
        CancelCountIn();
        _sideEffects.Restore();
    }

    public void StartEndWatch() => _endWatchTimer ??= _services.SchedulePeriodic(EndWatchStep, EndWatchTick);

    public void StopEndWatch()
    {
        _endWatchTimer?.Dispose();
        _endWatchTimer = null;
    }

    public void CancelCountIn()
    {
        var cts = _countInCts;
        _countInCts = null;
        cts?.Cancel();
    }

    internal void BeginGameplay()
    {
        if (_seams.Live is not { } live || _seams.Transport is not { } transport) return;

        _hooks.ResetListenBack();
        var state = _services.ProjectState;
        // Full difficulty: the highway shows the level the matcher judges.
        if (ChartLevels.Hardest(state.ActiveArrangement) is { } level)
            state.ActiveLevel = level;

        // RunSideEffects snapshots once per run chain; EndRun is the one place they are undone.
        _sideEffects.Apply(_hooks.AudioSettings());
        BeginToneRun();

        var runStartMs = ResolveRunStartMs();
        transport.SeekTo(runStartMs);
        // SeekTo does not write CurrentTimeMs, and the matcher syncs to it when the session starts.
        state.CurrentTimeMs = runStartMs;

        _navigator.CurrentScreen = PlayModeScreen.Playing;
        _seams.Shell.ShowEditorSurface();

        live.IsActive = true;
        if (!live.IsActive)
        {
            // Refused (no input, no chart): back to Get Ready, which diagnoses it with the setup still held.
            _seams.Shell.ShowPlayModeSurface();
            _navigator.CurrentScreen = PlayModeScreen.TuningCheck;
            _hooks.ShowRefusal(live.StatusHint);
            return;
        }

        var config = _services.Config.LoadAppConfig();
        ArmMeters(config.GameplayRockMeterEnabled);
        var countInBeats = CountInPlan.Sanitize(config.GameplayCountInBeats);
        ArmFirstNoteCountIn(live, transport, countInBeats, runStartMs);

        // A per-run token: the screen enum is global, so an abandoned count-in would see the next run's Playing.
        _countInCts?.Cancel();
        var countIn = _countInCts = new CancellationTokenSource();
        if (countInBeats > 0)
            _ = RunCountInThenStartAsync(countInBeats, runStartMs, countIn.Token);
        else
            StartGameplayTransport();
    }

    // The coordinator reads the per-song tone preference itself; a skip is cheap and logged.
    private void BeginToneRun()
    {
        var coordinator = _services.ToneCoordinator;
        var driving = coordinator?.BeginRun() ?? false;
        if (!driving) _hooks.ToneRunSkipped();
        _services.Logger.Info(AppLogCategory.Audio,
            $"Play Mode: tone coordinator BeginRun → driving={driving} ({_hooks.DescribeTones()}, " +
            $"prepareInFlight={coordinator?.IsPrepareInFlight == true}).");
    }

    /// <summary>
    ///     Just before the first thing on the highway, not at 0: an authored chart's grid starts after its baked
    ///     leading silence, and seeking to 0 left a frozen-looking highway for seconds. The lead-in covers the visible
    ///     horizon the player's scroll speed sets. Retry-from-section starts at its section, never earlier.
    /// </summary>
    private double ResolveRunStartMs()
    {
        var state = _services.ProjectState;
        var grid = state.Beats;
        var leadInMs = GameplayStartPlan.LeadInForHorizon(
            HighwaySpeedPolicy.HorizonMs((float)state.HighwayScrollSpeed, (float)state.HighwayDrawDistanceZ));
        var runStartMs = GameplayStartPlan.ResolveStartMs(grid is { Count: > 0 } ? grid[0].Time : null, leadInMs);
        if (_pendingRunStartOverrideMs is not { } overrideStartMs) return runStartMs;

        _pendingRunStartOverrideMs = null;
        return Math.Max(runStartMs, GameplayStartPlan.ResolveStartMs(overrideStartMs, leadInMs));
    }

    // The rock meter is opt-in; the crowd meter is cosmetic, so every run arms it.
    private void ArmMeters(bool rockMeter)
    {
        if (_seams.Meters is not { } meters) return;
        if (rockMeter) meters.ArmRockMeter();
        else meters.DisarmRockMeter();
        meters.ArmCrowdMeter();
    }

    // On a long noteless intro, click the beats just before the first note too.
    private void ArmFirstNoteCountIn(ILiveRun live, IRunPlayback transport, int countInBeats, double runStartMs)
    {
        if (countInBeats <= 0)
        {
            live.ArmFirstNoteCountIn([]);
            return;
        }

        var state = _services.ProjectState;
        var grid = state.Beats;
        var beatTimes = new double[grid.Count];
        for (var i = 0; i < grid.Count; i++) beatTimes[i] = grid[i].Time;
        // Meter from the beat the run starts at: a parked-at-zero first beat is a one-beat "measure".
        var (_, beatsPerMeasure) = CountInPlan.ResolveGridTempo(grid, runStartMs, transport.Bpm);
        live.ArmFirstNoteCountIn(
            FirstNoteCountInPlan.FirstExpectedSoundMs(state.ActiveLevel, grid) is { } firstNoteMs
                ? FirstNoteCountInPlan.Build(beatTimes, firstNoteMs, runStartMs, countInBeats, beatsPerMeasure)
                : []);
    }

    internal void StartGameplayTransport()
    {
        if (_seams.Transport is not { } transport) return;
        transport.PlayCommand.Execute(null);
        StartEndWatch();
        _services.Logger.Info(AppLogCategory.Application, $"Play Mode gameplay started. {_hooks.DescribeRun()}.");
    }

    /// <summary>
    ///     The count-in clicks at the grid's tempo at the run start (never raw <c>grid[0].Bpm</c>, which a parked
    ///     first beat makes absurd), then the transport. Bails when its run ended or the player paused.
    /// </summary>
    private async Task RunCountInThenStartAsync(int beats, double runStartMs, CancellationToken token)
    {
        if (_seams.Transport is not { } transport) return;

        var (bpm, beatsPerMeasure) = CountInPlan.ResolveGridTempo(_services.ProjectState.Beats, runStartMs, transport.Bpm);
        var speed = transport.PlaybackSpeed;
        try
        {
            foreach (var click in CountInPlan.Build(beats, beatsPerMeasure, bpm, speed))
            {
                if (click.DelayBeforeMs > 0.5)
                    await Task.Delay((int)Math.Round(click.DelayBeforeMs), token);
                if (!StillCounting(token)) return;
                transport.PlayMetronomeClick(click.Accent);
            }

            // One more beat leads the song's downbeat in.
            await Task.Delay((int)Math.Round(CountInPlan.MsPerClick(bpm, speed)), token);
            if (StillCounting(token)) StartGameplayTransport();
        }
        catch (OperationCanceledException)
        {
            // Its run ended: whatever is on screen is another run's.
        }
    }

    private bool StillCounting(CancellationToken token) =>
        !token.IsCancellationRequested && _navigator.CurrentScreen == PlayModeScreen.Playing;

    internal void EndWatchTick()
    {
        if (_navigator.CurrentScreen != PlayModeScreen.Playing)
        {
            StopEndWatch();
            return;
        }

        var state = _services.ProjectState;
        var total = state.TotalAudioLengthMs;
        if (total <= 0) return;
        if (state.CurrentTimeMs < total && _services.Audio.CurrentTimeMs < total) return;

        // The song ran out: SessionCompleted drives the results.
        _seams.Live!.CompleteSong(total);
        if (_seams.Live.IsActive) return;
        StopEndWatch();
        _seams.Transport!.StopCommand.Execute(null);
    }
}
