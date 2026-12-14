using DotCharter.Services.Audio.LivePlay;
using DotCharter.Presentation.Screens.Settings;
using DotCharter.Tests.UI.ViewModels.Editor;
using DotCharter.UI.ViewModels.PlayMode;

namespace DotCharter.Tests.UI.ViewModels.PlayMode;

/// <summary>
///     #1094: the gameplay rows Settings ▸ Play took over from Play Mode's window
///     read and write the SAME view models that window binds (Live Play, and Play
///     Mode for the tone switches), and the rewind row the same config value.
/// </summary>
public sealed class PlaySettingsLiveBindingTests
{
    private sealed class FakeHost : IPlayModeSettingsHost
    {
        public bool RunSideEffectsApplied => false;

        public int PracticeSpeedPercent => 100;

        public bool UseInGameTones { get; set; }

        public bool ShowGameplayToneHud { get; set; } = true;

        public float ReadBackdropInputPeak() => 0f;

        public void OpenFullSettings() { }
    }

    private static (PlaySettingsViewModel Settings, DotCharter.UI.ViewModels.Editor.LivePlayViewModel Live, FakeHost Host,
        FakeConfigurationService Config) NewRig()
    {
        var config = new FakeConfigurationService();
        var state = new ProjectState();
        var logger = new FakeAppLogger();
        var profiles = new PracticeProfileService(logger,
            Path.Combine(Path.GetTempPath(), "play-settings-" + Guid.NewGuid().ToString("N"), "profile.json"));
        var live = LivePlayTestFactory.Create(new FakeAudioPlaybackService { InputSampleRate = 48_000 }, state, logger, config, profiles);
        var host = new FakeHost();
        var settings = new PlaySettingsViewModel(config, FakeLocalization.English(), state,
            new PlayModeLiveSettings(() => live, () => host));
        settings.Load();
        return (settings, live, host, config);
    }

    [Fact]
    public void SavingSettingsPlay_WritesTheViewModelsPlayModesWindowBinds()
    {
        var (settings, live, host, config) = NewRig();
        settings.HitWindowIndex = 2;
        settings.ChordStrictnessIndex = 0;
        settings.UseCqtVerifier = false;
        settings.JudgeSlides = true;
        settings.JudgeVibrato = true;
        settings.IsSpeedLadderEnabled = true;
        settings.UseInGameTones = true;
        settings.ShowGameplayToneHud = false;
        settings.ResumeRewindIndex = 2;
        settings.Save();

        Assert.Equal(2, live.Judging.HitWindowIndex);
        Assert.Equal(0, live.Judging.ChordStrictnessIndex);
        Assert.False(live.Judging.UseCqtVerifier);
        Assert.True(live.Judging.JudgeSlides);
        Assert.True(live.Judging.JudgeVibrato);
        Assert.True(live.Judging.IsSpeedLadderEnabled);
        Assert.True(host.UseInGameTones);
        Assert.False(host.ShowGameplayToneHud);
        Assert.Equal("Strict", config.AppConfig.LivePlayHitWindow);
        Assert.True(config.AppConfig.LivePlaySpeedLadderEnabled);
        Assert.Equal(2, GameplayResumeRewindRows.MsToIndex(config.AppConfig.GameplayResumeRewindMs));
        Assert.Empty(settings.UnsavedSettings);
    }

    [Fact]
    public void AFlipInPlayModesWindow_IsWhatSettingsPlayShowsNextTime()
    {
        var (settings, live, host, _) = NewRig();
        live.Judging.HitWindowIndex = 0;
        live.Judging.JudgeBends = false;
        host.UseInGameTones = true;

        settings.Load();

        Assert.Equal(0, settings.HitWindowIndex);
        Assert.False(settings.JudgeBends);
        Assert.True(settings.UseInGameTones);
    }
}
