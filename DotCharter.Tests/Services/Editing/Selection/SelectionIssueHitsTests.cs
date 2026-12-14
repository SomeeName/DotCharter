using DotCharter.Services.Editing.Selection;

namespace DotCharter.Tests.Services.Editing.Selection;

/// <summary>The inspector's "findings on the selection" filter, without the inspector.</summary>
public sealed class SelectionIssueHitsTests
{
    private static ArrangementIssue OnNote(GuitarNote note) =>
        new(ArrangementIssueType.NoteOutsideAnchorRange, "note", Note: note);

    private static ArrangementIssue OnChord(Chord chord) =>
        new(ArrangementIssueType.NoteOutsideAnchorRange, "chord", Chord: chord);

    private static ArrangementIssue OnHandShape(HandShape handShape) =>
        new(ArrangementIssueType.NoteOutsideAnchorRange, "shape", HandShape: handShape);

    [Fact]
    public void KeepsOnlyTheIssuesThatPointAtASelectedNoteChordOrHandShape()
    {
        var note = new GuitarNote();
        var chord = new Chord();
        var shape = new HandShape();
        var issues = new[] { OnNote(note), OnNote(new GuitarNote()), OnChord(chord), OnChord(new Chord()), OnHandShape(shape) };

        var hits = new SelectionIssueHits().Read([note], [chord], [shape], issues);

        Assert.Equal([issues[0], issues[2], issues[4]], hits);
    }

    [Fact]
    public void AnEmptySelection_HasNoHits()
    {
        var hits = new SelectionIssueHits().Read([], [], [], [OnNote(new GuitarNote())]);
        Assert.Empty(hits);
    }

    /// <summary>The bound properties read the SAME list until the memo is dropped.</summary>
    [Fact]
    public void TheListIsKeptUntilInvalidated()
    {
        var note = new GuitarNote();
        var other = new GuitarNote();
        var hits = new SelectionIssueHits();

        var first = hits.Read([note], [], [], [OnNote(note)]);
        Assert.Same(first, hits.Read([other], [], [], [OnNote(other), OnNote(note)]));

        hits.Invalidate();
        var fresh = hits.Read([other], [], [], [OnNote(other)]);
        Assert.NotSame(first, fresh);
        Assert.Same(other, Assert.Single(fresh).Note);
    }
}
