using Avalonia;
using DotCharter.Services.Editing.Selection;
using DotCharter.Services.Editing.Tracks;
using DotCharter.UI.Input.Tools;
using DotCharter.UI.Input.Tools.EventInteractionGestures;

namespace DotCharter.Tests.UI.Input.Tools.EventInteractionGestures;

/// <summary>
/// Dragging a measure line may only move the beats between its
/// neighbouring anchors. The map is shaped like the reported chart: 6/4 bars
/// whose tempo drifts from bar to bar, beats that are not perfectly even inside
/// a bar, and per-beat tempos saved to three decimals (so they do not match the
/// spacing exactly).
/// </summary>
public sealed class BeatDragAnchorRangeTests
{
    private const double Tolerance = 0.001;
    private const int BeatCount = 240;

    [Fact]
    public void DraggingAnAnchoredMeasure_KeepsTheNextAnchorAndEverythingAfterIt()
    {
        var (beats, gesture) = StartDrag([100, 184, 190, 226], 184);
        var original = TempoMapRecalculator.Snapshot(beats);

        DragTo(gesture, original[184].Time, 74730.193);

        Assert.Equal(74730.193, beats[184].Time, 3);
        AssertUnchanged(original, beats, 190, BeatCount - 1);
        AssertUnchanged(original, beats, 0, 100);
    }

    [Fact]
    public void DraggingWithNoAnchorAfter_SlidesTheRestByTheSameAmount()
    {
        var (beats, gesture) = StartDrag([100, 184], 184);
        var original = TempoMapRecalculator.Snapshot(beats);

        DragTo(gesture, original[184].Time, 74730.193);

        var delta = 74730.193 - original[184].Time;
        for (var i = 185; i < BeatCount; i++)
            Assert.True(Math.Abs(original[i].Time + delta - beats[i].Time) <= Tolerance, $"beat {i} lost its spacing");
        AssertUnchanged(original, beats, 0, 100);
    }

    [Fact]
    public void DraggingWithTheNextAnchorTwoBarsAway_KeepsThatAnchorAndEverythingAfterIt()
    {
        var (beats, gesture) = StartDrag([100, 184, 196, 226], 184);
        var original = TempoMapRecalculator.Snapshot(beats);

        DragTo(gesture, original[184].Time, 74730.193);

        AssertUnchanged(original, beats, 196, BeatCount - 1);
        AssertUnchanged(original, beats, 0, 100);
    }

    [Fact]
    public void DraggingANonAnchoredMeasure_KeepsBothNeighbouringAnchorsAndBeyond()
    {
        var (beats, gesture) = StartDrag([100, 184, 196, 226], 190);
        var original = TempoMapRecalculator.Snapshot(beats);

        DragTo(gesture, original[190].Time, original[190].Time + 40);

        Assert.True(beats[190].IsAnchor);
        AssertUnchanged(original, beats, 0, 184);
        AssertUnchanged(original, beats, 196, BeatCount - 1);
    }

    [Fact]
    public void MovedRange_RunsFromAfterThePreviousAnchorToBeforeTheNextOne()
    {
        var map = SixFourMap([100, 184, 190, 226]);

        Assert.Equal((101, 189), TempoMapRecalculator.MovedRange(map, 184));
        Assert.Equal((185, 189), TempoMapRecalculator.MovedRange(map, 187));
        Assert.Equal((227, BeatCount - 1), TempoMapRecalculator.MovedRange(map, 230));
        Assert.Equal((0, BeatCount - 1), TempoMapRecalculator.MovedRange(map, 0));
    }

    private static void AssertUnchanged(IReadOnlyList<BeatMarker> original, IReadOnlyList<BeatMarker> beats, int first,
        int last)
    {
        for (var i = first; i <= last; i++)
        {
            Assert.True(Math.Abs(original[i].Time - beats[i].Time) <= Tolerance,
                $"beat {i} moved from {original[i].Time:0.###} to {beats[i].Time:0.###}");
        }
    }

    private static (IReadOnlyList<BeatMarker> Beats, BeatDragGesture Gesture) StartDrag(int[] anchors, int dragIndex)
    {
        var project = new ChartProject();
        foreach (var beat in SixFourMap(anchors)) project.Beats.Add(beat);
        var track = new TrackEditorContext(new Arrangement(), new SelectionService()) { Project = project };
        var gesture = new BeatDragGesture(new HistoryService(new FakeAppLogger()), new FakeConfigurationService(),
            new FakeAppLogger(), WholeGridDragTests.Unused());
        var hit = project.Beats[dragIndex];
        gesture.Start(track, hit, dragIndex, hit.Time, new Point(0, 0));
        return (project.Beats, gesture);
    }

    private static void DragTo(BeatDragGesture gesture, double fromMs, double toMs)
    {
        var context = new ToolContext(null!, null!, null!) { Position = new Point(40, 0), ExactTimeMs = toMs };
        gesture.OnMoved(context);
        Assert.True(gesture.HasDragged, $"the drag from {fromMs} did not start");
    }

    // A 4-beat pickup, then 6/4 bars starting at beat 4. Bars 35 to 38 start at the
    // times from the issue's table; the others drift around 230 BPM.
    private static List<BeatMarker> SixFourMap(int[] anchors)
    {
        var starts = new Dictionary<int, double>
        {
            [178] = 73009.740, [184] = 74650.063, [190] = 76220.168, [196] = 77785.385
        };
        for (var b = 178; b > 4; b -= 6)
            starts[b - 6] = starts[b] - (1560 + 13 * (b / 6 % 5));
        for (var b = 196; b < BeatCount; b += 6)
            starts[b + 6] = starts[b] + (1555 + 11 * (b / 6 % 4));

        var times = new double[BeatCount + 1];
        for (var b = 4; b < BeatCount; b += 6)
        {
            var duration = starts[b + 6] - starts[b];
            for (var j = 0; j < 6 && b + j <= BeatCount; j++)
                times[b + j] = starts[b] + duration * (j + (j == 0 ? 0 : 0.02 * Math.Sin(b + j))) / 6;
        }

        for (var i = 0; i < 4; i++) times[i] = starts[4] - (4 - i) * 262.0;

        var beats = new List<BeatMarker>(BeatCount);
        for (var i = 0; i < BeatCount; i++)
        {
            beats.Add(new BeatMarker
            {
                Time = times[i],
                Bpm = Math.Round(60000.0 / (times[i + 1] - times[i]), 3),
                IsMeasure = i >= 4 && (i - 4) % 6 == 0,
                BeatsInMeasure = 6,
                NoteDenominator = 4,
                IsAnchor = anchors.Contains(i)
            });
        }

        return beats;
    }
}
