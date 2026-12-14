using DotCharter.Services.Audio.Dsp.Tones;
using DotCharter.Tests.Services.Editing.Proposals;

namespace DotCharter.Tests.Services.Audio.Dsp.Tones;

/// <summary>A tone clip from a bar range of the chart (#1604): the clip is as long as the bars and its notes start where the chart has them.</summary>
public sealed class ToneClipChartRangeTests
{
    // The fixture's grid: 4 beats of 500 ms per measure, so measures 2 to 4 are 2000 to 8000 ms.
    private const double Start = 2000;
    private const double End = 8000;

    [Fact]
    public void Bars_two_to_four_give_the_charts_notes_of_those_bars_at_their_own_offsets()
    {
        var f = new ChartProposalFixture();

        var range = ToneClipChartNotes.Collect(f.Arrangement, f.Level, f.Project.Beats, Start, End);

        var expected = f.Level.Notes.Select(n => n.Position.DoubleValue * 500.0)
            .Concat(f.Level.Chords.SelectMany(c => c.ChordNotes.Select(_ => c.Position.DoubleValue * 500.0)))
            .Where(ms => ms is >= Start and < End)
            .Select(ms => ms - Start)
            .Order()
            .ToList();
        Assert.NotEmpty(expected);
        Assert.Equal(expected, range.Notes.Select(n => n.OnsetMs));
        Assert.All(range.Notes, n => Assert.InRange(n.OnsetMs, 0, End - Start - 1));
        Assert.Equal(6.0, range.Seconds, 3);
    }

    [Fact]
    public void The_clip_is_exactly_as_long_as_the_bars_and_silent_until_the_first_note()
    {
        var notes = new[] { new ToneClipNote(1000, 45, 500) };

        var mono = ToneClipSignal.FromNotes(notes, 6.0);

        Assert.Equal(6 * ToneClipSignal.SampleRate, mono.Length);
        var onset = ToneClipSignal.SampleRate; // 1000 ms
        Assert.All(mono.Take(onset), v => Assert.Equal(0f, v));
        Assert.Contains(mono.Skip(onset).Take(2000), v => Math.Abs(v) > 0.01f);
    }

    [Fact]
    public void The_source_built_from_the_range_is_a_chart_source_of_the_bars_length()
    {
        var f = new ChartProposalFixture();
        var range = ToneClipChartNotes.Collect(f.Arrangement, f.Level, f.Project.Beats, Start, End);

        var source = ToneClipSource.FromChart(range, "bars 2 to 4");

        Assert.Equal(ToneClipSourceKind.Chart, source.Kind);
        Assert.Equal((int)(6.0 * source.SampleRate), source.Mono.Length);
    }
}
