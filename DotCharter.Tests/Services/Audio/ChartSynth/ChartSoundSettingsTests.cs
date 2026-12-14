using DotCharter.Services.Audio.ChartSynth;

namespace DotCharter.Tests.Services.Audio.ChartSynth;

/// <summary>The play-the-chart switch's install settings (#1764).</summary>
public sealed class ChartSoundSettingsTests
{
    [Fact]
    public void Resolve_PicksThePluginOnlyWhenOneIsLoadedAndChosen()
    {
        var config = new FakeConfigurationService();
        var settings = new ChartSoundSettings(config);

        config.AppConfig.ChartSoundUsesInstrument = true;
        Assert.Equal(new ChartSoundRoute(true, false, false), settings.Resolve(true, hasInstrumentVst: true));
        Assert.Equal(new ChartSoundRoute(false, true, false), settings.Resolve(true, hasInstrumentVst: false));
        Assert.Equal(new ChartSoundRoute(false, false, false), settings.Resolve(false, hasInstrumentVst: true));

        config.AppConfig.ChartSoundUsesInstrument = false;
        Assert.Equal(new ChartSoundRoute(false, true, false), settings.Resolve(true, hasInstrumentVst: true));
    }

    [Fact]
    public void AnExternalDevice_IsFedUnlessItIsTheGsWavetable()
    {
        var config = new FakeConfigurationService();
        var settings = new ChartSoundSettings(config);
        config.AppConfig.MidiOutputDevice = 1;
        config.AppConfig.MidiOutputDeviceName = "loopMIDI Port";
        Assert.True(settings.Resolve(true, false).ExternalDevice);

        config.AppConfig.MidiOutputDeviceName = "Microsoft GS Wavetable Synth";
        Assert.False(settings.Resolve(true, false).ExternalDevice);
    }

    [Fact]
    public void ToneSourceAndOffset_AreSaved()
    {
        var config = new FakeConfigurationService();
        var settings = new ChartSoundSettings(config);

        Assert.True(settings.SetPlaysOwnRig(true));
        Assert.False(settings.SetPlaysOwnRig(true));
        Assert.True(settings.PlaysOwnRig);

        settings.SaveMidiOffset(ChartSoundSettings.ClampMidiOffset(900));
        Assert.Equal(500, config.AppConfig.MidiDelayMs);
    }

    [Fact]
    public void ToggleTip_SaysWhyFirst()
    {
        Assert.Equal("Toolbar_ToggleChartSynth_Unavailable", ChartSoundSettings.ToggleTipKey(false, true));
        Assert.Equal("Toolbar_ToggleChartSynth_StandIn", ChartSoundSettings.ToggleTipKey(true, true));
        Assert.Equal("Toolbar_ToggleChartSynth_Hint", ChartSoundSettings.ToggleTipKey(true, false));
    }

    [Fact]
    public void GeneralMidiPatches_AreTheProgramTable()
    {
        Assert.Equal(128, GeneralMidiPatches.Names.Count);
        Assert.Equal(27, GeneralMidiPatches.IndexOf("Electric Guitar (clean)"));
        Assert.Equal(-1, GeneralMidiPatches.IndexOf("Kazoo"));
        Assert.Equal(-1, GeneralMidiPatches.IndexOf(null));
    }
}
