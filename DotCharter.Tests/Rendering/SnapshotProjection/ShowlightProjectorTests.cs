using DotCharter.Rendering.Data;
using DotCharter.Rendering.Data.Render;

namespace DotCharter.Tests.Rendering.SnapshotProjection;

public sealed class ShowlightProjectorTests
{
    [Fact]
    public void The_last_fog_before_the_window_is_prepended_so_the_lane_state_holds()
    {
        var beats = SnapshotFixture.Beats(40);
        var ctx = SnapshotFixture.Context(beats, viewStartMs: 15000, viewEndMs: 16000);
        // 24 = FOG_GREEN, 48 = BEAMS_GREEN.
        ctx.Showlights =
        [
            new Showlight { Position = new FractionalPosition(0), Note = 24 },
            new Showlight { Position = new FractionalPosition(10), Note = 48 },
            new Showlight { Position = new FractionalPosition(31), Note = 48 }
        ];
        var snapshot = new FrameSnapshot();

        new ShowlightProjector(new SnapshotPositionCache()).UpdateShowlights(snapshot, ctx);

        // The beam at 5 s is the window's own look-back item; the fog before it is the sticky one.
        Assert.Equal(3, snapshot.ShowlightCount);
        Assert.Equal(RenderShowlightLane.Fog, snapshot.Showlights[0].Lane);
        Assert.Equal(0.0, snapshot.Showlights[0].Time);
        Assert.Equal(RenderShowlightLane.Beams, snapshot.Showlights[1].Lane);
        Assert.Equal("", snapshot.ShowlightChipText);
    }
}
