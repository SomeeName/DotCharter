using DotCharter.UI.ViewModels.Editor;

namespace DotCharter.Tests.UI.ViewModels.Editor;

/// <summary>
///     A fret-hand muted note in the Shape page's Note column (#1281) still sits on a fret: the cell shows that fret
///     with a mute mark, typing a fret moves the note and keeps the mute (and its other techniques), and clearing the
///     cell removes it like any other note. The opening's last note still can't be removed.
/// </summary>
public sealed class GripInspectorMutedNoteTests
{
    private static readonly FakeLocalization Loc = FakeLocalization.English();

    [Fact]
    public void AMutedNote_ShowsItsFret_WithAMuteMark_AndTakesAFret()
    {
        var (rig, shape, _) = ChordWithMutedString();
        rig.Select(SoundSelectionKind.HandShape, [shape], []);

        var row = rig.Row(2);
        Assert.Equal("5", row.ChordFretText);
        Assert.True(row.CanEditNote);
        Assert.True(row.IsNoteMuted);
        Assert.False(rig.Row(1).IsNoteMuted);
        Assert.Equal(Loc["Inspector_Grip_NoteTip_Muted"], row.NoteTip);
    }

    [Fact]
    public void ReFrettingAMutedNote_KeepsTheMuteAndItsTechniques_AsOneUndoStep()
    {
        var (rig, shape, _) = ChordWithMutedString();
        rig.Select(SoundSelectionKind.HandShape, [shape], []);
        var before = rig.History.CurrentNodeId;

        rig.Row(2).ChordFretText = "7";
        Assert.Equal("7", rig.Row(2).ChordFretText);
        rig.Vm.SaveFingeringCommand.Execute(null);

        var muted = Assert.Single(rig.Level.Chords).ChordNotes.Single(n => n.StringIndex == 2);
        Assert.Equal((7, MuteType.Full, true), (muted.Fret, muted.Mute, muted.Accent));
        Assert.Equal([(0, 3), (1, 5)], Assert.Single(rig.Level.Chords).ChordNotes
            .Where(n => n.Mute != MuteType.Full).Select(n => (n.StringIndex, n.Fret)));

        rig.History.Undo();
        Assert.Equal(before, rig.History.CurrentNodeId);
        var restored = Assert.Single(rig.Level.Chords).ChordNotes.Single(n => n.StringIndex == 2);
        Assert.Equal((5, MuteType.Full, true), (restored.Fret, restored.Mute, restored.Accent));
    }

    [Fact]
    public void ClearingAMutedNote_RemovesIt()
    {
        var (rig, shape, _) = ChordWithMutedString();
        rig.Select(SoundSelectionKind.HandShape, [shape], []);

        rig.Row(2).ChordFretText = "";
        rig.Vm.SaveFingeringCommand.Execute(null);

        Assert.Equal([(0, 3), (1, 5)], Assert.Single(rig.Level.Chords).ChordNotes.Select(n => (n.StringIndex, n.Fret)));
    }

    [Fact]
    public void AMutedSingleNote_ReFretsInPlace_KeepingTheMute_ButCannotBeCleared()
    {
        var rig = new GripInspectorRig();
        var shape = rig.Shape(rig.Grip(new() { [1] = 6, [2] = 8 }), 0, 4);
        var note = new GuitarNote { Position = new(0), StringIndex = 1, Fret = 6, Mute = MuteType.Full };
        rig.Level.Notes.Add(note);
        rig.Select(SoundSelectionKind.HandShape, [shape], []);

        Assert.Equal("6", rig.Row(1).ChordFretText);
        Assert.True(rig.Row(1).IsNoteMuted);
        Assert.Equal(Loc["Inspector_Grip_NoteTip_LastNote"], rig.Row(1).NoteTip);
        rig.Row(1).ChordFretText = "";
        Assert.False(rig.Vm.HasDraft);
        Assert.Equal("6", rig.Row(1).ChordFretText);

        rig.Row(1).ChordFretText = "9";
        rig.Vm.SaveFingeringCommand.Execute(null);

        var moved = Assert.Single(rig.Level.Notes);
        Assert.Equal((9, MuteType.Full), (moved.Fret, moved.Mute));
    }

    [Fact]
    public void TheOnlyStruckNote_BesideAMutedOne_StillCannotBeCleared()
    {
        var rig = new GripInspectorRig();
        var grip = rig.Grip(new() { [0] = 3, [1] = 5 });
        var shape = rig.Shape(grip, 0, 2);
        var chord = rig.Strum(new(0), grip);
        chord.ChordNotes[1].Mute = MuteType.Full;
        rig.Select(SoundSelectionKind.HandShape, [shape], []);

        Assert.Equal(Loc["Inspector_Grip_NoteTip_LastNote"], rig.Row(0).NoteTip);
        rig.Row(0).ChordFretText = "";

        Assert.False(rig.Vm.HasDraft);
        Assert.Equal("3", rig.Row(0).ChordFretText);
    }

    private static (GripInspectorRig Rig, HandShape Shape, Chord Chord) ChordWithMutedString()
    {
        var rig = new GripInspectorRig();
        var grip = rig.Grip(new() { [0] = 3, [1] = 5, [2] = 5 });
        var shape = rig.Shape(grip, 0, 2);
        var chord = rig.Strum(new(0), grip);
        var muted = chord.ChordNotes.Single(n => n.StringIndex == 2);
        muted.Mute = MuteType.Full;
        muted.Accent = true;
        return (rig, shape, chord);
    }
}
