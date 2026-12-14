using DotCharter.Rendering.Data;

namespace DotCharter.Tests.Rendering.SnapshotProjection;

public sealed class SnapshotTimelineProjectorTests
{
    private static SnapshotTimelineProjector Projector() => new(new SnapshotPositionCache(), new SnapshotSelectionSets());

    [Fact]
    public void Beats_in_a_late_window_keep_their_chart_measure_numbers()
    {
        var beats = SnapshotFixture.Beats(32);
        var ctx = SnapshotFixture.Context(beats);
        ctx.BeatStart = 8;
        ctx.BeatEnd = 12;
        var snapshot = new FrameSnapshot();

        Projector().UpdateCoreTimeline(snapshot, ctx);

        Assert.Equal(5, snapshot.BeatCount);
        Assert.Equal(3, snapshot.Beats[0].MeasureNumber);
        Assert.Equal(4, snapshot.Beats[4].MeasureNumber);
    }

    [Fact]
    public void A_proposed_anchor_spans_to_the_next_proposed_one()
    {
        var beats = SnapshotFixture.Beats(32);
        var ctx = SnapshotFixture.Context(beats, viewStartMs: 0, viewEndMs: 5000);
        ctx.ProposedAnchors =
        [
            new FretAnchor(new FractionalPosition(1), 3, 4),
            new FretAnchor(new FractionalPosition(3), 7, 4),
            new FretAnchor(new FractionalPosition(30), 9, 4)
        ];
        var snapshot = new FrameSnapshot();

        Projector().UpdateCoreTimeline(snapshot, ctx);

        Assert.Equal(2, snapshot.ProposedAnchorCount);
        Assert.Equal(1500.0, snapshot.ProposedAnchors[0].EndTime);
        Assert.Equal(7, snapshot.ProposedAnchors[1].Fret);
        Assert.True(snapshot.ProposedAnchors[1].IsEditTarget);
    }
}
