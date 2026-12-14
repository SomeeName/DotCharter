namespace DotCharter.Tests.UI.Input.Tools;

/// <summary>
///     #1512: a beat drag stretches the beats between the neighbouring anchors as a whole, so tempo steps and ramps keep
///     their shape. The map is shaped like the reported chart: an anchor at bar 30 and at bar 31, a stepped accelerando
///     172, 184, 196, 208, 220 over bars 31 to 35, and an anchor at bar 36 (229). Dragging bar 31 by 22 ms used to give
///     every beat up to bar 36 one flat average tempo (bar 32 jumped from 184 to 193.7).
/// </summary>
public sealed class TempoMapRecalculatorShapeTests
{
    private const int BeatsPerBar = 4;
    private const double DragMs = 22;

    [Fact]
    public void A_drag_keeps_the_ratios_between_the_intervals_of_a_stepped_stretch()
    {
        var (beats, original, bar31, bar36) = DragBar31(Stepped());

        var factor = Interval(beats, bar31) / Interval(original, bar31);
        for (var i = bar31; i < bar36; i++)
            Assert.Equal(factor, Interval(beats, i) / Interval(original, i), 9);
        Assert.Equal(184 / factor, beats[Bar(32)].Bpm, 6);
    }

    [Fact]
    public void A_drag_keeps_a_ramp_a_ramp()
    {
        var (beats, original, bar31, bar36) = DragBar31(Ramp());

        var factor = original[bar31].Bpm / beats[bar31].Bpm;
        for (var i = bar31; i < bar36; i++)
        {
            Assert.Equal(original[i].Bpm / factor, beats[i].Bpm, 9);
            if (i > bar31) Assert.True(beats[i].Bpm > beats[i - 1].Bpm, $"beat {i} no longer speeds up");
        }
    }

    [Fact]
    public void The_anchors_and_everything_outside_their_stretch_stay_put()
    {
        var (beats, original, _, bar36) = DragBar31(Stepped());

        for (var i = 0; i <= Bar(30); i++) Assert.Equal(original[i].Time, beats[i].Time, 9);
        for (var i = bar36; i < beats.Count; i++)
        {
            Assert.Equal(original[i].Time, beats[i].Time, 9);
            Assert.Equal(original[i].Bpm, beats[i].Bpm, 9);
        }
    }

    [Fact]
    public void A_22_ms_drag_of_bar_31_changes_bar_32_by_less_than_one_percent()
    {
        var (beats, original, _, _) = DragBar31(Stepped());

        var change = Math.Abs(beats[Bar(32)].Bpm - original[Bar(32)].Bpm) / original[Bar(32)].Bpm;
        Assert.True(change < 0.01, $"bar 32 went from {original[Bar(32)].Bpm} to {beats[Bar(32)].Bpm:0.###} BPM");
    }

    [Fact]
    public void The_tempo_lane_keeps_the_steps_before_an_anchor_when_it_slides_them()
    {
        var beats = Stepped();
        var original = TempoMapRecalculator.Snapshot(beats);
        beats[Bar(31)].IsAnchor = false;
        original[Bar(31)].IsAnchor = false;

        // Bar 30 a little faster: bars 31 to 35 slide earlier and are stretched to still reach the anchor at bar 36.
        Assert.True(TempoLaneEdit.SetTempo(beats, Bar(30), 168, TempoTransition.Constant, keepLaterBeats: false));

        var factor = Interval(beats, Bar(31)) / Interval(original, Bar(31));
        for (var i = Bar(31); i < Bar(36); i++)
            Assert.Equal(factor, Interval(beats, i) / Interval(original, i), 9);
        Assert.Equal(original[Bar(36)].Time, beats[Bar(36)].Time, 9);
    }

    private static (List<BeatMarker> Beats, List<BeatMarker> Original, int Bar31, int Bar36) DragBar31(List<BeatMarker> beats)
    {
        var original = TempoMapRecalculator.Snapshot(beats);
        var bar31 = Bar(31);
        TempoMapRecalculator.Recalculate(beats, original, bar31, original[bar31].Time + DragMs);
        return (beats, original, bar31, Bar(36));
    }

    private static double Interval(IReadOnlyList<BeatMarker> beats, int i) => beats[i + 1].Time - beats[i].Time;

    private static int Bar(int bar) => (bar - 1) * BeatsPerBar;

    private static List<BeatMarker> Stepped() => Build(beat => (beat / BeatsPerBar + 1) switch
    {
        31 => 172.0,
        32 => 184.0,
        33 => 196.0,
        34 => 208.0,
        35 => 220.0,
        >= 36 => 229.0,
        _ => 165.0
    });

    // Bars 31 to 35 glide beat by beat from 172 to 220.
    private static List<BeatMarker> Ramp() => Build(beat =>
    {
        var bar = beat / BeatsPerBar + 1;
        if (bar < 31) return 165.0;
        if (bar >= 36) return 229.0;
        return 172.0 + (beat - Bar(31)) * (48.0 / (5 * BeatsPerBar));
    });

    private static List<BeatMarker> Build(Func<int, double> bpmOf)
    {
        var beats = new List<BeatMarker>();
        var time = 0.0;
        for (var i = 0; i < 40 * BeatsPerBar; i++)
        {
            var bpm = bpmOf(i);
            var bar = i / BeatsPerBar + 1;
            beats.Add(new BeatMarker
            {
                Time = time, Bpm = bpm, BeatsInMeasure = BeatsPerBar, NoteDenominator = 4, IsMeasure = i % BeatsPerBar == 0,
                IsAnchor = i % BeatsPerBar == 0 && bar is 30 or 31 or 36
            });
            time += 60000.0 / bpm;
        }

        return beats;
    }
}
