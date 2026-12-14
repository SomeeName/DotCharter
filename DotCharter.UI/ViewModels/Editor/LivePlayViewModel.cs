// LivePlayViewModel: the Live Play mode's root - its child view models, the run on/off switch, the analyzer lifetime and the one UI-thread apply of the worker's tick snapshot.

using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DotCharter.Presentation.Screens.Editor;
using DotCharter.Services.Audio.LivePlay;
using DotCharter.Services.Gameplay;
using DotCharter.Services.Editing.ChordShapes;

namespace DotCharter.UI.ViewModels.Editor;

/// <summary>
///     Live Play mode: listens to the raw (dry, pre-VST) guitar input while
///     the chart plays, detects what the player actually sounds and scores it
///     against the expected chart in real time — Rocksmith-style, with A/B
///     section looping, a speed ladder, dynamic difficulty, per-song progress
///     and latency auto-calibration.
///     <para>
///     The work is done by collaborators with one job each: the judging settings
///     (<see cref="Judging" />), the scoreboard (<see cref="Scoreboard" />), the practice
///     loop (<see cref="Loops" />), the detection monitor (<see cref="Monitor" />), the
///     meters (<see cref="Meters" />), the latency calibrator, the worker tick
///     (<see cref="LivePlayTickWorker" />) and the run's start and stop
///     (<see cref="LivePlayRun" />). This type switches the run on and off, owns the
///     analyzer's lifetime and applies the worker's snapshot on the UI thread.
///     </para>
///     <para>
///     THREADING CONTRACT. The session and all detection state are WORKER-CONFINED: the
///     worker tick runs under <c>_sessionGate</c>, and every UI-side operation that touches
///     session state (Start/Stop via <see cref="IsActive"/>, the loop commands, the resume
///     rewind, rock-meter arm/disarm, the first-note count-in, calibration arm/cancel)
///     takes the same gate. Worker → UI state flows ONLY through the coalesced snapshot
///     (<see cref="CoalescedUiChannel{T}"/>) plus two lock-free channels the render thread
///     drains directly (<see cref="FeedbackEvents"/>, <see cref="ResolvedThroughMs"/>).
///     Never set an observable property from the worker.
///     </para>
/// </summary>
public partial class LivePlayViewModel : ObservableObject, IRunJudgeTranspose, ILiveRun
{
    private readonly IAudioPlaybackService _audio;
    private readonly ProjectState _projectState;
    private readonly ILocalizationService _localization;

    /// <summary>Serializes the worker tick against the UI-side session
    /// operations. The worker holds it for the whole tick; UI-side holders are
    /// short. NEVER call <see cref="LivePlayDetectionPump.Stop"/> (a join)
    /// while holding it — teardown paths stop the pump outside the gate.</summary>
    private readonly object _sessionGate = new();
    private readonly LivePlaySessionService _session = new();
    private readonly LivePlayCompletion _completion = new();
    private readonly LiveLatencyCalibrator _calibrator;
    private readonly LivePlayTickWorker _worker;
    private readonly LivePlayRun _run;

    /// <summary>The dedicated detection worker (~33 ms cadence). Runs while an
    /// analyzer exists (session, detection monitor or calibration); stopped —
    /// with a join, so no tick survives it — by <see cref="TearDownAnalysis"/>.</summary>
    private readonly LivePlayDetectionPump _pump;

    /// <summary>Worker → UI marshaling: one coalesced snapshot per tick max.</summary>
    private readonly CoalescedUiChannel<LivePlayTickUiState> _uiChannel;

    internal TimeProvider CompletionClock { get => _completion.Clock; set => _completion.Clock = value; }

    /// <summary>The worker tick, for tests that drive one tick or one judgment directly.</summary>
    internal LivePlayTickWorker Worker => _worker;

    private bool _isActive;
    public bool IsActive
    {
        get => _isActive;
        set
        {
            if (_isActive == value) return;
            OnPropertyChanging(nameof(IsActive));
            _isActive = value;
            _worker.RunArmed = value;
            if (value) Start();
            else Stop();
            OnPropertyChanged(nameof(IsActive));
        }
    }

    [ObservableProperty] private string _statusHint = string.Empty;
    /// <summary>Bumped whenever per-section hit/miss tallies change so the
    /// section graph knows to repaint without observing each section.</summary>
    [ObservableProperty] private int _sectionsVersion;
    [ObservableProperty] private bool _showDetectionMonitor;

    /// <summary>"You've drifted flat — check your tuning." Empty while the
    /// verdict is Stable or there is not enough evidence yet. The watchdog is
    /// <see cref="LiveTuningDriftMonitor" />; its hint rides the tick snapshot.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTuningDrift))]
    private string _tuningDriftHint = "";

    public bool HasTuningDrift => TuningDriftHint.Length > 0;
    [ObservableProperty] private int _currentSpeedPercent = 100;
    [ObservableProperty] private string _calibrationStatus = string.Empty;
    [ObservableProperty] private bool _isCalibrating;

    /// <summary>True while an active session has produced nothing but pure
    /// digital silence for several seconds — virtually always an input-device
    /// problem (a SECOND app instance holding the exclusive ASIO input, wrong
    /// input channel, unplugged interface), never honest playing.</summary>
    [ObservableProperty] private bool _isInputSilent;

    /// <summary>True while the input-capture ring is skipping samples because
    /// the detection reader can't keep up with the audio thread — virtually
    /// always CPU starvation from concurrent stem stretching / stem separation.</summary>
    [ObservableProperty] private bool _isInputStarved;

    /// <summary>The run started its unseen phrases from the player's history: the strip
    /// says so and offers <see cref="StartLadderAtBottomCommand" />.</summary>
    [ObservableProperty] private bool _isStartingFromHistory;

    /// <summary>How far up each ladder the run started, 0–100 (%).</summary>
    [ObservableProperty] private int _historyStartPercent;

    /// <summary>
    /// Tuning-match transpose: the semitones the SONG is shifted to the player's
    ///     tuning for this run, so judging expects the chart's frets that much higher. Play
    ///     Mode sets it before a run and puts it back to 0 when the run unwinds; the editor's
    ///     own Live Play never sets it. Read once, at session start.
    /// </summary>
    public int TransposeSemitones
    {
        get => _transposeSemitones;
        set => SetProperty(ref _transposeSemitones, value);
    }

    private int _transposeSemitones;

    /// <summary>The judging switches the player sets, saved to the app config.</summary>
    public LivePlayJudgingSettings Judging { get; }

    /// <summary>Score, streak, accuracy, the last verdict and the profile's bests.</summary>
    public LivePlayScoreboard Scoreboard { get; }

    /// <summary>The A/B loop, the riff repeater and the resume rewind.</summary>
    public PracticeLoopController Loops { get; }

    // The run seam reads the run figures from the scoreboard and hands the resume rewind to the loops.
    double ILiveRun.AccuracyPercent => Scoreboard.AccuracyPercent;

    int ILiveRun.Streak => Scoreboard.Streak;

    long ILiveRun.Score => Scoreboard.Score;

    double? ILiveRun.BeginResumeRewind(double leadInMs) => Loops.BeginResumeRewind(leadInMs);

    /// <summary>The detection monitor's log and strip, and the missed sounds.</summary>
    public DetectionMonitorViewModel Monitor { get; }

    /// <summary>The performance-stake meters (rock meter, crowd meter, the run's
    /// fail mark). The run binds it to <c>_sessionGate</c>, so its
    /// arm/disarm/fail-mark door takes the gate itself.</summary>
    public LivePlayMetersViewModel Meters { get; }

    /// <summary>What a finished run leaves on disk besides its record — the take
    /// and the replay — and the <see cref="LivePlayRunArchive.TakeSaved" /> event.</summary>
    public LivePlayRunArchive RunArchive { get; }

    public IReadOnlyList<LivePlaySection> Sections => _session.Sections;

    /// <summary>Phrase spans for the structure strip's purple density bars.</summary>
    public IReadOnlyList<LivePlayPhrase> Phrases => _session.Phrases;

    /// <summary>Active A/B loop (null when not looping) — for the section strip overlay.</summary>
    public LivePlayLoop? CurrentLoop => _session.Loop;

    /// <summary>Judged sounds pending pickup by the 3D preview (render thread).</summary>
    public System.Collections.Concurrent.ConcurrentQueue<LivePlayFeedbackEvent> FeedbackEvents => _worker.FeedbackEvents;

    /// <summary>Chart time through which every sound is resolved (render thread).</summary>
    public double ResolvedThroughMs => _worker.ResolvedThroughMs;

    /// <summary>Raised when the practice suite wants a new playback speed —
    /// the shell routes it through the transport so the speed slider stays
    /// in sync with the engine.</summary>
    public event Action<double>? PlaybackSpeedChangeRequested;

    /// <summary>Raised after every session stop (recorded or not) with the
    /// full results-screen payload. Play Mode drives its results UI off this.</summary>
    public event Action<LivePlaySessionReport>? SessionCompleted;

    public LivePlayViewModel(IAudioPlaybackService audio, ProjectState projectState, IAppLogger logger,
        IConfigurationService configService, IPracticeProfileService profiles,
        LiveTuningDriftMonitor tuningDrift,
        LivePlayMetersViewModel meters,
        LivePlayRunArchive runArchive,
        ILocalizationService localization,
        IChordNamingPolicy chordNaming)
    {
        _audio = audio;
        _localization = localization;
        _projectState = projectState;
        Meters = meters;
        RunArchive = runArchive;
        Judging = new LivePlayJudgingSettings(configService, projectState);
        Scoreboard = new LivePlayScoreboard();
        Monitor = new DetectionMonitorViewModel(localization);
        _calibrator = new LiveLatencyCalibrator(audio, configService, logger);
        _worker = new LivePlayTickWorker(audio, projectState, localization, logger, _sessionGate, _session, _completion,
            _calibrator, meters, tuningDrift, () => _run!.PublishGameplayLevel());
        _run = new LivePlayRun(audio, projectState, logger, configService, profiles, chordNaming, _sessionGate, _session, _worker,
            _calibrator, meters, runArchive, RequestSpeed, Scoreboard.ApplyProfile);
        Loops = new PracticeLoopController(_sessionGate, _session, audio, projectState, localization,
            new PracticeLoopHooks(_worker.RearmCompletion, PublishStats, hint => StatusHint = hint));

        // A DEDICATED WORKER THREAD, not a dispatcher timer: any dispatcher timer shares the UI
        // thread, so sustained render/compositor load stretches its tick gaps
        // past the session's seek-jump threshold and judging rewinds itself
        // inert. The worker cannot be starved by rendering; the session's
        // stall-vs-seek evidence (SeekGeneration) still covers whatever
        // residual gap a saturated machine produces.
        _pump = new LivePlayDetectionPump(WorkerTick);
        _uiChannel = new CoalescedUiChannel<LivePlayTickUiState>(
            static action => Dispatcher.UIThread.Post(action),
            ApplyTickUiState,
            static (old, incoming) => LivePlayTickUiState.Merge(old, incoming, LivePlayTickWorker.DetectionLogCap));
    }

    partial void OnShowDetectionMonitorChanged(bool value)
    {
        _worker.MonitorVisible = value;
        if (value)
        {
            // Free-play monitoring needs only the analyzer, not a chart.
            if (!EnsureAnalyzer()) ShowDetectionMonitor = false;
            return;
        }

        Monitor.DetectionLog.Clear();
        if (!IsActive && !IsCalibrating) TearDownAnalysis();
    }

    /// <summary>The speed ladder's only writer: shows the new speed and routes
    /// it through the shell (or straight to the engine when nothing listens).</summary>
    private void RequestSpeed(double speed)
    {
        CurrentSpeedPercent = (int)Math.Round(speed * 100);
        var handler = PlaybackSpeedChangeRequested;
        if (handler != null) handler(speed);
        else _audio.PlaybackSpeed = speed;
    }

    /// <summary>Peak of the latest captured input window. Drives the pre-play
    /// signal meter so a dead input is obvious BEFORE a run.</summary>
    public float ReadInputPeak() => _worker.ReadInputPeak();

    /// <summary>Arms the pre-first-note count-in for this run. Empty disarms.
    /// Called by <c>PlayModeViewModel.BeginGameplay</c> with the pure
    /// <see cref="FirstNoteCountInPlan"/> schedule.</summary>
    public void ArmFirstNoteCountIn(FirstNoteCountInPlan.Click[] clicks) => _worker.ArmFirstNoteCountIn(clicks);

    public void RearmCompletion() => _worker.RearmCompletion();

    public void ArmSongEnd(double endMs) => _worker.ArmSongEnd(endMs);

    // ---- analyzer and run lifetime ----------------------------------------------

    /// <summary>Creates the analyzer and starts the detection worker if input
    /// is available; reports via <see cref="StatusHint"/> when it isn't.
    /// UI-thread only; takes the gate, so the worker observes the analyzer
    /// atomically with its creation.</summary>
    private bool EnsureAnalyzer()
    {
        lock (_sessionGate)
        {
            if (_worker.HasAnalyzer) return true;
            if (!_worker.TryAttachAnalyzer())
            {
                StatusHint = _localization["LivePlay_NoInput"];
                return false;
            }

            _pump.Start();
            return true;
        }
    }

    /// <summary>Stops the detection worker (JOINS it — never call with the
    /// gate held) and drops the analysis state. UI-thread only.</summary>
    private void TearDownAnalysis()
    {
        _pump.Stop(); // after this returns, no tick is running or will run
        _worker.DetachAnalyzer();
        if (IsInputStarved) IsInputStarved = false;
        // …and its sibling banner, or "another app holds your input" stays on
        // screen with no input being read at all.
        if (IsInputSilent) IsInputSilent = false;
    }

    private void Start()
    {
        bool started;
        lock (_sessionGate)
        {
            started = StartCore();
        }

        // Outside the gate on purpose: flipping IsActive reenters Stop(),
        // whose teardown path JOINS the worker — never while holding the gate.
        if (!started) IsActive = false;
    }

    /// <summary>Run start under the gate. Returns false when Live Play refused to
    /// start (no chart / no input) — the caller then clears <see cref="IsActive"/>.</summary>
    private bool StartCore()
    {
        var refusal = _run.Start(new LivePlayRunRequest(Judging.HitWindow, Judging.IsDynamicDifficultyOn,
            Judging.IsSpeedLadderEnabled, TransposeSemitones), EnsureAnalyzer);
        if (refusal == LivePlayRunRefusal.NoChart) StatusHint = _localization["LivePlay_NoChart"];
        if (refusal != LivePlayRunRefusal.None) return false;
        ShowRunStarted();
        return true;
    }

    /// <summary>The UI half of a run start: every readout back to a fresh run.</summary>
    private void ShowRunStarted()
    {
        HistoryStartPercent = _run.HistoryStartPercent;
        IsStartingFromHistory = _run.IsStartingFromHistory;
        TuningDriftHint = "";
        Monitor.MissedRecently.Clear();
        if (IsInputSilent) IsInputSilent = false;
        Loops.ResetForRunStart();
        StatusHint = string.Empty;
        Scoreboard.ClearFeedback();
        if (_session.Ladder == null) CurrentSpeedPercent = (int)Math.Round(_audio.PlaybackSpeed * 100);
        PublishStats();
        OnPropertyChanged(nameof(Sections));
        SectionsVersion = _session.SectionsVersion;
    }

    /// <summary>"Start at 0": this run's ladder starts over at the bottom.</summary>
    [RelayCommand]
    private void StartLadderAtBottom()
    {
        lock (_sessionGate)
        {
            if (!_run.StartLadderAtBottom()) return;
        }

        IsStartingFromHistory = false;
    }

    private void Stop()
    {
        LivePlaySessionReport? report;
        lock (_sessionGate)
        {
            report = StopCore();
        }

        FinishStop(report);
    }

    /// <summary>Run stop under the gate: the run's own stop, then the readouts.</summary>
    private LivePlaySessionReport? StopCore()
    {
        var report = _run.Stop();
        IsStartingFromHistory = false;
        Loops.ResetForRunStop();
        TuningDriftHint = "";
        return report;
    }

    private void FinishStop(LivePlaySessionReport? report)
    {
        // Publish and JOIN outside the gate: the worker may be waiting for it.
        if (report != null)
        {
            // Bound results publish on the UI thread, after the gated stop commit.
            if (Dispatcher.UIThread.CheckAccess()) SessionCompleted?.Invoke(report);
            else Dispatcher.UIThread.Post(() => SessionCompleted?.Invoke(report));
        }

        // The analyzer survives while the detection monitor still wants it.
        if (!ShowDetectionMonitor && !IsCalibrating) TearDownAnalysis();
    }

    /// <summary>Drains and settles judgments at audio EOF, then records the run.</summary>
    public void CompleteSong(double endMs)
    {
        var snapshot = (_worker.Epoch, Seek: _audio.SeekGeneration);
        LivePlaySessionReport? report;
        lock (_sessionGate)
        {
            if (_session.Loop != null || !_worker.CanApplyTransport(snapshot, endMs)) return;
            _worker.BeginSongCompletion(endMs);
            _worker.Tick();
            if (!_worker.CanApplyTransport(snapshot, endMs) || !_worker.CompletionSettled()) return;
            _worker.JudgeCompletion(endMs);
            report = StopCore();
            OnPropertyChanging(nameof(IsActive));
            _isActive = false; // Commit under the gate; notification and worker join stay outside.
            _worker.RunArmed = false;
        }

        FinishStop(report);
        OnPropertyChanged(nameof(IsActive));
    }

    /// <summary>UI-THREAD direct stats publish, for the UI-side session operations that
    /// change stats synchronously (Start, loop apply, resume rewind). The worker never
    /// calls this — it composes stats into the coalesced snapshot.</summary>
    private void PublishStats()
    {
        if (_session.Stats is not { } stats) return;
        Scoreboard.ApplyStats(stats);
        Meters.Publish(_projectState.CurrentTimeMs);
        // Outside a resume-rewind replay this horizon always trails the playhead,
        // so the renderer's dead-note predicate is false and no mode state is needed.
        _worker.PublishResolvedThrough(_session.Matcher?.ResolvedThroughMs ?? double.NegativeInfinity);
        if (SectionsVersion != _session.SectionsVersion) SectionsVersion = _session.SectionsVersion;
    }

    // ---- latency calibration --------------------------------------------------

    [RelayCommand]
    private void CalibrateLatency()
    {
        if (IsCalibrating)
        {
            lock (_sessionGate)
            {
                _calibrator.Cancel();
                IsCalibrating = false;
                CalibrationStatus = string.Empty;
            }

            // Outside the gate: TearDownAnalysis joins the worker.
            if (!IsActive && !ShowDetectionMonitor) TearDownAnalysis();
            return;
        }

        if (!EnsureAnalyzer()) return;
        lock (_sessionGate)
        {
            _calibrator.Start();
        }

        IsCalibrating = true;
        CalibrationStatus = _localization["LivePlay_Calibrating"];
    }

    /// <summary>UI-side calibration completion (posted from the worker):
    /// persists the measured offset, updates the status line and tears the
    /// analyzer down when nothing else needs it. A cancel that raced the
    /// completion wins — <see cref="IsCalibrating"/> is already false then.</summary>
    private void ApplyCalibrationOutcome(double? resultMs)
    {
        if (!IsCalibrating) return;

        if (resultMs is { } ms)
        {
            _calibrator.SaveMeasured(ms);
            CalibrationStatus = string.Format(_localization["LivePlay_CalibrateDone"], ms);
        }
        else
        {
            CalibrationStatus = _localization["LivePlay_CalibrateFailed"];
        }

        IsCalibrating = false;
        if (!IsActive && !ShowDetectionMonitor) TearDownAnalysis();
    }

    // ---- worker tick and its UI apply -------------------------------------------

    /// <summary>The worker thread's tick: session/detection work under the
    /// gate, then at most ONE coalesced snapshot posted to the UI thread.</summary>
    private void WorkerTick()
    {
        LivePlayTickUiState? ui;
        lock (_sessionGate)
        {
            ui = _worker.Tick();
        }

        if (ui != null && ui.HasContent) _uiChannel.Publish(ui);
    }

    /// <summary>Applies a worker snapshot on the UI thread, handing each part to its
    /// owner. Stale-epoch payloads (a Start/Stop landed after they were composed) are
    /// dropped — except the calibration outcome, which run boundaries don't invalidate.</summary>
    private void ApplyTickUiState(LivePlayTickUiState ui)
    {
        if (ui.CalibrationFinished) ApplyCalibrationOutcome(ui.CalibrationResultMs);
        if (ui.Epoch != _worker.Epoch) return;

        Scoreboard.Apply(ui);
        if (ui.HasStats && SectionsVersion != ui.SectionsVersion) SectionsVersion = ui.SectionsVersion;
        Meters.Apply(ui);
        if (ui.HasCountIn) Loops.CountInRemaining = ui.CountInRemaining;
        if (ui.InputSilent is { } silent && IsInputSilent != silent) IsInputSilent = silent;
        if (ui.InputStarved is { } starved && IsInputStarved != starved) IsInputStarved = starved;
        if (ui.TuningDriftHint is { } hint && TuningDriftHint != hint) TuningDriftHint = hint;
        if (ui.PassSummary is { } pass) Loops.PassSummary = pass;
        Monitor.Apply(ui, ShowDetectionMonitor, _projectState.ActiveArrangement);
        if (ui.SectionsChanged) OnPropertyChanged(nameof(Sections));
        if (ui.SpeedRequest is { } speed) RequestSpeed(speed);
    }
}
