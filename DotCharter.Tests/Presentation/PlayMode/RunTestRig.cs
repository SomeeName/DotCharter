using CommunityToolkit.Mvvm.Input;
using DotCharter.Presentation.Screens.PlayMode;
using DotCharter.Services.Audio.LivePlay;
using DotCharter.Services.Gameplay;

namespace DotCharter.Tests.Presentation.PlayMode;

/// <summary>
///     A <see cref="RunStarter" /> and <see cref="RunController" /> over recording fakes: no play-mode view model, no
///     dispatcher. Timers are handed to <see cref="Timers" /> and fired by hand; every call lands in <see cref="Log" />.
/// </summary>
internal sealed class RunTestRig
{
    public RunTestRig(params IPlayModeOverlay[] overlays)
    {
        Navigator = new PlayModeNavigator(FakeLocalization.English(), () => "Song A");
        Shell = new FakeShell(Log);
        Transport = new FakePlayback(Log);
        Live = new FakeLive(Log);
        Meters = new FakeMeters(Log);
        Config.AppConfig.GameplayCountInBeats = 0;
        var services = new RunServices(State, Config, FakeLocalization.English(), new FakeAppLogger(), Audio, null, Schedule);
        var seams = new RunSeams(Shell, Transport, Live, Meters);
        var sideEffects = new RunSideEffects(Transport, Live, new FakeMutes(), State, () => Log.Add("tone run ended"));
        Starter = new RunStarter(services, seams, Navigator, sideEffects, new RunStartHooks(
            () => new RunAudioSettings(new RunPitch(0, 0), 0.8, 1.0, false, false, false, null), () => Log.Add("listen-back reset"),
            hint => Log.Add($"refused: {hint}"), () => Log.Add("tone run skipped"), () => "run", () => "tones"));
        Run = new RunController(services, seams, Starter, Navigator, overlays, new RunControlHooks(
            () => HasSong, () => HasSong, () => Log.Add("stats refreshed"), r => Log.Add($"results {r.SongKey}"),
            () => Task.CompletedTask));
    }

    public List<string> Log { get; } = [];

    public Dictionary<TimeSpan, FakeTimer> Timers { get; } = [];

    public ProjectState State { get; } = new();

    public FakeConfigurationService Config { get; } = new();

    public FakeAudioPlaybackService Audio { get; } = new();

    public PlayModeNavigator Navigator { get; }

    public FakeShell Shell { get; }

    public FakePlayback Transport { get; }

    public FakeLive Live { get; }

    public FakeMeters Meters { get; }

    public RunStarter Starter { get; }

    public RunController Run { get; }

    public bool HasSong { get; set; } = true;

    public static readonly TimeSpan CountdownStep = TimeSpan.FromSeconds(1);

    public static readonly TimeSpan EndWatchStep = TimeSpan.FromMilliseconds(125);

    public bool IsRunning(TimeSpan period) => Timers.TryGetValue(period, out var t) && !t.Stopped;

    /// <summary>Runs the countdown to its end, which starts the run.</summary>
    public void CountDown()
    {
        for (var i = 0; i < 3; i++) Timers[CountdownStep].Tick();
    }

    /// <summary>Countdown and start: the run is live on the Playing screen.</summary>
    public void StartRun()
    {
        Starter.BeginCountdown();
        CountDown();
        Log.Clear();
    }

    private IDisposable Schedule(TimeSpan period, Action tick) => Timers[period] = new FakeTimer(tick);

    internal sealed class FakeTimer(Action tick) : IDisposable
    {
        public bool Stopped { get; private set; }

        public void Tick() => tick();

        public void Dispose() => Stopped = true;
    }

    internal sealed class FakeShell(List<string> log) : IRunShell
    {
        public void ShowEditorSurface() => log.Add("editor surface");

        public void ShowPlayModeSurface() => log.Add("play surface");

        public void ShowPauseSurface() => log.Add("pause surface");

        public void GoHome() => log.Add("home");

        public void ExitToEditor() => log.Add("exit to editor");

        public void OpenRiffRepeater() => log.Add("riff repeater");

        public void FreezeBackdrop() => log.Add("freeze");

        public void ClearBackdrop() => log.Add("clear backdrop");
    }

    internal sealed class FakePlayback(List<string> log) : IRunPlayback, IRunTransport
    {
        public double Bpm => 120;

        public double PlaybackSpeed { get; set; } = 1.0;

        public int InputPitchShiftSemis { get; set; }

        public double PitchShift { get; set; }

        public bool GameplayMetronomeActive { get; set; }

        public bool GameplayClapsActive { get; set; }

        public event Action? PlaybackStarted;

        public void SeekTo(double timeMs) => log.Add($"seek {timeMs:0}");

        public IRelayCommand PlayCommand => new RelayCommand(() =>
        {
            log.Add("play");
            PlaybackStarted?.Invoke();
        });

        public IRelayCommand PauseCommand => new RelayCommand(() => log.Add("pause"));

        public IRelayCommand StopCommand => new RelayCommand(() => log.Add("stop"));

        public void PlayMetronomeClick(bool accent) => log.Add("click");
    }

    internal sealed class FakeLive(List<string> log) : ILiveRun, IRunJudgeTranspose
    {
        private bool _isActive;

        public bool RefusesToStart { get; set; }

        public bool IsActive
        {
            get => _isActive;
            set
            {
                _isActive = value && !RefusesToStart;
                log.Add(_isActive ? "live on" : "live off");
            }
        }

        public string StatusHint => "no input";

        public double AccuracyPercent => 90;

        public int Streak => 4;

        public long Score => 1200;

        public List<LivePlaySection> SectionList { get; } = [];

        public IReadOnlyList<LivePlaySection> Sections => SectionList;

        public int TransposeSemitones { get; set; }

        public event Action<LivePlaySessionReport>? SessionCompleted;

        public void Complete(LivePlaySessionReport report) => SessionCompleted?.Invoke(report);

        public void ArmFirstNoteCountIn(FirstNoteCountInPlan.Click[] clicks) => log.Add($"first-note count-in {clicks.Length}");

        public void CompleteSong(double endMs)
        {
            log.Add("complete song");
            _isActive = false;
        }

        public void ArmSongEnd(double endMs) => log.Add("arm song end");

        public void RearmCompletion() => log.Add("rearm completion");

        public double? BeginResumeRewind(double leadInMs)
        {
            log.Add("rewind");
            return null;
        }
    }

    internal sealed class FakeMeters(List<string> log) : IRunMeters
    {
        public event Action? RockMeterFailed;

        public void Fail() => RockMeterFailed?.Invoke();

        public void ArmRockMeter() => log.Add("rock armed");

        public void DisarmRockMeter() => log.Add("rock disarmed");

        public void ArmCrowdMeter() => log.Add("crowd armed");

        public void DisarmCrowdMeter() => log.Add("crowd disarmed");

        public void MarkRunFailed() => log.Add("marked failed");
    }

    internal sealed class FakeOverlay(string name, List<string> log) : IPlayModeOverlay
    {
        public bool IsOpen { get; set; }

        public bool TryClose()
        {
            if (!IsOpen) return false;
            IsOpen = false;
            log.Add($"closed {name}");
            return true;
        }
    }

    private sealed class FakeMutes : IRunBackingMutes
    {
        public void ApplyMutes(bool muteMyInstrument, Arrangement? arrangement) { }

        public void RestoreMutes() { }
    }
}
