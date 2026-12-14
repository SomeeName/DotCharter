using DotCharter.UI.Controls.Layers.Helpers;

namespace DotCharter.Tests.UI.Rendering;

/// <summary>
///     #1513: the bar row's beat tempo labels. A label goes only on a beat inside a measure whose tempo differs from the
///     beat before it, prints one decimal, and never touches a measure pill, the sticky pill or another label at any zoom.
/// </summary>
public class BeatBpmLabelPolicyTests
{
    [Fact]
    public void Only_a_tempo_change_inside_a_measure_gets_a_label()
    {
        Assert.True(BeatBpmLabelPolicy.IsLabelled(165, 172.34, isMeasure: false));
        Assert.False(BeatBpmLabelPolicy.IsLabelled(165, 165, isMeasure: false));
        Assert.False(BeatBpmLabelPolicy.IsLabelled(200, 200.003, isMeasure: false));
        // A bar line's tempo is the measure pill's to print.
        Assert.False(BeatBpmLabelPolicy.IsLabelled(165, 172.34, isMeasure: true));
    }

    [Fact]
    public void The_labels_are_exactly_the_beats_whose_tempo_changes()
    {
        // Two 6/4 bars at 165, a step to 172.34 halfway through the second, then a ramp over the third.
        var bpms = new List<double>();
        bpms.AddRange(Enumerable.Repeat(165.0, 9));
        bpms.AddRange(Enumerable.Repeat(172.34, 3));
        bpms.AddRange(Enumerable.Range(0, 6).Select(k => 172.34 + (k * 3.1)));
        var labelled = Enumerable.Range(1, bpms.Count - 1)
            .Where(i => BeatBpmLabelPolicy.IsLabelled(bpms[i - 1], bpms[i], isMeasure: i % 6 == 0))
            .ToList();

        Assert.Equal([9, 13, 14, 15, 16, 17], labelled);
    }

    [Theory]
    [InlineData(183.06, "183.1")]
    [InlineData(184.0, "184")]
    [InlineData(183.96, "184")]
    [InlineData(172.34, "172.3")]
    public void A_beat_label_prints_one_decimal_and_no_trailing_zero(double bpm, string expected) =>
        Assert.Equal(expected, RenderStringCache.BeatBpmLabel(bpm));

    private static readonly double[] BeatWidths = [4, 8, 12, 18, 26, 40, 60, 90, 140];

    /// <summary>Every beat changes tempo; the pills are planned first, then the labels around them.</summary>
    [Fact]
    public void No_label_overlaps_a_pill_the_sticky_pill_or_another_label_at_any_zoom()
    {
        foreach (var beatWidth in BeatWidths)
        {
            const int beatsPerMeasure = 6;
            var measures = Enumerable.Range(1, 40)
                .Select(n => new MeasurePillPolicy.MeasureSlot(n, (n - 1) * beatsPerMeasure * beatWidth, true, n == 1))
                .ToList();
            var pills = new List<MeasurePillPolicy.PlannedPill>();
            MeasurePillPolicy.Plan(measures, (_, full, sig) => 40 + (full ? 40 : 0) + (sig ? 18 : 0), false, pills);
            var slots = Enumerable.Range(0, 40 * beatsPerMeasure)
                .Where(b => b % beatsPerMeasure != 0)
                .Select(b => new BeatBpmLabelPolicy.BeatSlot(b, b * beatWidth))
                .ToList();
            const double stickyRight = 70;

            var placed = new List<BeatBpmLabelPolicy.PlannedLabel>();
            BeatBpmLabelPolicy.Plan(slots, _ => 30, pills, stickyRight, placed);

            var boxes = pills.Select(p => (p.Left, Right: p.Left + p.Width, What: "pill"))
                .Append((Left: 0.0, Right: stickyRight, What: "sticky"))
                .Concat(placed.Select(l => (l.Left, Right: l.Left + l.Width, What: "label")))
                .OrderBy(b => b.Left)
                .ToList();
            for (var k = 1; k < boxes.Count; k++)
            {
                if (boxes[k - 1].What != "label" && boxes[k].What != "label") continue;
                Assert.True(boxes[k - 1].Right + BeatBpmLabelPolicy.MinLabelGapPx <= boxes[k].Left + 1e-9,
                    $"beat width {beatWidth}: {boxes[k - 1]} touches {boxes[k]}");
            }

            Assert.All(placed, l => Assert.Equal(slots[l.Slot].X + BeatBpmLabelPolicy.LabelLeftOffsetPx, l.Left, 9));
            if (beatWidth >= 40) Assert.NotEmpty(placed);
            if (beatWidth <= 8) Assert.Empty(placed);
        }
    }

    [Fact]
    public void A_label_falls_back_to_the_measure_pill_when_they_would_collide()
    {
        var pills = new List<MeasurePillPolicy.PlannedPill> { new(0, 104, 60, false, false) };
        var slots = new List<BeatBpmLabelPolicy.BeatSlot> { new(1, 80), new(2, 200) };
        var placed = new List<BeatBpmLabelPolicy.PlannedLabel>();

        BeatBpmLabelPolicy.Plan(slots, _ => 30, pills, double.NegativeInfinity, placed);

        Assert.Equal(1, Assert.Single(placed).Slot);
    }

    /// <summary>The layer feeds the planner, so the labels are drawn where it places them.</summary>
    [Fact]
    public void The_background_layer_draws_the_planned_labels()
    {
        var src = UiSourceTree.ReadAllText(UiSourceTree.Resolve(Path.Combine(
            TestPaths.RepoRoot(), "DotCharter.UI", "Controls", "Layers", "BackgroundLayer.cs")));
        Assert.Contains("BeatBpmLabelPolicy.Plan(", src, StringComparison.Ordinal);
        Assert.Contains("BeatBpmLabelPolicy.IsLabelled(", src, StringComparison.Ordinal);
    }
}
