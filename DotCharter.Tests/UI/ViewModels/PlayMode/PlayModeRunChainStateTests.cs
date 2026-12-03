using System.Reflection;
using DotCharter.Presentation.Dialogs;
using DotCharter.Presentation.Screens.Settings;
using DotCharter.Services.Audio.LivePlay;
using DotCharter.Tests.Presentation.Settings;
using DotCharter.Services.Gameplay.Leaderboards;
using DotCharter.Services.Gameplay.Profiles;
using DotCharter.Services.Gameplay.Stats;
using DotCharter.Tests.UI.ViewModels.Editor;
using DotCharter.Tone.Infrastructure.Storage;
using DotCharter.UI.ViewModels.Editor;
using DotCharter.UI.ViewModels.PlayMode;
using DotCharter.Core.Graphics;

namespace DotCharter.Tests.UI.ViewModels.PlayMode;

/// <summary>
///     A RUN CHAIN — Retry from the results screen, Restart from the pause menu,
///     or retry-from-section — reaches <c>BeginGameplay</c> again WITHOUT
///     passing through <c>EndRunSideEffects</c>.
///     <para>
///         The bug: <c>BeginGameplay</c> re-captured <c>_preRunSpeed</c>,
///         <c>_preRunScrollSpeed</c> and <c>_preRunPitchShift</c> on every entry.
///         On the second run those reads see the FIRST run's own applied values,
///         so the "before" state becomes the run state — and the eventual
///         <c>EndRunSideEffects</c> then "restores" the practice speed and the
///         per-playthrough highway scroll speed permanently onto the editor and
///         every later song. The comment on the scroll-speed line says exactly
///         why that must not happen ("just for this playthrough").
///     </para>
///     <para>
///         The class also covers the other half of the same seam: the two
///         per-RUN audio toggles the gameplay-settings overlay owns, which were
///         persisted on close and never re-armed onto the run the overlay was
///         opened over.
///     </para>
/// </summary>
public sealed class PlayModeRunChainStateTests : IDisposable
{
    private readonly List<(PlayModeViewModel Vm, LivePlayViewModel Live)> _runs = [];
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "DotCharterTests", Guid.NewGuid().ToString("N"));

    [Fact]
    public void StartingARun_SelectsTheGreatestDifficultyInAnUnsortedArrangement()
    {
        var vm = NewVm(out var state, out _, out _);
        var arrangement = new Arrangement();
        var hardest = new ChartLevel { DifficultyIndex = 10 };
        var reduced = new ChartLevel { DifficultyIndex = 0 };
        arrangement.Levels.Add(hardest);
        arrangement.Levels.Add(reduced);
        state.ActiveArrangement = arrangement;
        state.ActiveLevel = reduced;

        BeginGameplay(vm);

        Assert.Same(hardest, state.ActiveLevel);
        vm.BackToSongSelectCommand.Execute(null);
    }

    [Fact]
    public void ASecondRunInTheSameChain_DoesNotMakeTheRunsSpeedTheNewBaseline()
    {
        var vm = NewVm(out var state, out var transport, out _);

        // The state the editor was in before the player ever pressed play.
        transport.PlaybackSpeed = 1.0;
        state.HighwayScrollSpeed = HighwaySpeedPolicy.DefaultScrollSpeed;

        // The per-playthrough picks on the pre-song card.
        vm.PracticeSpeedPercent = 50;
        vm.RunScrollSpeed = 2.5;

        BeginGameplay(vm);
        Assert.Equal(0.5, transport.PlaybackSpeed, 3);
        Assert.Equal(2.5, state.HighwayScrollSpeed, 3);

        // Retry / Restart: a second run begins while the first one's side
        // effects are still applied, with no EndRunSideEffects in between.
        BeginGameplay(vm);

        // …and now the player leaves for Song Select, which unwinds the run.
        vm.BackToSongSelectCommand.Execute(null);

        Assert.Equal(1.0, transport.PlaybackSpeed, 3);
        Assert.Equal(HighwaySpeedPolicy.DefaultScrollSpeed, state.HighwayScrollSpeed, 3);
    }

    /// <summary>The ordinary single run must be unaffected: one
    /// <c>BeginGameplay</c>, one unwind, everything back.</summary>
    [Fact]
    public void ASingleRun_StillRestoresEverythingItApplied()
    {
        var vm = NewVm(out var state, out var transport, out _);
        transport.PlaybackSpeed = 1.0;
        state.HighwayScrollSpeed = HighwaySpeedPolicy.DefaultScrollSpeed;
        vm.PracticeSpeedPercent = 70;
        vm.RunScrollSpeed = 0.9;

        BeginGameplay(vm);
        Assert.Equal(0.7, transport.PlaybackSpeed, 3);
        vm.BackToSongSelectCommand.Execute(null);

        Assert.Equal(1.0, transport.PlaybackSpeed, 3);
        Assert.Equal(HighwaySpeedPolicy.DefaultScrollSpeed, state.HighwayScrollSpeed, 3);
    }

    /// <summary>…and a SECOND, unrelated chain still takes a fresh baseline:
    /// the flag must be cleared on the way out, not latched for the session.</summary>
    [Fact]
    public void AFreshChain_TakesAFreshBaseline()
    {
        var vm = NewVm(out _, out var transport, out _);
        transport.PlaybackSpeed = 1.0;
        vm.PracticeSpeedPercent = 50;
        BeginGameplay(vm);
        vm.BackToSongSelectCommand.Execute(null);
        Assert.Equal(1.0, transport.PlaybackSpeed, 3);

        // The player then changes the editor speed and plays again.
        transport.PlaybackSpeed = 0.8;
        vm.PracticeSpeedPercent = 60;
        BeginGameplay(vm);
        Assert.Equal(0.6, transport.PlaybackSpeed, 3);
        vm.BackToSongSelectCommand.Execute(null);
        Assert.Equal(0.8, transport.PlaybackSpeed, 3);
    }

    /// <summary>
    ///     "End run" from the pause menu has two branches. The one that ends a
    ///     LIVE session lets <c>OnSessionCompleted</c> unwind the run; the other
    ///     — reached when the session is already gone (the editor's own Live Play
    ///     toggle, an engine teardown) — walked out to Song Select leaving every
    ///     side effect applied, unlike its sibling <c>AbortRun</c>.
    /// </summary>
    [Fact]
    public void EndingARunWhoseSessionIsAlreadyGone_StillUnwindsTheRun()
    {
        var vm = NewVm(out var state, out var transport, out _);
        transport.PlaybackSpeed = 1.0;
        state.HighwayScrollSpeed = HighwaySpeedPolicy.DefaultScrollSpeed;
        vm.PracticeSpeedPercent = 50;
        vm.RunScrollSpeed = 2.5;

        BeginGameplay(vm);
        vm.CurrentScreen = PlayModeScreen.Paused;
        _runs[^1].Live.IsActive = false;
        vm.EndRunFromPauseCommand.Execute(null);

        Assert.Equal(PlayModeScreen.SongSelect, vm.CurrentScreen);
        Assert.Equal(1.0, transport.PlaybackSpeed, 3);
        Assert.Equal(HighwaySpeedPolicy.DefaultScrollSpeed, state.HighwayScrollSpeed, 3);
    }

    /// <summary>Resume and Riff Repeater carry the identical branch, and it
    /// means the identical thing: there is no run left, so this is an exit.</summary>
    [Theory]
    [InlineData("ResumeGameplayCommand")]
    [InlineData("OpenRiffRepeaterCommand")]
    public void EveryPauseMenuVerbThatFindsNoSession_UnwindsTheRun(string command)
    {
        var vm = NewVm(out var state, out var transport, out _);
        transport.PlaybackSpeed = 1.0;
        state.HighwayScrollSpeed = HighwaySpeedPolicy.DefaultScrollSpeed;
        vm.PracticeSpeedPercent = 60;
        vm.RunScrollSpeed = 2.0;

        BeginGameplay(vm);
        vm.CurrentScreen = PlayModeScreen.Paused;
        _runs[^1].Live.IsActive = false;
        var property = typeof(PlayModeViewModel).GetProperty(command);
        Assert.True(property != null, $"PlayModeViewModel has no {command} — this test was renamed out of its job");
        ((System.Windows.Input.ICommand)property!.GetValue(vm)!).Execute(null);

        Assert.Equal(PlayModeScreen.SongSelect, vm.CurrentScreen);
        Assert.Equal(1.0, transport.PlaybackSpeed, 3);
        Assert.Equal(HighwaySpeedPolicy.DefaultScrollSpeed, state.HighwayScrollSpeed, 3);
    }

    /// <summary>
    ///     The settings window opens from the PAUSE menu so settings can be
    ///     changed mid-song. The metronome and the note claps are armed once, in
    ///     <c>BeginGameplay</c>, off AppConfig, so saving them alone did nothing
    ///     until the NEXT run. A Save re-arms them on the run the window was
    ///     opened over (#1095: the window now saves like Settings does).
    /// </summary>
    [Fact]
    public void SavingTheMetronomeMidRun_ArmsItForTheRunTheWindowWasOpenedOver()
    {
        var vm = NewVm(out _, out var transport, out var config, out var play);
        config.AppConfig.GameplayMetronomeEnabled = false;
        config.AppConfig.GameplayClapsEnabled = false;

        BeginGameplay(vm);
        Assert.False(transport.GameplayMetronomeActive);

        vm.Settings.OpenGameplaySettingsCommand.Execute(null);
        play.GameplayMetronomeEnabled = true;
        play.GameplayClapsEnabled = true;
        Assert.False(transport.GameplayMetronomeActive);
        vm.Settings.Sections.SaveCommand.Execute(null);

        Assert.False(vm.Settings.IsGameplaySettingsOpen);
        Assert.True(config.AppConfig.GameplayMetronomeEnabled, "Save must still persist the flip");
        Assert.True(transport.GameplayMetronomeActive,
            "the run the window was opened over never heard the metronome the player just switched on");
        Assert.True(transport.GameplayClapsActive);
    }

    /// <summary>Closing without Save (Esc, the close button, Cancel) puts the
    /// edits back: nothing is written and the run keeps what it had.</summary>
    [Fact]
    public void EscMidRun_PutsTheEditsBack_AndArmsNothing()
    {
        var vm = NewVm(out _, out var transport, out var config, out var play);
        config.AppConfig.GameplayMetronomeEnabled = false;
        config.AppConfig.GameplayClapsEnabled = false;
        BeginGameplay(vm);

        vm.Settings.OpenGameplaySettingsCommand.Execute(null);
        play.GameplayMetronomeEnabled = true;
        play.GameplayClapsEnabled = true;
        Assert.True(vm.TryCloseOverlay());

        Assert.False(vm.Settings.IsGameplaySettingsOpen);
        Assert.False(play.GameplayMetronomeEnabled, "Esc left the unsaved edit on the page");
        Assert.False(play.GameplayClapsEnabled);
        Assert.False(config.AppConfig.GameplayMetronomeEnabled, "Esc saved an edit");
        Assert.False(transport.GameplayMetronomeActive);
        Assert.False(transport.GameplayClapsActive);

        vm.Settings.OpenGameplaySettingsCommand.Execute(null);
        play.GameplayMetronomeEnabled = true;
        vm.Settings.Sections.CancelCommand.Execute(null);
        Assert.False(vm.Settings.IsGameplaySettingsOpen);
        Assert.False(config.AppConfig.GameplayMetronomeEnabled, "Cancel saved an edit");
        Assert.False(transport.GameplayMetronomeActive);
    }

    /// <summary>…and OUTSIDE a run a Save must not touch the transport at all:
    /// the coordinator ORs this flag with the EDITOR's own metronome toggle,
    /// which this window does not own.</summary>
    [Fact]
    public void SavingTheMetronomeWithNoRun_LeavesTheEditorsTransportAlone()
    {
        var vm = NewVm(out _, out var transport, out var config, out var play);

        vm.Settings.OpenGameplaySettingsCommand.Execute(null);
        play.GameplayMetronomeEnabled = !play.GameplayMetronomeEnabled;
        play.GameplayClapsEnabled = !play.GameplayClapsEnabled;
        vm.Settings.Sections.SaveCommand.Execute(null);

        Assert.Equal(play.GameplayMetronomeEnabled, config.AppConfig.GameplayMetronomeEnabled);
        Assert.False(transport.GameplayMetronomeActive);
        Assert.False(transport.GameplayClapsActive);
    }

    // ---- fixture -------------------------------------------------------------

    /// <summary>A Play Mode view model over a real transport and a real Live
    /// Play view model with fake audio and a valid chart. Accepted runs keep
    /// their side effects through the retry chain; leaving preparation unwinds a refused start.</summary>
    private PlayModeViewModel NewVm(out ProjectState state, out TransportViewModel transport,
        out FakeConfigurationService config) => NewVm(out state, out transport, out config, out _);

    /// <summary>As above, with the settings window over a real Settings ▸ Play
    /// tab, so a Save writes AppConfig the way the app does.</summary>
    private PlayModeViewModel NewVm(out ProjectState state, out TransportViewModel transport,
        out FakeConfigurationService config, out PlaySettingsViewModel play)
    {
        var profiles = new PlayerProfileService(FakeLocalization.English(), logger: null,
            filePath: Path.Combine(_dir, "player-profiles.json"), defaultProfileName: "Tester");
        var store = new PracticeProfileService(profiles, logger: null,
            legacyFilePath: Path.Combine(_dir, "legacy.json"));
        config = new FakeConfigurationService();
        config.AppConfig.LivePlayUseCqtVerifier = false;
        var audio = new FakeAudioPlaybackService { InputSampleRate = 48_000 };
        state = new ProjectState();
        var project = new ChartProject();
        project.Beats.Add(new BeatMarker { Time = 0, Bpm = 120 });
        project.Beats.Add(new BeatMarker { Time = 500, Bpm = 120 });
        var arrangement = new Arrangement { Name = "Lead" };
        arrangement.Levels.Add(new ChartLevel());
        project.Arrangements.Add(arrangement);
        state.ActiveProject = project;
        state.ActiveArrangement = arrangement;
        transport = new TransportViewModel(audio, state, config, FakeLocalization.KeysOnly());
        var livePlay = LivePlayTestFactory.Create(audio, state, new FakeAppLogger(), config, store);

        play = new PlaySettingsViewModel(config, FakeLocalization.English(), state,
            new PlaySettingsViewModelTests.FakePlayModeLiveSettings());
        var sections = new CuratedSettingsViewModel([play], PlayModeSettingsSections.All, FakeLocalization.English(),
            new DialogsSlot(), null);
        var settings = new PlayModeSettingsViewModel(state, FakeLocalization.English(), sections, config, transport, audio);

        var vm = TestRigBuilders.PlayMode(profiles, new GameplayStatsService(store),
            new LeaderboardService(profiles), state, FakeLocalization.English(), config,
            livePlay: livePlay, transport: transport, settings: settings);
        _runs.Add((vm, livePlay));
        return vm;
    }

    /// <summary>Drives the private run start. It is private because nothing but
    /// the countdown tick may call it in the app; the countdown is a
    /// <c>DispatcherTimer</c>, which never fires on a plain test thread.</summary>
    private static void BeginGameplay(PlayModeViewModel vm)
    {
        var method = typeof(PlayModeViewModel).GetMethod("BeginGameplay",
            BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(method);
        method!.Invoke(vm, null);
    }

    public void Dispose()
    {
        foreach (var (vm, live) in _runs)
        {
            vm.BackToSongSelectCommand.Execute(null);
            live.IsActive = false;
        }

        BestEffortDelete.Directory(_dir);
    }
}
