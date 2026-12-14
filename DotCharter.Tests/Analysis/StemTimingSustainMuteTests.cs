using DotCharter.Analysis.Features;

namespace DotCharter.Tests.Analysis;

/// <summary>
///     The pure halves of three stem checks on synthetic data: a measure whose notes share one offset is told from a
///     single note that is off; held notes of known lengths read back those lengths; and two dead hits (noise bursts)
///     among pitched plucks are found, with no pitched pluck taken for one.
/// </summary>
public sealed class StemTimingSustainMuteTests
{
    private const int Rate = AnalysisTestSignals.SampleRate;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void A_measure_sharing_one_offset_is_the_beat_map_and_a_single_off_note_is_the_note()
    {
        List<StemTimedNote> notes =
        [
            new(0, 1, 3), new(500, 1, -4), new(1000, 1, 2), new(1500, 1, 5),
            new(2000, 2, 31), new(2500, 2, 28), new(3000, 2, 33), new(3500, 2, 30),
            new(4000, 3, 1), new(4500, 3, 35), new(5000, 3, -2), new(5500, 3, 4),
            new(6000, 4, 30), new(6500, 4, 75), new(7000, 4, 29), new(7500, 4, 31)
        ];

        var timing = StemTimingCheck.Classify(notes, 20);

        Assert.Equal([2, 4], timing.Measures.Select(m => m.Measure));
        Assert.InRange(timing.Measures[0].MedianOffsetMs, 29, 32);
        Assert.All(timing.Kinds.Take(4), k => Assert.Equal(StemTimingKind.Ok, k));
        Assert.All(timing.Kinds.Skip(4).Take(4), k => Assert.Equal(StemTimingKind.Bar, k));
        Assert.Equal([StemTimingKind.Ok, StemTimingKind.Note, StemTimingKind.Ok, StemTimingKind.Ok], timing.Kinds.Skip(8).Take(4));
        // In a shifted measure a note off from the shared offset is still the note's own.
        Assert.Equal([StemTimingKind.Bar, StemTimingKind.Note, StemTimingKind.Bar, StemTimingKind.Bar], timing.Kinds.Skip(12));

        var summary = StemTimingCheck.Summarize([-30, -25, 0, 5, 40], 20);
        Assert.Equal((5, 2, 1, 0.0), (summary.Plucks, summary.Early, summary.Late, summary.MedianOffsetMs));
    }

    [Theory]
    [InlineData(0.4)]
    [InlineData(0.8)]
    [InlineData(1.3)]
    public void A_held_note_rings_for_its_known_length(double seconds)
    {
        var audio = new float[4 * Rate];
        AddHeld(audio, 0.5, StemPitchTrack.Hz(45), seconds);
        var stem = StemAnalysis.Analyze(audio, Rate, ct: Ct);

        var end = StemSustain.RingEndMs(stem.Pitch, 500, 45, 3500);

        Assert.NotNull(end);
        Assert.InRange(end.Value - 500, seconds * 1000 - 40, seconds * 1000 + 40);
        var next = 400 + seconds * 1000;
        Assert.Equal(next, StemSustain.RingEndMs(stem.Pitch, 500, 45, next)); // the next note ends it first
        Assert.Null(StemSustain.RingEndMs(stem.Pitch, 500, 52, 3500)); // the stem does not play E3 there
    }

    [Fact]
    public void Two_dead_hits_are_found_and_no_pitched_pluck_is_taken_for_one()
    {
        var audio = new float[7 * Rate];
        double[] pitched = [0.5, 1.5, 3.5, 4.5];
        int[] midis = [40, 45, 38, 47];
        double[] lengths = [1.0, 0.9, 1.0, 1.5];
        // Each pluck rings into the next or fades out (a 0.25 s decay) so its end adds no click; the dead hits sit in silence.
        for (var i = 0; i < pitched.Length; i++) AnalysisTestSignals.AddPluck(audio, pitched[i], StemPitchTrack.Hz(midis[i]), lengths[i]);
        AddDeadHit(audio, 2.5, 1, 0.25f);
        AddDeadHit(audio, 3.0, 2, 0.25f);
        var stem = StemAnalysis.Analyze(audio, Rate, ct: Ct);

        var hits = StemMuteFinder.Find(stem, [new StemMuteChartNote(500, false), new StemMuteChartNote(2510, false)], 0, 7000);

        Assert.True(hits.Count == 2, string.Join("; ", hits.Select(h => $"{h.Ms:0} {h.Strength:0.00} {h.Note}")));
        Assert.InRange(hits[0].Ms, 2480, 2520);
        Assert.InRange(hits[1].Ms, 2980, 3020);
        Assert.Equal(1, hits[0].Note);
        Assert.Null(hits[1].Note);
        Assert.All(pitched, p => Assert.True(StemMuteFinder.HasStablePitch(stem, p * 1000), $"pluck at {p} s"));
    }

    /// <summary>A held bass-like note: a sharp attack, four partials, a slow decay and a 5 ms release at <paramref name="seconds" />.</summary>
    internal static void AddHeld(float[] buffer, double startSeconds, double hz, double seconds, float amplitude = 0.3f)
    {
        double[] partials = [1.0, 0.45, 0.28, 0.15];
        var start = (int)(startSeconds * Rate);
        var length = Math.Min((int)(seconds * Rate), buffer.Length - start);
        var release = (int)(0.005 * Rate);
        for (var n = 0; n < length; n++)
        {
            var t = (double)n / Rate;
            var envelope = Math.Exp(-t / 3.0) * Math.Min(1, t / 0.002) * Math.Min(1, (length - n) / (double)release);
            var sample = 0.0;
            for (var h = 0; h < partials.Length; h++) sample += partials[h] * Math.Sin(2 * Math.PI * hz * (h + 1) * t);
            buffer[start + n] += (float)(amplitude * envelope * sample);
        }
    }

    /// <summary>A dead (fret-hand muted) hit: a seeded noise burst that dies within about 40 ms.</summary>
    internal static void AddDeadHit(float[] buffer, double startSeconds, int seed, float amplitude = 0.5f)
    {
        var random = new Random(seed);
        var start = (int)(startSeconds * Rate);
        var length = Math.Min((int)(0.06 * Rate), buffer.Length - start);
        for (var n = 0; n < length; n++)
        {
            var t = (double)n / Rate;
            buffer[start + n] += (float)(amplitude * Math.Exp(-t / 0.01) * (random.NextDouble() * 2 - 1));
        }
    }
}
