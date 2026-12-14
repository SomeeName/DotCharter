using DotCharter.UI.Editing.Tempo;

namespace DotCharter.Tests.UI.Editing.Tempo;

/// <summary>
///     #1513: hovering a beat line names the beat, its tempo and its time signature, and only a pointer close to the
///     line hovers it.
/// </summary>
public class BeatLineHoverTests
{
    // Two 3/4 bars at 120 BPM (500 ms a beat), the fifth beat stepped to 150.
    private static List<BeatMarker> Beats()
    {
        var beats = new List<BeatMarker>();
        for (var i = 0; i < 6; i++)
        {
            beats.Add(new BeatMarker
            {
                Time = i * 500.0, Bpm = i >= 4 ? 150 : 120, BeatsInMeasure = 3, NoteDenominator = 4, IsMeasure = i % 3 == 0
            });
        }

        return beats;
    }

    [Theory]
    [InlineData(1000, 1.0, 2)]
    [InlineData(1005, 1.0, 2)]
    [InlineData(1007, 1.0, -1)]
    [InlineData(1020, 0.25, 2)]
    [InlineData(1030, 0.25, -1)]
    [InlineData(-3, 1.0, 0)]
    [InlineData(2503, 1.0, 5)]
    [InlineData(260, 1.0, -1)]
    public void Only_a_pointer_near_a_line_hovers_it(double timeMs, double pixelsPerMs, int expected) =>
        Assert.Equal(expected, BeatLineHover.BeatAt(Beats(), timeMs, pixelsPerMs));

    [Fact]
    public void The_chip_names_the_beat_its_tempo_and_its_time_signature()
    {
        var beats = Beats();
        beats[4].Bpm = 172.34;

        Assert.Equal("M2.2 · 172.3 BPM · 3/4", BeatLineHover.Text(beats, 4));
        Assert.Equal("M1.1 · 120 BPM · 3/4", BeatLineHover.Text(beats, 0));
    }

    [Fact]
    public void The_lane_keeps_the_hovered_line_and_follows_an_edit_to_it()
    {
        var beats = Beats();
        var lane = new TempoLane();

        lane.HoverLine(beats, 4);
        Assert.Equal(4, lane.HoveredLine);
        Assert.Equal(2000, lane.HoveredLineMs);
        Assert.Equal("M2.2 · 150 BPM · 3/4", lane.HoveredLineText);

        beats[4].Bpm = 160;
        lane.HoverLine(beats, 4);
        Assert.Equal("M2.2 · 160 BPM · 3/4", lane.HoveredLineText);

        lane.HoverLine(beats, -1);
        Assert.Equal(-1, lane.HoveredLine);
        Assert.Empty(lane.HoveredLineText);
    }
}
