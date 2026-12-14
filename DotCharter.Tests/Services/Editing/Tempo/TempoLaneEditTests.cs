namespace DotCharter.Tests.Services.Editing.Tempo;

/// <summary>
///     #1488: the tempo lane's edit. A tempo point's tempo runs to the next point, constant or gliding; anchors never
///     move; "Keep later beats in place" holds the next point and everything after it.
/// </summary>
public sealed class TempoLaneEditTests
{
    /// <summary>Eight 4/4 measures at 120 BPM (a beat every 500 ms), with a tempo change to 150 on beat 16.</summary>
    private static List<BeatMarker> Grid()
    {
        var beats = new List<BeatMarker>();
        var time = 0.0;
        for (var i = 0; i < 32; i++)
        {
            var bpm = i < 16 ? 120.0 : 150.0;
            beats.Add(new BeatMarker { Time = time, Bpm = bpm, BeatsInMeasure = 4, NoteDenominator = 4, IsMeasure = i % 4 == 0 });
            time += 60000.0 / bpm;
        }

        return beats;
    }

    private static double[] Times(IEnumerable<BeatMarker> beats) => [.. beats.Select(b => b.Time)];

    [Fact]
    public void The_points_are_beat_zero_and_each_tempo_change()
    {
        var points = TempoPoints.Find(Grid());

        Assert.Equal([0, 16], points.Select(p => p.Beat));
        Assert.Equal([120.0, 150.0], points.Select(p => p.Bpm));
        Assert.All(points, p => Assert.Equal(TempoTransition.Constant, p.Transition));
    }

    [Fact]
    public void A_ramp_made_by_the_tempo_ramp_dialog_is_a_progressive_point_and_its_end()
    {
        var beats = Grid();
        Assert.True(TempoRampEdit.Apply(beats, 4, 12, 140, new TempoService()));

        var points = TempoPoints.Find(beats);

        Assert.Equal(TempoTransition.Progressive, TempoPoints.At(points, 4)!.Value.Transition);
        Assert.Equal(140, TempoPoints.At(points, 12)!.Value.Bpm, 9);
        Assert.DoesNotContain(points, p => p.Beat is > 4 and < 12);
    }

    [Fact]
    public void Raising_a_point_retimes_its_segment_and_slides_the_rest_keeping_their_spacing()
    {
        var beats = Grid();
        var before = Times(beats);

        Assert.True(TempoLaneEdit.SetTempo(beats, 0, 160, TempoTransition.Constant, keepLaterBeats: false));

        for (var i = 0; i < 16; i++) Assert.Equal(160, beats[i].Bpm, 9);
        Assert.Equal(16 * 60000.0 / 160, beats[16].Time, 6);
        var shift = beats[16].Time - before[16];
        for (var i = 17; i < 32; i++)
        {
            Assert.Equal(before[i] + shift, beats[i].Time, 6);
            Assert.Equal(150, beats[i].Bpm, 9);
        }
    }

    [Fact]
    public void An_anchor_after_the_point_never_moves_and_nothing_after_it_does()
    {
        var beats = Grid();
        beats[8].IsAnchor = true;
        var before = Times(beats);

        Assert.True(TempoLaneEdit.SetTempo(beats, 0, 100, TempoTransition.Constant, keepLaterBeats: false));

        for (var i = 8; i < 32; i++) Assert.Equal(before[i], beats[i].Time, 9);
        Assert.Equal(0, beats[0].Time, 9);
        for (var i = 1; i < 8; i++) Assert.Equal(i * 500.0, beats[i].Time, 6);
    }

    [Fact]
    public void An_anchor_after_the_next_point_holds_and_the_beats_before_it_are_fitted()
    {
        var beats = Grid();
        beats[24].IsAnchor = true;
        var before = Times(beats);

        Assert.True(TempoLaneEdit.SetTempo(beats, 0, 130, TempoTransition.Constant, keepLaterBeats: false));

        for (var i = 24; i < 32; i++) Assert.Equal(before[i], beats[i].Time, 9);
        for (var i = 17; i < 24; i++) Assert.True(beats[i].Time > beats[i - 1].Time);
        Assert.Equal(16 * 60000.0 / 130, beats[16].Time, 6);
    }

    [Fact]
    public void Keep_later_beats_in_place_holds_the_next_point_and_glides_to_fit()
    {
        var beats = Grid();
        var before = Times(beats);

        Assert.True(TempoLaneEdit.SetTempo(beats, 0, 110, TempoTransition.Constant, keepLaterBeats: true));

        for (var i = 16; i < 32; i++) Assert.Equal(before[i], beats[i].Time, 6);
        Assert.Equal(110, beats[0].Bpm, 9);
        Assert.True(beats[15].Bpm > 110);
        Assert.Equal(TempoTransition.Progressive, TempoPoints.TransitionAt(beats, 0));
    }

    [Fact]
    public void Without_keep_later_beats_the_next_point_moves()
    {
        var beats = Grid();
        var before = Times(beats);

        Assert.True(TempoLaneEdit.SetTempo(beats, 0, 110, TempoTransition.Constant, keepLaterBeats: false));

        Assert.NotEqual(before[16], beats[16].Time, 3);
    }

    [Fact]
    public void Switching_a_segment_to_progressive_glides_into_the_next_point_and_back()
    {
        var beats = Grid();

        Assert.True(TempoLaneEdit.SetTempo(beats, 0, 120, TempoTransition.Progressive, keepLaterBeats: false));

        Assert.Equal(TempoTransition.Progressive, TempoPoints.TransitionAt(beats, 0));
        for (var i = 1; i < 16; i++) Assert.True(beats[i].Bpm > beats[i - 1].Bpm);
        Assert.Equal(150, beats[16].Bpm, 9);
        Assert.Equal([0, 16], TempoPoints.Find(beats).Select(p => p.Beat));

        Assert.True(TempoLaneEdit.SetTempo(beats, 0, 120, TempoTransition.Constant, keepLaterBeats: false));

        Assert.Equal(TempoTransition.Constant, TempoPoints.TransitionAt(beats, 0));
        for (var i = 0; i < 16; i++) Assert.Equal(120, beats[i].Bpm, 9);
        Assert.Equal(8000, beats[16].Time, 6);
    }

    [Fact]
    public void Changing_the_end_of_a_ramp_moves_the_glide_into_it()
    {
        var beats = Grid();
        Assert.True(TempoLaneEdit.SetTempo(beats, 0, 120, TempoTransition.Progressive, keepLaterBeats: false));

        Assert.True(TempoLaneEdit.SetTempo(beats, 16, 180, TempoTransition.Constant, keepLaterBeats: false));

        Assert.Equal(120, beats[0].Bpm, 9);
        Assert.Equal(120 + 60.0 * 15 / 16, beats[15].Bpm, 9);
        Assert.Equal(180, beats[16].Bpm, 9);
    }

    [Fact]
    public void Deleting_a_point_hands_its_segment_the_tempo_before_it()
    {
        var beats = Grid();

        Assert.True(TempoLaneEdit.DeletePoint(beats, 16, keepLaterBeats: false));

        Assert.All(beats, b => Assert.Equal(120, b.Bpm, 9));
        for (var i = 0; i < 32; i++) Assert.Equal(i * 500.0, beats[i].Time, 6);
        Assert.False(TempoLaneEdit.DeletePoint(beats, 0, keepLaterBeats: false));
    }

    [Fact]
    public void A_tempo_out_of_range_changes_nothing()
    {
        var beats = Grid();
        var before = Times(beats);

        Assert.False(TempoLaneEdit.SetTempo(beats, 0, 0.5, TempoTransition.Constant, keepLaterBeats: false));
        Assert.False(TempoLaneEdit.SetTempo(beats, 0, double.NaN, TempoTransition.Constant, keepLaterBeats: false));

        Assert.Equal(before, Times(beats));
    }

    [Fact]
    public void The_beat_dialog_writes_the_same_edit()
    {
        var beats = Grid();
        var lane = Grid();
        var old = TempoMapRecalculator.Snapshot(beats);

        BeatPropertiesEdit.Apply(old, beats, 0, new BeatProperties(140, 4, 4, false, TempoTransition.Progressive, KeepLaterBeats: true),
            new TempoService());
        TempoLaneEdit.SetTempo(lane, 0, 140, TempoTransition.Progressive, keepLaterBeats: true);

        Assert.Equal(Times(lane), Times(beats));
        Assert.Equal(lane.Select(b => b.Bpm), beats.Select(b => b.Bpm));
    }
}
