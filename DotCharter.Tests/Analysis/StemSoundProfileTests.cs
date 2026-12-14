using DotCharter.Analysis.Features;

namespace DotCharter.Tests.Analysis;

/// <summary>
///     The per-stretch sound summary for tone placement: a clean part reads less drive than the same part distorted and
///     the change is placed where it happens; a tremolo reads as modulation and a delayed repeat as echo with its delay;
///     kick and snare hits are told apart on a drum stem.
/// </summary>
public sealed class StemSoundProfileTests
{
    private const int Rate = AnalysisTestSignals.SampleRate;

    // #1860: the tone match reads its render with the sound-only analysis; it must read what the full one reads.
    [Fact]
    public void The_sound_only_analysis_reads_the_same_sound_as_the_full_one()
    {
        var ct = TestContext.Current.CancellationToken;
        var audio = CleanThenDistorted(8, 8);
        var full = StemAnalysis.Analyze(audio, Rate, ct: ct);
        var sound = StemSoundAnalysis.Analyze(audio, Rate, ct);

        foreach (var (from, to) in new[] { (0.0, 16000.0), (0.0, 8000.0), (8000.0, 16000.0), (3000.0, 5000.0) })
        {
            var a = full.SoundOf(from, to)!;
            var b = sound.SoundOf(from, to)!;
            Assert.Equal(a with { SpectrumDb = [] }, b with { SpectrumDb = [] });
            Assert.Equal(a.SpectrumDb, b.SpectrumDb);
        }
    }

    [Fact]
    public void A_clean_part_then_a_distorted_part_reads_more_drive_after_the_change()
    {
        var audio = CleanThenDistorted(8, 8);
        var stem = StemAnalysis.Analyze(audio, Rate, ct: TestContext.Current.CancellationToken);

        var clean = stem.SoundOf(0, 8000)!;
        var driven = stem.SoundOf(8000, 16000)!;

        Assert.True(driven.Drive >= clean.Drive + 0.3, $"clean {clean.Drive:F2}, distorted {driven.Drive:F2}");
        Assert.True(driven.BrightnessHz > clean.BrightnessHz, $"clean {clean.BrightnessHz:F0} Hz, distorted {driven.BrightnessHz:F0} Hz");
        Assert.InRange(stem.Sound.SharpestChangeMs(4000, 12000)!.Value, 7700, 8300);
    }

    [Fact]
    public void A_tremolo_reads_as_modulation_and_a_steady_note_does_not()
    {
        var steady = new float[8 * Rate];
        var tremolo = new float[8 * Rate];
        for (var s = 0.0; s < 8; s += 2)
        {
            AddHeld(steady, s, 147, 1.9, 0);
            AddHeld(tremolo, s, 147, 1.9, 5);
        }

        var ct = TestContext.Current.CancellationToken;
        var still = StemAnalysis.Analyze(steady, Rate, ct: ct).SoundOf(0, 8000)!;
        var wobble = StemAnalysis.Analyze(tremolo, Rate, ct: ct).SoundOf(0, 8000)!;

        Assert.True(still.Modulation <= 0.1, $"steady {still.Modulation:F2}");
        Assert.True(wobble.Modulation >= 0.5, $"tremolo {wobble.Modulation:F2}");
    }

    [Fact]
    public void A_delayed_repeat_reads_as_echo_with_its_delay()
    {
        var dry = new float[9 * Rate];
        var wet = new float[9 * Rate];
        for (var s = 0.5; s < 8; s += 1.5)
        {
            AnalysisTestSignals.AddPluck(dry, s, 110, 1.2);
            AnalysisTestSignals.AddPluck(wet, s, 110, 1.2);
            AnalysisTestSignals.AddPluck(wet, s + 0.3, 110, 1.0, 0.1f); // a repeat 10 dB down
        }

        var ct = TestContext.Current.CancellationToken;
        var none = StemAnalysis.Analyze(dry, Rate, ct: ct).SoundOf(0, 9000)!;
        var echo = StemAnalysis.Analyze(wet, Rate, ct: ct).SoundOf(0, 9000)!;

        Assert.True(none.Echo <= 0.2, $"dry {none.Echo:F2}");
        Assert.True(echo.Echo >= 0.8, $"wet {echo}");
        Assert.InRange(echo.EchoMs!.Value, 290, 380);
    }

    [Fact]
    public void Kicks_and_snares_are_told_apart_on_a_drum_stem()
    {
        var audio = new float[4 * Rate];
        foreach (var s in new[] { 0.5, 1.5, 2.5 }) AddKick(audio, s);
        foreach (var s in new[] { 1.0, 2.0, 3.0 }) AddSnare(audio, s);
        var stem = StemAnalysis.Analyze(audio, Rate, ct: TestContext.Current.CancellationToken);

        var hits = stem.DrumHits(0, 4000);

        Assert.Equal([DrumHitKind.Kick, DrumHitKind.Snare, DrumHitKind.Kick, DrumHitKind.Snare, DrumHitKind.Kick, DrumHitKind.Snare], hits.Select(h => h.Kind));
        Assert.All(hits.Zip(new[] { 500.0, 1000, 1500, 2000, 2500, 3000 }), p => Assert.InRange(p.First.TimeMs - p.Second, -15, 15));
    }

    /// <summary>Plucks every 0.5 s (A2 and D3 in turn), clean for <paramref name="cleanSeconds" />, then through hard clipping.</summary>
    internal static float[] CleanThenDistorted(int cleanSeconds, int distortedSeconds)
    {
        var clean = new float[(cleanSeconds + distortedSeconds) * Rate];
        var driven = new float[clean.Length];
        var i = 0;
        for (var s = 0.0; s < cleanSeconds + distortedSeconds; s += 0.5, i++)
            AnalysisTestSignals.AddPluck(s < cleanSeconds ? clean : driven, s, i % 2 == 0 ? 110 : 146.8, 0.5);
        for (var n = 0; n < clean.Length; n++) clean[n] += 0.3f * MathF.Tanh(12f * driven[n]);
        return clean;
    }

    /// <summary>A kick: a 55 Hz thump that falls fast.</summary>
    internal static void AddKick(float[] audio, double seconds)
    {
        var start = (int)(seconds * Rate);
        for (var n = 0; n < 0.4 * Rate && start + n < audio.Length; n++)
        {
            var t = (double)n / Rate;
            audio[start + n] += (float)(0.8 * Math.Exp(-t / 0.06) * Math.Sin(2 * Math.PI * 55 * t));
        }
    }

    /// <summary>A snare: 200 and 330 Hz body plus a little rattle, all short.</summary>
    internal static void AddSnare(float[] audio, double seconds)
    {
        var start = (int)(seconds * Rate);
        uint noise = 12345;
        for (var n = 0; n < 0.3 * Rate && start + n < audio.Length; n++)
        {
            var t = (double)n / Rate;
            noise = noise * 1664525 + 1013904223;
            var rattle = (noise >> 8) / (double)(1 << 24) - 0.5;
            var body = Math.Sin(2 * Math.PI * 200 * t) + 0.6 * Math.Sin(2 * Math.PI * 330 * t);
            audio[start + n] += (float)(Math.Exp(-t / 0.04) * (0.4 * body + 0.3 * rattle));
        }
    }

    // A held note (four partials, no decay), with an optional tremolo in Hz at half depth.
    private static void AddHeld(float[] audio, double seconds, double hz, double length, double tremoloHz)
    {
        var start = (int)(seconds * Rate);
        for (var n = 0; n < length * Rate && start + n < audio.Length; n++)
        {
            var t = (double)n / Rate;
            var gain = Math.Min(1, t / 0.005) * (tremoloHz > 0 ? 0.75 + 0.25 * Math.Sin(2 * Math.PI * tremoloHz * t) : 1);
            var v = Math.Sin(2 * Math.PI * hz * t) + 0.5 * Math.Sin(4 * Math.PI * hz * t) + 0.3 * Math.Sin(6 * Math.PI * hz * t);
            audio[start + n] += (float)(0.25 * gain * v);
        }
    }
}
