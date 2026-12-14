using DotCharter.Rendering.Data;

namespace DotCharter.Tests.Rendering.SnapshotProjection;

public sealed class SnapshotPositionCacheTests
{
    [Fact]
    public void A_position_is_converted_once_per_frame_and_again_after_Clear()
    {
        var beats = SnapshotFixture.Beats(8);
        var cache = new SnapshotPositionCache();
        var at = new FractionalPosition(2);

        Assert.Equal(1000.0, cache.Ms(at, beats));

        // The beat map moves mid-frame: the frame keeps the value it already used.
        beats[2].Time = 1200.0;
        Assert.Equal(1000.0, cache.Ms(at, beats));

        cache.Clear();
        Assert.Equal(1200.0, cache.Ms(at, beats));
    }
}
