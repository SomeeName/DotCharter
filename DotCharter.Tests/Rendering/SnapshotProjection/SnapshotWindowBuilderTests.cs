using DotCharter.Rendering.Data;

namespace DotCharter.Tests.Rendering.SnapshotProjection;

public sealed class SnapshotWindowBuilderTests
{
    [Fact]
    public void CollectLinkTargets_registers_a_landing_only_for_a_sustained_link()
    {
        var beats = SnapshotFixture.Beats(8);
        var notes = new List<GuitarNote>
        {
            new() { Position = new FractionalPosition(1), Sustain = new FractionalPosition(1), StringIndex = 2, LinkNext = true },
            new() { Position = new FractionalPosition(4), StringIndex = 3, LinkNext = true }
        };
        var buffer = new HashSet<(long timeMs, int stringIdx)>();

        SnapshotWindowBuilder.CollectLinkTargets(notes, [], beats, 0, 1, 0, -1, buffer);

        Assert.Equal([(1000L, 2)], buffer);
    }

    [Fact]
    public void BuildSnapshot_windows_the_ranges_and_keeps_the_anchors_around_the_view()
    {
        var beats = SnapshotFixture.Beats(40);
        var ctx = SnapshotFixture.Context(beats);
        ctx.ActiveAnchors =
        [
            new FretAnchor(new FractionalPosition(0), 1, 4),
            new FretAnchor(new FractionalPosition(10), 5, 4),
            new FretAnchor(new FractionalPosition(22), 7, 4),
            new FretAnchor(new FractionalPosition(36), 9, 4)
        ];
        var snapshot = new FrameSnapshot();

        SnapshotWindowBuilder.BuildSnapshot(10000, 12000, 10500, snapshot, ctx, [], visibleRangeBufferMs: 0);

        Assert.Equal(10500, ctx.CurrentTimeMs);
        Assert.Equal(20, ctx.BeatStart);
        Assert.Equal(24, ctx.BeatEnd);
        // The anchor in force at the view start is extended one further back; the one after the view
        // is kept so the last visible anchor knows where it ends.
        Assert.Equal(0, ctx.AnchorStart);
        Assert.Equal(3, ctx.AnchorEnd);
        Assert.Equal(4, snapshot.AnchorCount);
        Assert.Equal(11000.0, snapshot.Anchors[1].EndTime);
    }
}
