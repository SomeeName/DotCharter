using DotCharter.UI.ViewModels.Editor;

namespace DotCharter.Tests.UI.ViewModels.Editor;

/// <summary>
///     The Shape page's Note column (#1198) is what the shape's opening strikes, a chord or a single note. A fret
///     typed on an empty string adds a note there (a single note becomes a chord, a chord gains a string), a cleared
///     cell removes one (a two-note chord becomes a single note), the opening's last note stays, and each Save is one
///     undo step. A greyed cell says why in its tooltip.
/// </summary>
public sealed class GripInspectorNoteColumnTests
{
    private static readonly FakeLocalization Loc = FakeLocalization.English();

    [Fact]
    public void AShapeOpeningOnASingleNote_ShowsThatNote_AndOffersTheEmptyStrings()
    {
        var (rig, shape, _) = SingleNoteShape();
        rig.Select(SoundSelectionKind.HandShape, [shape], []);

        Assert.Equal("6", rig.Row(1).ChordFretText);
        Assert.True(rig.Row(1).CanEditNote);
        Assert.Equal("", rig.Row(2).ChordFretText);
        Assert.True(rig.Row(2).CanEditNote);
        Assert.Equal(Loc["Inspector_Grip_NoteTip"], rig.Row(2).NoteTip);
    }

    [Fact]
    public void AddingANote_ToASingleNote_MakesAChord_AsOneUndoStep()
    {
        var (rig, shape, note) = SingleNoteShape();
        var grip = rig.Arrangement.FindChordTemplate(shape.TemplateId)!;
        var gripFrets = grip.Frets.ToDictionary();
        rig.Select(SoundSelectionKind.HandShape, [shape], []);

        rig.Row(2).ChordFretText = "8";
        Assert.Contains(note, rig.Level.Notes);
        Assert.Empty(rig.Level.Chords);
        var before = rig.History.CurrentNodeId;
        rig.Vm.SaveFingeringCommand.Execute(null);

        Assert.Empty(rig.Level.Notes);
        var chord = Assert.Single(rig.Level.Chords);
        Assert.Equal([(1, 6), (2, 8)], chord.ChordNotes.Select(n => (n.StringIndex, n.Fret)));
        var template = rig.Arrangement.FindChordTemplate(chord.TemplateId)!;
        Assert.True(template.DescribesChordNotes(chord.ChordNotes));
        Assert.Equal(gripFrets, grip.Frets);
        Assert.Equal(shape.TemplateId, grip.Id);

        rig.History.Undo();
        Assert.Equal(before, rig.History.CurrentNodeId);
        Assert.Equal(note, Assert.Single(rig.Level.Notes));
        Assert.Empty(rig.Level.Chords);
    }

    [Fact]
    public void AddingANote_OnAGhostString_ClearsItsAuthoredGhostMark()
    {
        var ghosts = ChordTemplate.GhostBit(2) | ChordTemplate.GhostBit(3);
        var (rig, shape, _) = SingleNoteShape(ghosts);
        rig.Select(SoundSelectionKind.HandShape, [shape], []);
        Assert.True(rig.Row(2).IsGhost);

        rig.Row(2).ChordFretText = "8";
        Assert.False(rig.Row(2).IsGhost);
        rig.Vm.SaveFingeringCommand.Execute(null);

        Assert.Equal(ChordTemplate.GhostBit(3), shape.GhostMask);
    }

    [Fact]
    public void AddingANote_ToAChord_GainsAString_WithoutTouchingTheSharedTemplate()
    {
        var rig = new GripInspectorRig();
        var grip = rig.Grip(new() { [0] = 3, [1] = 5 });
        var shape = rig.Shape(grip, 0, 2);
        var chord = rig.Strum(new(0), grip);
        var other = rig.Strum(new(4), grip);
        rig.Select(SoundSelectionKind.HandShape, [shape], []);

        rig.Row(2).ChordFretText = "5";
        rig.Vm.SaveFingeringCommand.Execute(null);

        Assert.Equal([(0, 3), (1, 5), (2, 5)], chord.ChordNotes.Select(n => (n.StringIndex, n.Fret)));
        Assert.NotEqual(grip.Id, chord.TemplateId);
        Assert.True(rig.Arrangement.FindChordTemplate(chord.TemplateId)!.DescribesChordNotes(chord.ChordNotes));
        Assert.Equal(new Dictionary<int, int> { [0] = 3, [1] = 5 }, grip.Frets);
        Assert.Equal(grip.Id, other.TemplateId);
        Assert.Equal(2, other.ChordNotes.Count);
    }

    [Fact]
    public void ClearingANote_OfATwoNoteChord_LeavesASingleNote()
    {
        var rig = new GripInspectorRig();
        var grip = rig.Grip(new() { [0] = 3, [1] = 5 });
        var shape = rig.Shape(grip, 0, 2);
        rig.Strum(new(0), grip);
        rig.Select(SoundSelectionKind.HandShape, [shape], []);

        rig.Row(0).ChordFretText = "";
        Assert.Equal(Loc["Inspector_Grip_NoteTip_LastNote"], rig.Row(1).NoteTip);
        rig.Vm.SaveFingeringCommand.Execute(null);

        Assert.Empty(rig.Level.Chords);
        var note = Assert.Single(rig.Level.Notes);
        Assert.Equal((1, 5, new FractionalPosition(0)), (note.StringIndex, note.Fret, note.Position));
        Assert.Equal(grip.Id, shape.TemplateId);
    }

    [Fact]
    public void TheOpeningsLastNote_CannotBeCleared_AndItsTooltipSaysSo()
    {
        var (rig, shape, note) = SingleNoteShape();
        rig.Select(SoundSelectionKind.HandShape, [shape], []);

        rig.Row(1).ChordFretText = "";

        Assert.False(rig.Vm.HasDraft);
        Assert.Equal("6", rig.Row(1).ChordFretText);
        Assert.Equal(Loc["Inspector_Grip_NoteTip_LastNote"], rig.Row(1).NoteTip);
        Assert.Contains(note, rig.Level.Notes);
    }

    [Fact]
    public void ReFrettingASingleNote_MovesIt_InPlace()
    {
        var (rig, shape, note) = SingleNoteShape();
        rig.Select(SoundSelectionKind.HandShape, [shape], []);

        rig.Row(1).ChordFretText = "7";
        Assert.Equal(6, note.Fret);
        rig.Vm.SaveFingeringCommand.Execute(null);

        Assert.Equal(7, Assert.Single(rig.Level.Notes).Fret);
        Assert.Empty(rig.Level.Chords);
    }

    [Fact]
    public void AShapeOverNothing_GreysTheNoteColumn_AndSaysWhy()
    {
        var rig = new GripInspectorRig();
        var shape = rig.Shape(rig.Grip(new() { [1] = 6, [2] = 8 }), 0, 2);
        rig.Select(SoundSelectionKind.HandShape, [shape], []);

        Assert.All(rig.Vm.Rows, row => Assert.False(row.CanEditNote));
        Assert.Equal(Loc["Inspector_Grip_NoteTip_NoOpening"], rig.Row(2).NoteTip);
        rig.Row(2).ChordFretText = "8";
        Assert.False(rig.Vm.HasDraft);
    }

    private static (GripInspectorRig Rig, HandShape Shape, GuitarNote Note) SingleNoteShape(int? ghosts = null)
    {
        var rig = new GripInspectorRig();
        var grip = rig.Grip(new() { [1] = 6, [2] = 8, [3] = 8 });
        var shape = rig.Shape(grip, 0, 4, ghosts);
        var note = new GuitarNote { Position = new(0), StringIndex = 1, Fret = 6 };
        rig.Level.Notes.Add(note);
        return (rig, shape, note);
    }
}
