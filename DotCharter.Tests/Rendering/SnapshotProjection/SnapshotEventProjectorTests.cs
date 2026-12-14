using DotCharter.Rendering.Data;

namespace DotCharter.Tests.Rendering.SnapshotProjection;

public sealed class SnapshotEventProjectorTests
{
    private static SnapshotEventProjector Projector() => new(new SnapshotPositionCache(), new SnapshotSelectionSets());

    [Fact]
    public void The_latest_section_and_phrase_before_the_window_are_prepended_in_time_order()
    {
        var beats = SnapshotFixture.Beats(40);
        var ctx = SnapshotFixture.Context(beats, viewStartMs: 15000, viewEndMs: 16000);
        ctx.EventPoints =
        [
            new EventPoint { Position = new FractionalPosition(0), Section = "intro" },
            new EventPoint { Position = new FractionalPosition(4), Phrase = "riff" },
            new EventPoint { Position = new FractionalPosition(8) },
            new EventPoint { Position = new FractionalPosition(31), Phrase = "verse" }
        ];
        var snapshot = new FrameSnapshot();

        Projector().UpdateEventsAndLyrics(snapshot, ctx);

        Assert.Equal(4, snapshot.EventPointCount);
        Assert.Equal("intro", snapshot.EventPoints[0].Section);
        Assert.Equal("riff", snapshot.EventPoints[1].Phrase);
        Assert.Equal(4000.0, snapshot.EventPoints[2].Time);
        Assert.Equal("verse", snapshot.EventPoints[3].Phrase);
    }

    [Fact]
    public void Proposed_markers_outside_the_view_are_dropped()
    {
        var beats = SnapshotFixture.Beats(40);
        var ctx = SnapshotFixture.Context(beats, viewStartMs: 0, viewEndMs: 2000);
        ctx.ProposedEventPoints =
        [
            new EventPoint { Position = new FractionalPosition(2), Section = "verse" },
            new EventPoint { Position = new FractionalPosition(20), Section = "chorus" }
        ];
        var snapshot = new FrameSnapshot();

        Projector().UpdateEventsAndLyrics(snapshot, ctx);

        Assert.Equal(1, snapshot.ProposedEventPointCount);
        Assert.Equal("verse", snapshot.ProposedEventPoints[0].Section);
        Assert.True(snapshot.ProposedEventPoints[0].SectionIsEditTarget);
    }
}
