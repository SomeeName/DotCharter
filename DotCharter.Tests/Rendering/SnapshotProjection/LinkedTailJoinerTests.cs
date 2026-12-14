using DotCharter.Rendering.Data;
using DotCharter.Rendering.Data.Render;

namespace DotCharter.Tests.Rendering.SnapshotProjection;

public sealed class LinkedTailJoinerTests
{
    [Fact]
    public void A_bent_tail_carries_its_last_bend_into_the_note_it_links_into()
    {
        var snapshot = new FrameSnapshot
        {
            Notes =
            [
                new RenderNote { Time = 0, Sustain = 500, StringIndex = 1, Flags = NoteFlags.LinkNext | NoteFlags.HasBends, BendCount = 1 },
                new RenderNote { Time = 500, Sustain = 500, StringIndex = 1, Flags = NoteFlags.LinkPrevious | NoteFlags.Vibrato }
            ],
            NoteCount = 2,
            BendValues = [new RenderBendValue { Time = 250, Step = 1.5f }],
            BendValueCount = 1
        };

        new LinkedTailJoiner().JoinLinkedTails(snapshot);

        Assert.Equal(1.5f, snapshot.Notes[1].BendCarry);
        Assert.True(snapshot.Notes[1].Flags.HasFlag(NoteFlags.RampIn));
    }

    [Fact]
    public void A_tail_on_another_string_is_left_alone()
    {
        var snapshot = new FrameSnapshot
        {
            Notes =
            [
                new RenderNote { Time = 0, Sustain = 500, StringIndex = 1, Flags = NoteFlags.LinkNext },
                new RenderNote { Time = 500, Sustain = 500, StringIndex = 2, Flags = NoteFlags.LinkPrevious | NoteFlags.Vibrato }
            ],
            NoteCount = 2
        };

        new LinkedTailJoiner().JoinLinkedTails(snapshot);

        Assert.False(snapshot.Notes[1].Flags.HasFlag(NoteFlags.RampIn));
    }
}
