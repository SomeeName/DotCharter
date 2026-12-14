using DotCharter.Services.Audio.LivePlay;
using DotCharter.UI.ViewModels.Editor;

namespace DotCharter.Tests.UI.ViewModels.Editor;

/// <summary>
///     The run start and the latency calibrator, pulled out of the Live Play view model (#1759): a start
///     with no chart or no input is refused and the run switch falls back to off; the calibrator saves a
///     measured offset as the baseline and only refines it when the player opted in.
/// </summary>
public sealed class LivePlayRunAndCalibratorTests
{
    [Fact]
    public void StartWithoutAChart_IsRefusedAndTheRunSwitchFallsBackToOff()
    {
        var vm = NewViewModel(new ProjectState(), new FakeAudioPlaybackService { InputSampleRate = 48_000 });

        vm.IsActive = true;

        Assert.False(vm.IsActive);
        Assert.False(string.IsNullOrEmpty(vm.StatusHint));
    }

    [Fact]
    public void StartWithAChartButNoInput_IsRefused()
    {
        var state = new ProjectState();
        var arrangement = new Arrangement { Name = "Lead" };
        arrangement.Levels.Add(new ChartLevel());
        state.Beats.Add(new BeatMarker { Time = 0, IsMeasure = true });
        state.ActiveArrangement = arrangement;
        var vm = NewViewModel(state, new FakeAudioPlaybackService());

        vm.IsActive = true;

        Assert.False(vm.IsActive);
        Assert.False(string.IsNullOrEmpty(vm.StatusHint));
    }

    [Fact]
    public void Calibrator_SavesAMeasuredOffsetAsTheRunBaseline()
    {
        var config = new FakeConfigurationService();
        var calibrator = new LiveLatencyCalibrator(new FakeAudioPlaybackService(), config, new FakeAppLogger());

        calibrator.SaveMeasured(37.5);
        calibrator.UseOffsetForRun();

        Assert.Equal(37.5, config.LoadAppConfig().LivePlayLatencyOffsetMs);
        Assert.Equal(37.5, calibrator.OffsetMs);
    }

    [Fact]
    public void Calibrator_LeavesTheOffsetAloneWhenAutoCalibrationIsOff()
    {
        var config = new FakeConfigurationService();
        config.LoadAppConfig().LivePlayAutoCalibrateTiming = false;
        var calibrator = new LiveLatencyCalibrator(new FakeAudioPlaybackService(), config, new FakeAppLogger());
        calibrator.SaveMeasured(20);
        calibrator.UseOffsetForRun();

        calibrator.AutoCalibrateFromRun(null, 1.0);

        Assert.Equal(20, calibrator.OffsetMs);
        Assert.Empty(config.LoadAppConfig().LivePlayLatencyOffsetsByDevice);
    }

    private static LivePlayViewModel NewViewModel(ProjectState state, FakeAudioPlaybackService audio) =>
        LivePlayTestFactory.Create(audio, state, new FakeAppLogger(), new FakeConfigurationService(),
            new UnusedPracticeStore());

    /// <summary>Never reached (no run is stopped); the view model takes one.</summary>
    private sealed class UnusedPracticeStore : IPracticeProfileService
    {
        public PracticeArrangementProfile GetProfile(string songKey, string arrangementName) => new();

        public PracticeArrangementProfile Record(string songKey, string arrangementName,
            LivePlaySessionResult result, string? displayName = null,
            IReadOnlyList<PhraseMasteryOutcome>? phraseOutcomes = null,
            IReadOnlyList<SectionResult>? sections = null,
            IReadOnlyList<TechniqueResult>? techniques = null,
            double? chartDifficulty = null, bool failed = false, PracticeRunIdentity? run = null) => new();

        public IReadOnlyDictionary<string, PracticeArrangementProfile> GetAll() =>
            new Dictionary<string, PracticeArrangementProfile>();

        public bool AttachTakeFile(string songKey, string arrangementName, string takeFileName) => false;
        public bool AttachReplayFile(string songKey, string arrangementName, string replayFileName) => false;
        public void InvalidateCache() { }

        public bool IsStoreAuthoritative => true;

        public int RekeySong(string fromSongKey, string toSongKey) => 0;
    }
}
