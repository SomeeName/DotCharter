using DotCharter.Services.Audio.Dsp.Tones;
using static DotCharter.Tests.Services.Audio.Dsp.Tones.GameToneClips;

namespace DotCharter.Tests.Services.Audio.Dsp.Tones;

/// <summary>
///     <see cref="GameToneSwitch" /> on the real game takes (the stock riff): the quiet path the game played before the
///     requested tone switched in is found as such, the clean and driven tones are not, and a take made of the quiet path
///     followed by the clean tone is cut where the clean tone starts.
/// </summary>
public sealed class GameToneSwitchTests
{
    private static readonly float[] Riff = ToneClipSignal.Riff(4);

    [Fact]
    public void The_real_quiet_path_never_switches_and_the_real_tones_start_at_once()
    {
        Assert.Null(Find("game-take-before-switch.wav", 0.05));
        Assert.Equal(0, Find("game-take-clean.wav", 2.55));
        Assert.Equal(0, Find("game-take-driven.wav", 3.10));
    }

    [Fact]
    public void A_real_quiet_stretch_followed_by_the_real_clean_tone_is_cut_where_the_tone_starts()
    {
        var before = ReadFixture("game-take-before-switch.wav");
        var clean = ReadFixture("game-take-clean.wav");
        float[] take = [.. before, .. clean];
        float[] dry = [.. Dry(0.05, before.Length), .. Dry(2.55, clean.Length)];

        var from = GameToneSwitch.Find(dry, take, Rate);

        // The switch window is left out as well: the tone is taken from the window after it.
        Assert.Equal(before.Length + (int)(GameToneSwitch.WindowSeconds * Rate), from);
    }

    [Fact]
    public void A_linear_tone_at_the_quiet_paths_level_is_still_told_apart_when_it_drives()
    {
        var di = Plucks(2);
        // Hard drive, then turned down to the quiet path's level.
        var driven = Drive(di);
        var gain = (float)(Rms(di) / Rms(driven) * Math.Pow(10, GameToneSwitch.QuietPathGainDb / 20));

        Assert.Equal(0, GameToneSwitch.Find(di, Scale(driven, gain), Rate));
    }

    private static int? Find(string fixture, double fromSeconds)
    {
        var take = ReadFixture(fixture);
        return GameToneSwitch.Find(Dry(fromSeconds, take.Length), take, Rate);
    }

    private static float[] Dry(double fromSeconds, int length) => Riff.AsSpan((int)Math.Round(fromSeconds * Rate), length).ToArray();

    private static double Rms(float[] x) => Math.Sqrt(x.Average(v => (double)v * v));
}
