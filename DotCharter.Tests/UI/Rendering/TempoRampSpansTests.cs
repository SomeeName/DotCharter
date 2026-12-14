using DotCharter.Rendering.Data.Render;
using DotCharter.UI.Controls.Layers.Helpers;

namespace DotCharter.Tests.UI.Rendering;

/// <summary>
///     #1476: the measure row prints a tempo ramp as one "accel. 120 → 140" label, so it has to find the ramp: a run of
///     beats whose tempo keeps moving the same way at least twice in a row. One tempo change is not a ramp.
/// </summary>
public sealed class TempoRampSpansTests
{
    private static (int[] Starts, int[] Ends) Find(params double[] bpms)
    {
        var beats = bpms.Select(b => new RenderBeat { Bpm = b }).ToArray();
        var starts = new int[beats.Length];
        var ends = new int[beats.Length];
        TempoRampSpans.Find(beats, beats.Length, starts, ends);
        return (starts, ends);
    }

    [Fact]
    public void An_accelerando_is_one_span_from_its_first_beat_to_the_target()
    {
        var (starts, ends) = Find(120, 120, 125, 130, 135, 140, 140, 140);

        Assert.Equal([-1, 1, 1, 1, 1, 1, -1, -1], starts);
        Assert.Equal([-1, 5, 5, 5, 5, 5, -1, -1], ends);
    }

    [Fact]
    public void A_ritardando_right_after_an_accelerando_is_its_own_span()
    {
        var (starts, ends) = Find(100, 110, 120, 110, 100);

        Assert.Equal([0, 0, 2, 2, 2], starts);
        Assert.Equal([2, 2, 4, 4, 4], ends);
    }

    [Fact]
    public void A_single_tempo_change_is_not_a_ramp() =>
        Assert.All(Find(120, 120, 140, 140, 90, 90).Starts, s => Assert.Equal(-1, s));

    [Fact]
    public void The_label_names_the_direction_and_both_tempos()
    {
        Assert.Equal("accel. 120 → 140", TempoRampSpans.Label(120, 140, full: true));
        Assert.Equal("rit. 140 → 92.5", TempoRampSpans.Label(140, 92.5, full: true));
        Assert.Equal("120 → 140", TempoRampSpans.Label(120, 140, full: false));
        Assert.Same(TempoRampSpans.Label(120, 140, full: true), TempoRampSpans.Label(120, 140, full: true));
    }
}
