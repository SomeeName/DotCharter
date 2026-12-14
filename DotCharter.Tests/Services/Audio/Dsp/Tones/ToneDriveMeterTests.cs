using DotCharter.Services.Audio.Dsp.Tones;
using static DotCharter.Tests.Services.Audio.Dsp.Tones.GameToneClips;

namespace DotCharter.Tests.Services.Audio.Dsp.Tones;

/// <summary>
///     Drive on real game audio. The fixtures are three short pieces of two takes the real game made of the stock
///     riff (<c>measure_game_tone</c>, 4 s): the quiet start of a take, before the game switched to the requested tone,
///     the project's clean tone, and its driven one. Each starts at a known time of the riff, so the dry riff from the
///     same time is what went in. The old frame-by-frame drive read exactly 0.5 on every one of them.
/// </summary>
public sealed class ToneDriveMeterTests
{
    private static readonly float[] Riff = ToneClipSignal.Riff(4);

    [Fact]
    public void Real_game_takes_read_clean_and_driven_apart()
    {
        var before = DriveOf("game-take-before-switch.wav", 0.05);
        var clean = DriveOf("game-take-clean.wav", 2.55);
        var driven = DriveOf("game-take-driven.wav", 3.10);

        Assert.True(before < 0.15, $"before the switch {before}");
        Assert.True(clean > before + 0.1, $"before {before}, clean {clean}");
        Assert.True(driven > clean + 0.3, $"clean {clean}, driven {driven}");
        Assert.True(driven > 0.7, $"driven {driven}");
    }

    [Fact]
    public void The_dry_clip_reads_clean_and_a_hard_clipper_reads_driven()
    {
        var di = Plucks();

        Assert.Equal(0, ToneDriveMeter.Measure(di, Scale(di, 0.25f), Rate));
        Assert.True(ToneDriveMeter.Measure(di, Drive(di), Rate) > 0.3, $"{ToneDriveMeter.Measure(di, Drive(di), Rate)}");
    }

    [Fact]
    public void A_take_that_trails_the_clip_by_the_games_latency_reads_the_same()
    {
        var di = Plucks();
        var late = new float[di.Length];
        Array.Copy(di, 0, late, Rate / 25, di.Length - Rate / 25);

        Assert.True(ToneDriveMeter.Measure(di, late, Rate) < 0.05, $"{ToneDriveMeter.Measure(di, late, Rate)}");
    }

    [Fact]
    public void A_clip_too_short_or_silent_cannot_tell()
    {
        var di = Plucks();

        Assert.Null(ToneDriveMeter.Measure(di.AsSpan(0, Rate / 10), di.AsSpan(0, Rate / 10), Rate));
        Assert.Null(ToneDriveMeter.Measure(di, new float[di.Length], Rate));
    }

    private static double DriveOf(string fixture, double fromSeconds)
    {
        var take = ReadFixture(fixture);
        var dry = Riff.AsSpan((int)Math.Round(fromSeconds * ToneClipSignal.SampleRate), take.Length);
        return ToneDriveMeter.Measure(dry, take, ToneClipSignal.SampleRate) ?? double.NaN;
    }
}
