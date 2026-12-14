using DotCharter.UI.Controls;
using DotCharter.UI.ViewModels.Editor;

namespace DotCharter.Tests.UI.ViewModels.Editor;

/// <summary>
///     #1324: a click on the Shape page's board moves the struck note and the grip together, through the same draft
///     and Save as the Note column, so one Save is one undo step. A string with no struck note keeps the grip-only
///     edit, a cleared string drops the note by the Note cell's rules, and a one-line hint names the strings where
///     the grip and the notes disagree.
/// </summary>
public sealed class GripInspectorBoardNoteTests
{
    [Fact]
    public void ABoardClick_OnAStruckString_MovesNoteAndGrip_AsOneUndoStep()
    {
        var (rig, shape, chord) = Chord2455();
        var gripId = shape.TemplateId;
        rig.Select(SoundSelectionKind.HandShape, [shape], []);

        rig.Vm.SetBoardFretCommand.Execute(new ChordBoxFretEdit(2, 4, false));
        Assert.Equal("4", rig.Row(2).ChordFretText);
        Assert.Equal("4", rig.Row(2).GripFretText);
        Assert.False(rig.Vm.HasGripNoteMismatch);

        var before = rig.History.CurrentNodeId;
        rig.Vm.SaveFingeringCommand.Execute(null);
        Assert.Equal(4, chord.ChordNotes.Single(n => n.StringIndex == 2).Fret);
        Assert.Equal(4, rig.Arrangement.FindChordTemplate(shape.TemplateId)!.Frets[2]);

        rig.History.Undo();
        Assert.Equal(before, rig.History.CurrentNodeId);
        Assert.Equal(5, chord.ChordNotes.Single(n => n.StringIndex == 2).Fret);
        Assert.Equal(gripId, shape.TemplateId);
    }

    [Fact]
    public void ABoardClick_OnAnEmptyString_EditsOnlyTheGrip()
    {
        var (rig, shape, chord) = Chord2455();
        rig.Select(SoundSelectionKind.HandShape, [shape], []);

        rig.Vm.ToggleBoardFretCommand.Execute((4, 3));
        Assert.Equal("", rig.Row(4).ChordFretText);
        Assert.Equal("3", rig.Row(4).GripFretText);
        rig.Vm.SaveFingeringCommand.Execute(null);

        Assert.Equal([(0, 2), (1, 4), (2, 5), (3, 5)], chord.ChordNotes.Select(n => (n.StringIndex, n.Fret)));
        Assert.Equal(3, rig.Arrangement.FindChordTemplate(shape.TemplateId)!.Frets[4]);
    }

    [Fact]
    public void ClearingAStruckString_OnTheBoard_RemovesTheNote_ButNeverTheLastOne()
    {
        var (rig, shape, chord) = Chord2455();
        rig.Select(SoundSelectionKind.HandShape, [shape], []);

        rig.Vm.ClearBoardStringCommand.Execute(3);
        Assert.Equal("", rig.Row(3).ChordFretText);
        Assert.Equal("", rig.Row(3).GripFretText);
        rig.Vm.SaveFingeringCommand.Execute(null);
        Assert.DoesNotContain(chord.ChordNotes, n => n.StringIndex == 3);

        var rig2 = new GripInspectorRig();
        var grip = rig2.Grip(new() { [0] = 2, [1] = 4 });
        var single = rig2.Shape(grip, 0, 2);
        rig2.Level.Notes.Add(new GuitarNote { Position = new(0), StringIndex = 0, Fret = 2 });
        rig2.Select(SoundSelectionKind.HandShape, [single], []);
        rig2.Vm.ClearBoardStringCommand.Execute(0);
        Assert.Equal("2", rig2.Row(0).ChordFretText);
        Assert.Equal("2", rig2.Row(0).GripFretText);
    }

    [Fact]
    public void TheMismatchLine_NamesTheStrings_WhereGripAndNotesDiffer()
    {
        var (rig, shape, _) = Chord2455();
        rig.Select(SoundSelectionKind.HandShape, [shape], []);
        Assert.False(rig.Vm.HasGripNoteMismatch);
        Assert.Equal("", rig.Vm.GripNoteMismatch);

        rig.Row(2).GripFretText = "4";
        rig.Row(1).GripFretText = "3";
        Assert.True(rig.Vm.HasGripNoteMismatch);
        Assert.Contains(rig.Row(2).Label, rig.Vm.GripNoteMismatch);
        Assert.Contains(rig.Row(1).Label, rig.Vm.GripNoteMismatch);
        Assert.DoesNotContain(rig.Row(0).Label, rig.Vm.GripNoteMismatch);

        rig.Row(2).GripFretText = "5";
        rig.Row(1).ChordFretText = "3";
        Assert.False(rig.Vm.HasGripNoteMismatch);
    }

    // The issue's example: a chord and its grip on 2 4 5 5.
    private static (GripInspectorRig Rig, HandShape Shape, Chord Chord) Chord2455()
    {
        var rig = new GripInspectorRig();
        var grip = rig.Grip(new() { [0] = 2, [1] = 4, [2] = 5, [3] = 5 });
        var shape = rig.Shape(grip, 0, 2);
        var chord = rig.Strum(new(0), grip);
        return (rig, shape, chord);
    }
}
