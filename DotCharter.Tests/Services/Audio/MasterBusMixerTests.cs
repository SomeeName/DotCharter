using DotCharter.Tone.Audio.Engine;

namespace DotCharter.Tests.Services.Audio;

/// <summary>
///     The master-bus mixer (#1755): gains and filters are state the mixer keeps with or without an engine, and the
///     rebuild replays them through the same two writers a live change uses.
/// </summary>
public sealed class MasterBusMixerTests
{
    [Fact]
    public void Without_an_engine_every_value_is_kept_for_the_next_engine()
    {
        var mixer = new MasterBusMixer(() => null)
        {
            Volume = 0.5, InputVolume = 2.0, MonitorVolume = 0.25,
            HighPassFreq = 80, HighPassQ = 1.2, LowPassFreq = 9000, LowPassQ = 0.9, BandPassFreq = 700, BandPassQ = 2,
        };

        Assert.Equal((0.5, 2.0, 0.25), (mixer.Volume, mixer.InputVolume, mixer.MonitorVolume));
        Assert.Equal((80.0, 1.2, 9000.0, 0.9, 700.0, 2.0),
            (mixer.HighPassFreq, mixer.HighPassQ, mixer.LowPassFreq, mixer.LowPassQ, mixer.BandPassFreq, mixer.BandPassQ));
    }

    [Fact]
    public void The_defaults_are_unity_gain_and_open_filters()
    {
        var mixer = new MasterBusMixer(() => null);

        Assert.Equal((1.0, 1.0, 1.0), (mixer.Volume, mixer.InputVolume, mixer.MonitorVolume));
        Assert.Equal((0.0, 0.707, 0.0, 0.707, 0.0, 0.707),
            (mixer.HighPassFreq, mixer.HighPassQ, mixer.LowPassFreq, mixer.LowPassQ, mixer.BandPassFreq, mixer.BandPassQ));
    }

    /// <summary>
    ///     The rebuild must call both writers, or a device change drops the user's gains or filters silently.
    ///     EngineRebuildStateReplayTests counts every engine write inside the two writers as replayed; this pins
    ///     that the replay actually reaches them.
    /// </summary>
    [Fact]
    public void TheMasterBusReplay_CallsBothMixerWriters()
    {
        var text = SourceText.StripComments(File.ReadAllText(Path.Combine(TestPaths.RepoRoot(), "DotCharter.Tone", "Audio",
            "JuceAudioPlaybackService.cs")));
        var start = text.IndexOf("private void RegisterEngineStateReplays(", StringComparison.Ordinal);
        Assert.True(start >= 0, "RegisterEngineStateReplays moved; repoint this test.");
        var body = text[start..];

        Assert.Contains("_mixer.WriteGainsTo(engine)", body, StringComparison.Ordinal);
        Assert.Contains("_mixer.WriteFiltersTo(engine)", body, StringComparison.Ordinal);
    }
}
