using DotCharter.Rendering.Data;
using DotCharter.Rendering.Data.Render;

namespace DotCharter.Tests.Rendering.SnapshotProjection;

public sealed class SnapshotSoundProjectorTests
{
    [Fact]
    public void UpdateNotes_projects_timing_selection_and_bends()
    {
        var beats = SnapshotFixture.Beats(8);
        var bent = new GuitarNote { Position = new FractionalPosition(1), Sustain = new FractionalPosition(1), StringIndex = 2, Fret = 7 };
        bent.BendValues.Add(new BendValue(new FractionalPosition(1, new Fraction(1, 2)), 1));
        var plain = new GuitarNote { Position = new FractionalPosition(3), StringIndex = 1, Fret = 5 };
        var selection = new SnapshotSelectionSets();
        var ctx = SnapshotFixture.Context(beats);
        ctx.SelectedNotes = [plain];
        selection.Refresh(ctx);
        var snapshot = new FrameSnapshot();
        var notes = new List<GuitarNote> { bent, plain };

        new SnapshotSoundProjector(new SnapshotPositionCache(), selection).UpdateNotes(snapshot, notes, 0, 1,
            ref snapshot.Notes, out snapshot.NoteCount, [], beats, ctx);

        Assert.Equal(2, snapshot.NoteCount);
        Assert.Equal(500.0, snapshot.Notes[0].Time);
        Assert.Equal(500.0, snapshot.Notes[0].Sustain);
        Assert.Equal(1, snapshot.Notes[0].BendCount);
        Assert.True(snapshot.Notes[0].Flags.HasFlag(NoteFlags.HasBends));
        Assert.Equal(750.0, snapshot.BendValues[0].Time);
        Assert.True(snapshot.Notes[1].Flags.HasFlag(NoteFlags.IsSelected));
        Assert.False(snapshot.Notes[0].Flags.HasFlag(NoteFlags.IsSelected));
    }

    [Fact]
    public void UpdateChords_flags_a_chord_inside_a_windowed_hand_shape()
    {
        var beats = SnapshotFixture.Beats(8);
        var chord = new Chord { Position = new FractionalPosition(2) };
        chord.ChordNotes.Add(new ChordNote { StringIndex = 0, Fret = 3 });
        var ctx = SnapshotFixture.Context(beats);
        ctx.ActiveHandShapes =
            [new HandShape { Position = new FractionalPosition(1), EndPosition = new FractionalPosition(4) }];
        ctx.HandShapeStart = 0;
        ctx.HandShapeEnd = 0;
        var snapshot = new FrameSnapshot();

        new SnapshotSoundProjector(new SnapshotPositionCache(), new SnapshotSelectionSets()).UpdateChords(snapshot,
            [chord], 0, 0, ref snapshot.Chords, out snapshot.ChordCount, ref snapshot.ChordNotes,
            out snapshot.ChordNoteCount, [], beats, ctx);

        Assert.Equal(1, snapshot.ChordCount);
        Assert.Equal(1, snapshot.ChordNoteCount);
        Assert.True(snapshot.Chords[0].Flags.HasFlag(ChordFlags.InHandShape));
        Assert.Equal(3, snapshot.ChordNotes[0].Fret);
    }
}
