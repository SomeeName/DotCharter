using DotCharter.Services.Editing.Highway;
using DotCharter.Tests.UI.ViewModels.Panels;

namespace DotCharter.Tests.Services.Editing.Highway;

/// <summary>One edit of the selected sounds is one undo step, on the selection or on the ladder's rung.</summary>
public sealed class SelectionMutationDispatcherTests
{
    private static SelectionMutationDispatcher Dispatcher(ChordLadderFixture f, Func<IReadOnlyList<Chord>?> ladder,
        List<IReadOnlyList<Chord>> described) =>
        new(f.Editor, f.Selection.SelectedNotes, f.Selection.SelectedChords, f.Keys, f.History, f.State, ladder,
            chords =>
            {
                described.Add(chords);
                return "applied";
            });

    [Fact]
    public void AChordEdit_ReachesEverySelectedChord_InOneUndoStep()
    {
        var f = new ChordLadderFixture();
        var described = new List<IReadOnlyList<Chord>>();

        Dispatcher(f, () => null, described).ApplyToChords(c => c.Accent = true);

        Assert.True(f.First.Accent);
        Assert.True(f.Second.Accent);
        Assert.False(f.Unrelated.Accent);
        Assert.Empty(described);

        f.History.Undo();
        Assert.False(f.First.Accent);
        Assert.False(f.Second.Accent);
        Assert.False(f.History.CanUndo);
    }

    [Fact]
    public void ALadderRung_ReachesItsChords_AndSaysHowFar()
    {
        var f = new ChordLadderFixture();
        var described = new List<IReadOnlyList<Chord>>();

        Dispatcher(f, () => [f.First, f.Unrelated], described).ApplyToChords(c => c.Accent = true);

        Assert.True(f.First.Accent);
        Assert.False(f.Second.Accent);
        Assert.True(f.Unrelated.Accent);
        Assert.Single(described);

        f.History.Undo();
        Assert.False(f.Unrelated.Accent);
    }

    [Fact]
    public void ChordTargets_AreTheLaddersOrTheSelection()
    {
        var f = new ChordLadderFixture();

        Assert.Equal([f.First, f.Second], Dispatcher(f, () => null, []).ChordTargets());
        Assert.Equal([f.Unrelated], Dispatcher(f, () => [f.Unrelated], []).ChordTargets());
    }

    [Fact]
    public void ANoteEdit_ReachesTheSelectedNotes_AndNothingWithoutASelection()
    {
        var f = new ChordLadderFixture();
        var dispatcher = Dispatcher(f, () => null, []);

        dispatcher.ApplyToNotes(n => n.Accent = true);
        Assert.False(f.History.CanUndo);

        var note = new GuitarNote { Fret = 3 };
        f.Editor.PlacedNotes.Add(note);
        f.Selection.SelectedNotes.Add(note);
        dispatcher.ApplyToNotes(n => n.Accent = true);

        Assert.True(note.Accent);
        f.History.Undo();
        Assert.False(note.Accent);
    }
}
