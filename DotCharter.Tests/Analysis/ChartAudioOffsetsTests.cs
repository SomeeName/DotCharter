using DotCharter.Analysis.Features;

namespace DotCharter.Tests.Analysis;

/// <summary>
///     The chart-vs-audio shift is found by search: an uneven pattern 1.5 s (or 12 s) late reads 1.5 s (12 s), a pattern
///     that repeats every beat is ambiguous (no match, never 0 ms) unless the previous shift picks one, and onsets that do
///     not match the chart at any shift are no match.
/// </summary>
public sealed class ChartAudioOffsetsTests
{
    /// <summary>An uneven rhythm: 40 onsets with gaps of 125 to 500 ms that do not repeat.</summary>
    public static List<double> Uneven(double startMs, int count = 40)
    {
        var times = new List<double> { startMs };
        var state = 7u;
        for (var i = 1; i < count; i++)
        {
            state = state * 1103515245u + 12345u;
            times.Add(times[^1] + 125 * (1 + (state >> 16) % 4));
        }

        return times;
    }

    [Theory]
    [InlineData(1500.0)]
    [InlineData(-800.0)]
    [InlineData(12000.0)]
    public void An_uneven_pattern_reads_its_shift(double shiftMs)
    {
        var chart = Uneven(20_000);
        var audio = chart.Select(c => c + shiftMs + 2).ToList();

        var match = ChartAudioOffsets.Match(chart, audio, 15_000);

        Assert.NotNull(match.OffsetMs);
        Assert.InRange(match.OffsetMs.Value, shiftMs - 5, shiftMs + 5);
        Assert.False(match.Ambiguous);
        Assert.True(match.Confidence > 0.5, $"confidence {match.Confidence}");
    }

    [Fact]
    public void A_pattern_that_repeats_every_beat_is_ambiguous_not_zero()
    {
        var chart = Enumerable.Range(0, 32).Select(i => 10_000 + i * 500.0).ToList();
        var audio = chart.Select(c => c + 1500).ToList();

        var match = ChartAudioOffsets.Match(chart, audio, 5000);
        var followed = ChartAudioOffsets.Match(chart, audio, 5000, hintMs: 1490);

        Assert.Null(match.OffsetMs);
        Assert.True(match.Ambiguous);
        Assert.Contains(match.Candidates, c => Math.Abs(c - 1500) < 5);
        Assert.True(followed.Followed);
        Assert.Equal(1500, followed.OffsetMs!.Value, 3);
    }

    [Fact]
    public void Onsets_that_match_the_chart_at_no_shift_are_no_match()
    {
        var chart = Uneven(5000, 20);
        var audio = Enumerable.Range(0, 30).Select(i => 3000 + i * 377.0).ToList();

        var match = ChartAudioOffsets.Match(chart, audio, 5000);

        Assert.Null(match.OffsetMs);
        Assert.False(match.Followed);
    }

    [Fact]
    public void Nearest_finds_the_closest_onset_within_reach()
    {
        double[] audio = [100, 200, 300];

        Assert.Equal(200, ChartAudioOffsets.Nearest(audio, 230, 40));
        Assert.Null(ChartAudioOffsets.Nearest(audio, 250, 40));
    }
}
