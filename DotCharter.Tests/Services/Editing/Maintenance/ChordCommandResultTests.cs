using DotCharter.Presentation;
using DotCharter.Services.Editing;

namespace DotCharter.Tests.Services.Editing.Maintenance;

/// <summary>
///     The chord, ghost-gem and hand-position verbs report through a <see cref="CommandResult" /> and no
///     longer write the status bar themselves (#1667): the caller shows the result, and says the same line.
/// </summary>
public sealed class ChordCommandResultTests
{
    private static string Text(CommandResult result) => CommandResultText.Format(result, FakeLocalization.English());

    private static ChartPowerToolsTests.Harness Setup()
    {
        var h = new ChartPowerToolsTests.Harness();
        var level = h.State.ActiveLevel!;
        level.Notes.Clear();
        level.Notes.Add(new GuitarNote { Position = new FractionalPosition(2), StringIndex = 0, Fret = 5 });
        level.Notes.Add(new GuitarNote { Position = new FractionalPosition(2), StringIndex = 1, Fret = 7 });
        foreach (var note in level.Notes) h.Selection.SelectedNotes.Add(note);
        return h;
    }

    [Fact]
    public void Merge_ReportsTheNotesAndChordsInTheResult_AndLeavesTheStatusBarToTheCaller()
    {
        var h = Setup();
        h.State.MainDisplayMessage = "untouched";

        var result = h.Maintenance.MergeSelectedNotesIntoChords();

        Assert.True(result.Succeeded);
        Assert.Equal("untouched", h.State.MainDisplayMessage);
        Assert.Equal("Status_NotesMergedIntoChordsOne", result.ResolvedKey);
        Assert.Equal(FakeLocalization.English().PluralWith("Status_NotesMergedIntoChordsOne", "Status_NotesMergedIntoChords", 1, 2, 1),
            Text(result));
    }

    [Fact]
    public void Merge_WithNothingSelected_IsNothingToDo()
    {
        var h = Setup();
        h.Selection.ClearAll();

        var result = h.Maintenance.MergeSelectedNotesIntoChords();

        Assert.Equal(CommandOutcome.NothingToDo, result.Outcome);
        Assert.Equal("Status_MergeChord_NoCandidates", result.Key);
    }

    [Fact]
    public void Split_ReportsTheChordCountThatPicksTheForm()
    {
        var h = Setup();
        h.Maintenance.MergeSelectedNotesIntoChords();
        h.Selection.ClearAll();
        h.Selection.SelectedChords.Add(h.State.ActiveLevel!.Chords[0]);

        var result = h.Maintenance.SplitSelectedChordsIntoNotes();

        Assert.True(result.Succeeded);
        Assert.Equal("Status_ChordsSplitIntoNotesOne", result.ResolvedKey);
        Assert.Equal([1, 2], result.Args);
    }

    [Fact]
    public void ANoteFlagToggleWithNoChordsSelected_RefusesWithItsKey()
    {
        var h = Setup();
        h.Selection.ClearAll();

        var result = h.Maintenance.ToggleSelectedChordSplit();

        Assert.Equal(CommandOutcome.NothingToDo, result.Outcome);
        Assert.Equal("Status_NoChordsSelected", result.Key);
    }

    [Fact]
    public void ASuccessfulFlagToggle_HasNothingToSay()
    {
        var h = Setup();
        h.Maintenance.MergeSelectedNotesIntoChords();
        h.Selection.ClearAll();
        h.Selection.SelectedChords.Add(h.State.ActiveLevel!.Chords[0]);

        Assert.True(h.Maintenance.ToggleSelectedChordSplit().IsSilent);
    }

    [Fact]
    public void ASilentResult_LeavesTheStatusBarAlone()
    {
        var state = new DotCharter.Services.State.ProjectState { MainDisplayMessage = "kept" };

        state.Show(CommandResult.Silent, FakeLocalization.English());

        Assert.Equal("kept", state.MainDisplayMessage);
    }

    [Fact]
    public void GhostGems_WithNothingToGhost_ReportsItsRefusal()
    {
        var h = Setup();
        h.Selection.ClearAll();
        h.State.ActiveLevel!.Notes.Clear();

        var result = h.Maintenance.ToggleGhostGems();

        Assert.Equal(CommandOutcome.NothingToDo, result.Outcome);
        Assert.Equal("Status_GhostGems_None", result.Key);
    }
}
