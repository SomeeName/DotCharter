using DotCharter.Services.Audio.Calibration;
using DotCharter.Services.Audio.LivePlay;
using DotCharter.Tone.Audio;
using DotCharter.UI.ViewModels.Editor;
using JuceSharp;

namespace DotCharter.Tests.UI.ViewModels.Editor;

/// <summary>
///     The metronome and clap levels: the sliders' view model saves each
///     level and sends both to the audio service, and the service's
///     <see cref="ClickLevels" /> writes them to every engine it gets.
/// </summary>
public sealed class ClickVolumesViewModelTests
{
    [Fact]
    public void TheSavedLevels_AreSentToTheEngineWhenBuilt()
    {
        var config = new FakeConfigurationService();
        config.AppConfig.MetronomeVolumePercent = 40;
        config.AppConfig.ClapVolumePercent = 75;
        var audio = new FakeAudioPlaybackService();

        var vm = new ClickVolumesViewModel(audio, config);

        Assert.Equal(40, vm.MetronomeVolume);
        Assert.Equal(75, vm.ClapVolume);
        Assert.Equal((0.40, 0.75), Assert.Single(audio.ClickVolumeCalls));
    }

    [Fact]
    public void EachSlider_ChangesOnlyItsOwnLevel_AndIsSaved()
    {
        var config = new FakeConfigurationService();
        var audio = new FakeAudioPlaybackService();
        var vm = new ClickVolumesViewModel(audio, config);
        Assert.Equal((1.0, 1.0), Assert.Single(audio.ClickVolumeCalls));

        vm.MetronomeVolume = 30;
        vm.FlushPendingSave();
        Assert.Equal((0.30, 1.0), audio.ClickVolumeCalls[^1]);
        Assert.Equal(30, config.AppConfig.MetronomeVolumePercent);
        Assert.Equal(100, config.AppConfig.ClapVolumePercent);

        vm.ClapVolume = 0;
        vm.FlushPendingSave();
        Assert.Equal((0.30, 0.0), audio.ClickVolumeCalls[^1]);
        Assert.Equal(0, config.AppConfig.ClapVolumePercent);
        Assert.Equal(30, config.AppConfig.MetronomeVolumePercent);
    }

    [Fact]
    public void OutOfRangeLevels_AreClampedTo0To100()
    {
        var config = new FakeConfigurationService();
        config.AppConfig.MetronomeVolumePercent = 250;
        config.AppConfig.ClapVolumePercent = -5;
        var audio = new FakeAudioPlaybackService();

        var vm = new ClickVolumesViewModel(audio, config);
        Assert.Equal(100, vm.MetronomeVolume);
        Assert.Equal(0, vm.ClapVolume);

        vm.ClapVolume = 400;
        Assert.Equal(100, vm.ClapVolume);
        Assert.Equal((1.0, 1.0), audio.ClickVolumeCalls[^1]);
    }

    [Fact]
    public void TheTransport_CarriesTheClickLevels()
    {
        var config = new FakeConfigurationService();
        config.AppConfig.ClapVolumePercent = 20;
        var audio = new FakeAudioPlaybackService();

        var transport = new TransportViewModel(audio, new ProjectState(), config, FakeLocalization.KeysOnly());

        Assert.Equal(20, transport.ClickVolumes.ClapVolume);
        Assert.Contains((1.0, 0.20), audio.ClickVolumeCalls);
    }

    /// <summary>The levels set before any engine exists, and every later set, reach
    /// each engine the service writes them to: what the replay after a rebuild uses.</summary>
    [Fact]
    public void ClickLevels_WritesBothGroups_ToEachNewEngine()
    {
        var levels = new ClickLevels();
        levels.Set(0.25, 0.6, engine: null);

        var first = new List<(JuceClickGroup, float)>();
        levels.PushTo((g, v) => { first.Add((g, v)); return true; });
        Assert.Equal([(JuceClickGroup.Metronome, 0.25f), (JuceClickGroup.Clap, 0.6f)], first);

        levels.Set(double.NaN, 3.0, engine: null);
        var rebuilt = new List<(JuceClickGroup, float)>();
        levels.PushTo((g, v) => { rebuilt.Add((g, v)); return true; });
        Assert.Equal([(JuceClickGroup.Metronome, 1f), (JuceClickGroup.Clap, 1f)], rebuilt);
    }

    /// <summary>A drag sends every step to the engine but writes the config once, when the slider rests.</summary>
    [Fact]
    public void ADrag_ReachesTheEngineAtOnce_ButSavesTheConfigOnce()
    {
        var config = new FakeConfigurationService();
        var vm = new ClickVolumesViewModel(new FakeAudioPlaybackService(), config);
        var writesBefore = config.Writes.Count;

        for (var level = 99; level >= 40; level--) vm.ClapVolume = level;
        vm.MetronomeVolume = 70;

        Assert.Equal(writesBefore, config.Writes.Count);
        vm.FlushPendingSave();
        vm.FlushPendingSave();
        Assert.Equal(writesBefore + 1, config.Writes.Count);
        Assert.Equal(40, config.AppConfig.ClapVolumePercent);
        Assert.Equal(70, config.AppConfig.MetronomeVolumePercent);
    }

    /// <summary>Closing the app straight after a drag disposes the view model before the
    /// slider has rested; the new level must still reach the config.</summary>
    [Fact]
    public void Disposing_BeforeTheSliderRests_SavesTheNewLevel()
    {
        var config = new FakeConfigurationService();
        var vm = new ClickVolumesViewModel(new FakeAudioPlaybackService(), config);
        Assert.Equal(100, vm.ClapVolume);

        vm.ClapVolume = 35;
        vm.MetronomeVolume = 60;
        Assert.Equal(100, config.AppConfig.ClapVolumePercent);
        vm.Dispose();

        Assert.Equal(35, config.AppConfig.ClapVolumePercent);
        Assert.Equal(60, config.AppConfig.MetronomeVolumePercent);

        vm.ClapVolume = 10;
        Assert.Equal(10, config.AppConfig.ClapVolumePercent);
    }

    /// <summary>While calibration holds the clap at full level, a slider move is kept
    /// and the end of the hold sends the newest level, not the one from before.</summary>
    [Fact]
    public void AFullClapHold_SendsTheBuiltInLevel_AndGivesBackTheNewestUserLevel()
    {
        var levels = new ClickLevels();
        levels.Set(1.0, 0.0, engine: null);
        var sent = new List<(JuceClickGroup Group, float Gain)>();
        void Push() => levels.PushTo((g, v) => { sent.Add((g, v)); return true; });

        var outer = levels.HoldFullClap(Push);
        var inner = levels.HoldFullClap(Push);
        Assert.Equal(1f, sent[^1].Gain);

        levels.Set(1.0, 0.3, engine: null);
        Push();
        Assert.Equal(1f, sent[^1].Gain);

        inner.Dispose();
        inner.Dispose();
        Assert.Equal(1f, sent[^1].Gain);
        outer.Dispose();
        Assert.Equal((JuceClickGroup.Clap, 0.3f), sent[^1]);
        Assert.Equal(0.3f, levels.Clap);
    }

    /// <summary>Live play's calibration clap plays at the built-in level with the user's
    /// clap at 0 %, and ending the calibration (done, failed or cancelled) gives 0 % back.</summary>
    [Fact]
    public void TheLivePlayCalibrationClap_PlaysAtFullLevel_UntilItEnds()
    {
        var audio = new FakeAudioPlaybackService { CalibrationClapAudibleTicks = 1 };
        audio.SetClickVolumes(1.0, 0.0);
        var clap = new CalibrationClap(audio);
        var session = new LatencyCalibrationSession();
        session.Start(0);

        clap.EmitTo(session);
        clap.EmitTo(session);

        Assert.Equal([1.0, 1.0], audio.CalibrationClapLevels);
        clap.End();
        clap.End();
        Assert.Equal(0, audio.FullClapHolds);
        Assert.Equal(0.0, audio.ClapLevelSent);
    }
}
