using DotCharter.Services.Audio.Coordination;
using DotCharter.Tone.Audio.Dsp.Loudness;
using DotCharter.Tone.Audio.Dsp.RsToneConversion;

namespace DotCharter.Tests.Services.Audio.Coordination;

/// <summary>
///     The Rocksmith mix's gain math against the owner's in-game measurements: the
///     song bank volume as plain gain with a 2 dB offset, the linear sliders, and the
///     tone's inverted Volume.
/// </summary>
public sealed class RocksmithMixTests
{
    [Theory]
    [InlineData(-12.0, -14.0)]
    [InlineData(-6.0, -8.0)]
    [InlineData(0.0, -2.0)]
    [InlineData(6.0, 4.0)]
    public void TheSong_PlaysAtItsBankVolume_Minus2Db(double bank, double expectedDb)
    {
        Assert.Equal(expectedDb, RocksmithMix.SongGainDb(bank, 100), 9);
        Assert.Equal(Math.Pow(10, expectedDb / 20), RocksmithMix.DbToLinear(RocksmithMix.SongGainDb(bank, 100)), 9);
    }

    [Theory]
    [InlineData(100, 0.0)]
    [InlineData(50, -6.0206)]
    [InlineData(25, -12.0412)]
    public void TheMusicSlider_IsLinearAmplitude(int music, double offsetDb) =>
        Assert.Equal(-8.0 + RocksmithMix.SongOffsetDb + offsetDb, RocksmithMix.SongGainDb(-8.0, music), 3);

    [Fact]
    public void MusicAtZero_IsSilent() => Assert.Equal(0.0, RocksmithMix.DbToLinear(RocksmithMix.SongGainDb(0, 0)));

    [Theory]
    [InlineData(100, false, 1.0)]
    [InlineData(50, false, 0.5)]
    [InlineData(0, false, 0.0)]
    [InlineData(50, true, 1.0)]  // tonelab's output already holds the game's own slider
    public void TheToneScale_IsInstrumentOver100_OnlyOnTheOwnRig(int instrument, bool fromGame, double expected) =>
        Assert.Equal(expected, RocksmithMix.ToneScale(instrument, fromGame), 9);

    [Theory]
    [InlineData(-12f, 0f)]     // the reference Volume
    [InlineData(-13f, 1f)]     // more negative is louder, 1 dB per dB
    [InlineData(-20f, 8f)]
    [InlineData(-0.5f, -11.5f)] // the quietest the game plays
    [InlineData(-28f, 16f)]    // no stop here: the tone ceiling, a limiter, holds the peaks
    [InlineData(-36f, 24f)]    // the loudest taken at its value
    [InlineData(-48f, 24f)]
    [InlineData(0f, 24f)]      // 0 or above plays at the loudest level, not silent
    [InlineData(3f, 24f)]
    public void TheTonesVolume_WorksInverted(float volume, float expectedIntent) =>
        Assert.Equal(expectedIntent, RsToneLoudnessPolicy.InGameIntentDb(volume), 4);

    [Fact]
    public void AMissingVolume_AsksForNothing() => Assert.Equal(0f, RsToneLoudnessPolicy.InGameIntentDb(float.NaN));

    [Fact]
    public void TheMix_IsMasterAt0Db_SongAndToneAtTheirGains_NothingMutedOrSoloed()
    {
        var mix = RocksmithMix.Mix(0.5, 0.8);

        Assert.Equal((1.0, 0.5, 0.8, 0.8), (mix.EffectiveMaster, mix.EffectiveSong, mix.EffectiveInput, mix.EffectiveChartSound));
        Assert.False(mix.AnySoloed);
    }

    [Fact]
    public void TheMixsLimiter_HoldsTheSongAtTheGamesCeiling_WithItsFastRelease() =>
        Assert.Equal((true, -0.4f, 1f), (RocksmithMix.Limiter.Enabled, RocksmithMix.Limiter.CeilingDb, RocksmithMix.Limiter.ReleaseMs));

    [Fact]
    public async Task InGameLevelling_FollowsEachTonesOwnVolume_NotTheSongsMedian()
    {
        var quiet = Tone(0.2f);
        var loud = Tone(0.3f);
        var meter = new FakeToneLoudnessMeter { Answer = _ => new ToneLoudness(-30, -30) };
        await meter.MeasureAsync(RsToneLevelling.Body(quiet)!, TestContext.Current.CancellationToken);
        await meter.MeasureAsync(RsToneLevelling.Body(loud)!, TestContext.Current.CancellationToken);
        var converted = new Dictionary<string, DcRigPreset> { ["q"] = quiet, ["l"] = loud };
        var volumes = new Dictionary<string, float> { ["q"] = -12f, ["l"] = -17f };
        var levelling = new RsToneLevelling(meter) { InGameVolumes = true };

        var levelled = levelling.Level(converted, volumes, out _);

        // -29.1 LUFS in-game target - (-30) measured = +0.9 dB at the reference Volume, +5 dB
        // more at -17. The measured peak (-30 + 5.9 is over nothing) never caps the gain.
        Assert.Equal(0.9f, RsToneLevelling.TrailingGainDb(levelled["q"])!.Value, 3);
        Assert.Equal(5.9f, RsToneLevelling.TrailingGainDb(levelled["l"])!.Value, 3);
        // The game's tone ceiling is a peak limiter after the gain.
        var ceiling = levelled["l"].Modules[^1];
        Assert.Equal((DcRigTargetCatalog.Limiter, -1.7f), (ceiling.ModuleTypeId, ceiling.Params["ceilingDb"]));
        Assert.Equal(converted["l"].Modules.Count + 1, levelled["l"].Modules.Count);

        levelling.InGameVolumes = false;
        var editor = levelling.Level(converted, volumes, out _);
        Assert.NotEqual(5.9f, RsToneLevelling.TrailingGainDb(editor["l"])!.Value, 3);
        Assert.Equal(converted["l"].Modules.Count, editor["l"].Modules.Count);
    }

    private static DcRigPreset Tone(float ampGain) => new([
        new DcRigModule("amp", new Dictionary<string, float> { ["gain"] = ampGain }),
        new DcRigModule("gain", new Dictionary<string, float> { ["gainDb"] = 0f })
    ]);
}
