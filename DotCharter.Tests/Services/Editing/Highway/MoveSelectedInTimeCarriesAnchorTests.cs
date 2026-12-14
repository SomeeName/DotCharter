using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Highway.HighwayCommands;

namespace DotCharter.Tests.Services.Editing.Highway;

/// <summary>
///     moving selected notes in time in the editor takes the anchor sitting on them along, as one undo step, and
///     leaves an anchor that still governs a sound staying behind.
/// </summary>
public sealed class MoveSelectedInTimeCarriesAnchorTests
{
    private static FractionalPosition At(int beat) => new(beat);

    private static FractionalPosition Half(int beat) => new(beat, new Fraction(1, 2));

    private static (ChartLevel Level, HistoryService History) Rig()
    {
        var level = new ChartLevel();
        var state = new ProjectState();
        return (level, new HistoryService(new FakeAppLogger(), new EditingScope(state)));
    }

    private static bool Move(ChartLevel level, HistoryService history, params GuitarNote[] selected)
    {
        var scope = new MoveSelectedInTimeCommand.Scope(level.Notes, level.Chords, level.HandShapes, level.Anchors,
            selected, [], [], [], []);
        return new MoveSelectedInTimeCommand(scope, _ => new TimeShiftPlan(TimeShiftOutcome.Moved, p => p + new FractionalPosition(0, new Fraction(1, 2))), null)
            .Execute(history);
    }

    [Fact]
    public void TheAnchorOnAMovedNote_MovesWithIt_AndUndoPutsBoth()
    {
        var (level, history) = Rig();
        var note = new GuitarNote { Position = At(4), StringIndex = 2, Fret = 5 };
        level.Notes.Add(note);
        level.Anchors.Add(new FretAnchor(At(4), 5, 4));

        Assert.True(Move(level, history, note));

        Assert.Equal(Half(4), Assert.Single(level.Notes).Position);
        Assert.Equal(Half(4), Assert.Single(level.Anchors).Position);
        history.Undo();
        Assert.Equal(At(4), Assert.Single(level.Notes).Position);
        Assert.Equal(At(4), Assert.Single(level.Anchors).Position);
    }

    [Fact]
    public void AnAnchorStillGoverningAStayingNote_StaysPut()
    {
        var (level, history) = Rig();
        var note = new GuitarNote { Position = At(4), StringIndex = 2, Fret = 5 };
        level.Notes.Add(note);
        level.Notes.Add(new GuitarNote { Position = At(4), StringIndex = 3, Fret = 5 });
        level.Anchors.Add(new FretAnchor(At(4), 5, 4));

        Assert.True(Move(level, history, note));

        Assert.Equal(At(4), Assert.Single(level.Anchors).Position);
    }

    [Fact]
    public void ANoteWithNoAnchor_MovesAlone()
    {
        var (level, history) = Rig();
        var note = new GuitarNote { Position = At(4), StringIndex = 2, Fret = 5 };
        level.Notes.Add(note);
        level.Anchors.Add(new FretAnchor(At(0), 5, 4));

        Assert.True(Move(level, history, note));

        Assert.Equal(At(0), Assert.Single(level.Anchors).Position);
    }
}
