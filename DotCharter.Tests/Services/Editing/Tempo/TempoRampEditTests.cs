namespace DotCharter.Tests.Services.Editing.Tempo;

/// <summary>
///     #1476: Tempo map ▸ Tempo ramp writes one tempo per beat between two beats, gliding over the music from the tempo
///     at the start to the target, moves only the beats inside the range, and plays the beats after it at the target.
/// </summary>
public sealed class TempoRampEditTests
{
    /// <summary>Six 4/4 measures at 120 BPM: a beat every 500 ms, a bar line every fourth beat.</summary>
    private static List<BeatMarker> Grid()
    {
        var beats = new List<BeatMarker>();
        for (var i = 0; i < 24; i++)
            beats.Add(new BeatMarker { Time = i * 500, Bpm = 120, BeatsInMeasure = 4, NoteDenominator = 4, IsMeasure = i % 4 == 0 });
        return beats;
    }

    [Fact]
    public void An_accelerando_writes_one_tempo_per_beat_and_plays_on_at_the_target()
    {
        var beats = Grid();

        Assert.True(TempoRampEdit.Apply(beats, 4, 12, 140, new TempoService()));

        for (var i = 4; i < 12; i++) Assert.Equal(120 + 20.0 * (i - 4) / 8, beats[i].Bpm, 9);
        Assert.All(beats.Skip(12), b => Assert.Equal(140, b.Bpm));
        for (var i = 0; i <= 4; i++) Assert.Equal(i * 500.0, beats[i].Time, 9);
        for (var i = 5; i < beats.Count; i++)
            Assert.Equal(beats[i - 1].Time + 60000.0 / beats[i - 1].Bpm, beats[i].Time, 9);
        Assert.True(beats[12].Time < 12 * 500.0);
    }

    [Fact]
    public void A_ritardando_slows_down_to_the_target()
    {
        var beats = Grid();

        Assert.True(TempoRampEdit.Apply(beats, 0, 4, 80, new TempoService()));

        Assert.Equal([120, 110, 100, 90, 80], beats.Take(5).Select(b => b.Bpm));
        Assert.Equal(500 + 60000.0 / 110 + 60000.0 / 100 + 60000.0 / 90, beats[4].Time, 9);
    }

    /// <summary>#1513: "M2 at 80 to M4 at 120" in one edit: the start beat takes the start tempo, the beats before it stay.</summary>
    [Fact]
    public void A_start_tempo_starts_the_ramp_there()
    {
        var beats = Grid();

        Assert.True(TempoRampEdit.Apply(beats, 4, 12, 120, new TempoService(), startBpm: 80));

        for (var i = 4; i < 12; i++) Assert.Equal(80 + 40.0 * (i - 4) / 8, beats[i].Bpm, 9);
        Assert.All(beats.Take(4), b => Assert.Equal(120, b.Bpm));
        for (var i = 0; i <= 4; i++) Assert.Equal(i * 500.0, beats[i].Time, 9);
        Assert.Equal(2000 + 60000.0 / 80, beats[5].Time, 9);
        Assert.All(beats.Skip(12), b => Assert.Equal(120, b.Bpm));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1000)]
    [InlineData(double.NaN)]
    public void A_start_tempo_out_of_range_changes_nothing(double startBpm)
    {
        var beats = Grid();
        var before = beats.Select(b => (b.Time, b.Bpm)).ToList();

        Assert.False(TempoRampEdit.Apply(beats, 4, 12, 140, new TempoService(), startBpm));

        Assert.Equal(before, beats.Select(b => (b.Time, b.Bpm)));
    }

    [Fact]
    public void An_anchor_inside_the_range_follows_the_ramp()
    {
        var beats = Grid();
        beats[6].IsAnchor = true;

        TempoRampEdit.Apply(beats, 4, 12, 140, new TempoService());

        Assert.False(beats[6].IsAnchor);
        Assert.Equal(beats[5].Time + 60000.0 / beats[5].Bpm, beats[6].Time, 9);
    }

    [Theory]
    [InlineData(4, 4, 140)]
    [InlineData(8, 4, 140)]
    [InlineData(4, 30, 140)]
    [InlineData(4, 12, 0)]
    [InlineData(-1, 12, 140)]
    public void A_range_or_tempo_it_cannot_ramp_changes_nothing(int start, int end, double target)
    {
        var beats = Grid();

        Assert.False(TempoRampEdit.Apply(beats, start, end, target, new TempoService()));
        Assert.All(beats, b => Assert.Equal(120, b.Bpm));
    }

    [Theory]
    [InlineData(1, 1, 0)]
    [InlineData(2, 1, 4)]
    [InlineData(4, 3, 14)]
    [InlineData(6, 4, 23)]
    [InlineData(7, 1, -1)]
    [InlineData(2, 5, -1)]
    [InlineData(0, 1, -1)]
    public void A_measure_and_beat_name_one_beat_of_the_grid(int measure, int beat, int expected) =>
        Assert.Equal(expected, TempoRampEdit.BeatIndexOf(Grid(), measure, beat));

    [Fact]
    public void A_beat_names_its_measure_and_beat()
    {
        Assert.Equal((4, 3), TempoRampEdit.MeasureAndBeatOf(Grid(), 14));
        var pickup = Grid();
        pickup[0].IsMeasure = false;
        Assert.Null(TempoRampEdit.MeasureAndBeatOf(pickup, 0));
    }

    [Theory]
    [InlineData(2000, 6000, 4, 12)]
    [InlineData(2100, 5900, 4, 12)]
    [InlineData(2600, 2600, 4, 8)]
    [InlineData(0, 0, 0, 4)]
    public void A_selection_or_the_playhead_picks_the_beats_to_ramp_between(double startMs, double endMs, int start, int end) =>
        Assert.Equal((start, end), TempoRampEdit.RangeAround(Grid(), startMs, endMs));
}
