namespace DotCharter.Tests.Services.Editing.Maintenance;

/// <summary>The chord-editing service on its own: merging the selected notes into a chord is one undo step.</summary>
public sealed class ChordEditingMaintenanceTests
{
    [Fact]
    public void Merging_selected_notes_into_a_chord_is_one_undo_step()
    {
        var h = new ChartPowerToolsTests.Harness();
        var level = h.State.ActiveLevel!;
        var low = new GuitarNote { Position = new FractionalPosition(10), StringIndex = 0, Fret = 3 };
        var high = new GuitarNote { Position = new FractionalPosition(10), StringIndex = 1, Fret = 5 };
        level.Notes.Add(low);
        level.Notes.Add(high);
        h.Selection.SelectedNotes.Add(low);
        h.Selection.SelectedNotes.Add(high);

        MaintenanceSlices.ChordEditing(h).MergeSelectedNotesIntoChords();

        Assert.Single(h.State.ActiveLevel!.Chords);
        h.History.Undo();
        Assert.Empty(h.State.ActiveLevel!.Chords);
        Assert.Equal(8, h.State.ActiveLevel!.Notes.Count);
        Assert.False(h.History.CanUndo);
    }
}
