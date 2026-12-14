using DotCharter.Presentation.Dialogs;
using DotCharter.Presentation.Screens.Settings;
using DotCharter.Services.Audio.LivePlay;
using DotCharter.Services.Gameplay.Leaderboards;
using DotCharter.Services.Gameplay.Profiles;
using DotCharter.Services.Gameplay.Stats;
using DotCharter.Tests.Presentation.Settings;
using DotCharter.Tone.Infrastructure.Storage;
using DotCharter.UI.ViewModels.PlayMode;

namespace DotCharter.Tests.UI.ViewModels.PlayMode;

/// <summary>
///     The Play Mode settings window, <see cref="PlayModeSettingsViewModel" />
///     (#658, #1095): how Play Mode hosts it, the way out to the full Settings,
///     the input meter, and that every way of closing it without Save puts the
///     edits back. Its sections and their save model are
///     <c>CuratedSettingsViewModelTests</c>'; the mid-run re-arm after a Save is
///     in <c>PlayModeRunChainStateTests</c>.
/// </summary>
public sealed class PlayModeSettingsViewModelTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "DotCharterTests", Guid.NewGuid().ToString("N"));

    private PlayModeViewModel NewPlayMode(
        FakeConfigurationService config,
        ProjectState? state = null,
        PlayModeSettingsViewModel? settings = null)
    {
        var profiles = new PlayerProfileService(FakeLocalization.English(), logger: null,
            filePath: Path.Combine(_dir, "player-profiles.json"), defaultProfileName: "Tester");
        var store = new PracticeProfileService(profiles, logger: null,
            legacyFilePath: Path.Combine(_dir, "legacy.json"));
        return TestRigBuilders.PlayMode(profiles, new GameplayStatsService(store),
            new LeaderboardService(profiles), state ?? new ProjectState(), FakeLocalization.English(), config,
            settings: settings);
    }

    [Fact]
    public void RockMeter_DefaultsOff()
    {
        var config = new FakeConfigurationService();
        Assert.False(config.AppConfig.GameplayRockMeterEnabled); // opt-in, default OFF
    }

    // ── How Play Mode hosts it ───────────────────────────────────────────────

    /// <summary>The instance DI hands Play Mode IS the one the views bind as
    /// <c>Settings</c> — not a second modal built beside it.</summary>
    [Fact]
    public void PlayMode_ExposesTheInjectedModal()
    {
        var config = new FakeConfigurationService();
        var state = new ProjectState();
        var settings = new PlayModeSettingsViewModel(state, FakeLocalization.English(),
            new CuratedSettingsViewModel([], [], FakeLocalization.English(), new DialogsSlot(), null), config);

        var vm = NewPlayMode(config, state, settings);

        Assert.Same(settings, vm.Settings);
    }

    /// <summary>"Full settings…" leaves the modal for the editor's Settings tab;
    /// only the shell knows where that is, so the request has to come out of
    /// Play Mode's own <c>OpenSettingsRequested</c>.</summary>
    [Fact]
    public void FullSettings_ClosesTheModal_AndReachesTheShellThroughPlayMode()
    {
        var vm = NewPlayMode(new FakeConfigurationService());
        var requests = 0;
        vm.OpenSettingsRequested += () => requests++;

        vm.Settings.OpenGameplaySettingsCommand.Execute(null);
        vm.Settings.OpenFullSettingsCommand.Execute(null);

        Assert.False(vm.Settings.IsGameplaySettingsOpen);
        Assert.Equal(1, requests);
    }

    /// <summary>The close button, Esc and "Full settings…" all leave without
    /// Save, so each puts the edits back, as leaving Settings does.</summary>
    [Theory]
    [InlineData("close")]
    [InlineData("esc")]
    [InlineData("full")]
    public void ClosingWithoutSave_PutsTheEditsBack(string how)
    {
        var config = new FakeConfigurationService();
        var state = new ProjectState();
        var play = new PlaySettingsViewModel(config, FakeLocalization.English(), state,
            new PlaySettingsViewModelTests.FakePlayModeLiveSettings());
        var sections = new CuratedSettingsViewModel([play], PlayModeSettingsSections.All, FakeLocalization.English(),
            new DialogsSlot(), null);
        var vm = NewPlayMode(config, state, new PlayModeSettingsViewModel(state, FakeLocalization.English(), sections, config));
        var before = config.AppConfig.GameplayRockMeterEnabled;

        vm.Settings.OpenGameplaySettingsCommand.Execute(null);
        play.GameplayRockMeterEnabled = !before;
        Assert.True(sections.HasUnsavedChanges);
        if (how == "close")
            vm.Settings.IsGameplaySettingsOpen = false;
        else if (how == "esc")
            Assert.True(vm.Run.TryCloseOverlay());
        else
            vm.Settings.OpenFullSettingsCommand.Execute(null);

        Assert.False(vm.Settings.IsGameplaySettingsOpen);
        Assert.Equal(before, play.GameplayRockMeterEnabled);
        Assert.False(sections.HasUnsavedChanges);
        Assert.Equal(before, config.AppConfig.GameplayRockMeterEnabled);
    }

    /// <summary>Get Ready's input row and the modal's meter are ONE value off one
    /// tap: sampling with no host (no input) reads silence, never 0 dB.</summary>
    [Fact]
    public void TheInputMeter_WithNoInput_ReadsSilence()
    {
        var vm = NewPlayMode(new FakeConfigurationService());

        vm.Settings.SampleInputLevel();

        Assert.True(double.IsNegativeInfinity(vm.Settings.GameplayInputLevelDb));
        Assert.Equal(FakeLocalization.English()["PlayMode_GS_NoSignal"], vm.Settings.GameplayInputLevelText);
    }

    public void Dispose() => BestEffortDelete.Directory(_dir);
}
