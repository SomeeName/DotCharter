using DotCharter.Services.Audio.Coordination;
using DotCharter.Tone.Audio.Dsp.Loudness;

namespace DotCharter.Tests.Services.Audio.Coordination;

/// <summary>
///     Levelling a song's tones (#1598): two tones 6 dB apart report the gap, and the suggested Volumes bring them
///     within 1 dB as the game plays them (Volume inverted, 1 dB per dB, see <see cref="RsToneLoudnessPolicy" />).
/// </summary>
public sealed class ToneLevelPlanTests
{
    private static ToneLevelInput Tone(string key, double lufs, float volumeDb = -12f) =>
        new(key, volumeDb, new ToneLoudness(lufs, lufs + 12) { TruePeakDbtp = lufs + 12.5 });

    [Fact]
    public void Two_tones_6_dB_apart_report_the_gap_and_a_change_that_brings_them_within_1_dB()
    {
        var plan = ToneLevelPlan.For([Tone("clean", -27), Tone("lead", -21)]);

        Assert.Equal(6, plan.SpreadDb, 1);
        var clean = plan.Tones.Single(t => t.Key == "clean");
        var lead = plan.Tones.Single(t => t.Key == "lead");
        Assert.Equal((3.0, -3.0), (clean.ChangeDb, lead.ChangeDb));
        // The quiet tone gets the more negative (louder) Volume.
        Assert.True(clean.SuggestedVolumeDb < clean.VolumeDb && lead.SuggestedVolumeDb > lead.VolumeDb);
        // Played back through the game's model at the suggested Volumes, the gap is gone.
        var after = Math.Abs(ToneLevelPlan.Level(-27, clean.SuggestedVolumeDb) - ToneLevelPlan.Level(-21, lead.SuggestedVolumeDb));
        Assert.True(after <= 1, $"the tones are still {after:0.0} dB apart");
        Assert.True(plan.SpreadAfterDb <= 1);
        Assert.Equal(-14.5, clean.TruePeakDbtp);
    }

    [Fact]
    public void The_volume_counts_and_a_level_song_needs_no_change()
    {
        // 6 dB quieter chain, but a Volume 6 dB more negative: they already play level.
        var plan = ToneLevelPlan.For([Tone("a", -27, -18f), Tone("b", -21, -12f)]);

        Assert.Equal(0, plan.SpreadDb, 1);
        Assert.All(plan.Tones, t => Assert.Equal(t.VolumeDb, t.SuggestedVolumeDb));
    }

    [Fact]
    public void A_change_past_the_loudest_volume_is_clamped_and_reported_as_still_apart()
    {
        var plan = ToneLevelPlan.For([Tone("whisper", -70, -30f), Tone("loud", -20, -30f)]);

        var whisper = plan.Tones.Single(t => t.Key == "whisper");
        Assert.True(whisper.SuggestedVolumeDb >= RsToneLoudnessPolicy.InGameLoudestVolumeDb);
        Assert.True(plan.SpreadAfterDb > 1);
    }

    [Fact]
    public void A_silent_chain_is_left_out()
    {
        var plan = ToneLevelPlan.For([Tone("a", -24), new ToneLevelInput("mute", -12f, new ToneLoudness(double.NegativeInfinity, double.NegativeInfinity))]);

        Assert.Equal(["a"], plan.Tones.Select(t => t.Key));
    }
}
