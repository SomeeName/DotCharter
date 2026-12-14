using DotCharter.Presentation.Screens.Editor.InspectorV2;

namespace DotCharter.Tests.Presentation.Editor.InspectorV2;

/// <summary>
///     The pending edits every Inspector v2 layout reads and writes: a value differs from its base, so it is
///     staged; undo puts it back; commit makes the shown values the applied ones.
/// </summary>
public sealed class PendingSoundEditsTests
{
    private static PendingKey Fret(int s) => new(PendingFields.Fret, s);
    private static PendingKey Finger(int s) => new(PendingFields.Finger, s);

    private static PendingSoundEdits Loaded()
    {
        var edits = new PendingSoundEdits();
        edits.Load([new(Fret(0), null), new(Fret(1), 0), new(Fret(2), 2), new(Finger(2), 2)]);
        return edits;
    }

    [Fact]
    public void AValueThatDiffersFromItsBase_IsStaged_AndSettingItBack_UnstagesIt()
    {
        var edits = Loaded();
        edits.Set(Fret(2), 3);
        Assert.True(edits.IsStaged(Fret(2)));
        Assert.Equal([new PendingEdit(Fret(2), 2, 3)], edits.Staged);

        edits.Set(Fret(2), 2);
        Assert.False(edits.IsStaged(Fret(2)));
        Assert.Empty(edits.Staged);
    }

    [Fact]
    public void RevertingAFret_AlsoRevertsTheFingerStagedWithIt()
    {
        var edits = Loaded();
        edits.Set((Fret(2), 4), (Finger(2), 3));
        Assert.Equal(2, edits.Count);

        edits.Revert(Fret(2));
        Assert.Equal(0, edits.Count);
        Assert.Equal(2, edits.Value(Finger(2)));
    }

    [Fact]
    public void Commit_MakesTheShownValuesTheApplied_AndRevertAll_DropsEverything()
    {
        var edits = Loaded();
        edits.Set(Fret(0), 5);
        edits.Commit();
        Assert.Equal(0, edits.Count);
        Assert.Equal(5, edits.Base(Fret(0)));

        edits.Set((Fret(1), 7), (Fret(2), null));
        edits.RevertAll();
        Assert.Equal(0, edits.Count);
        Assert.Equal(0, edits.Value(Fret(1)));
    }

    [Fact]
    public void ABatchSet_RaisesChangedOnce()
    {
        var edits = Loaded();
        var raised = 0;
        edits.Changed += () => raised++;
        edits.Set((Fret(1), 1), (Fret(2), 1));
        Assert.Equal(1, raised);
    }

    [Fact]
    public void StagedEdits_KeepTheOrderTheyWereMadeIn()
    {
        var edits = Loaded();
        edits.Set(Fret(2), 5);
        edits.Set(Fret(0), 3);
        Assert.Equal([Fret(2), Fret(0)], edits.Staged.Select(e => e.Key));
    }

    [Theory]
    [InlineData(5, 5, 1)]
    [InlineData(7, 5, 3)]
    [InlineData(12, 5, 4)]
    public void ANewFret_GetsTheFingerItsDistanceFromTheAnchorSuggests(int fret, int anchor, int finger)
    {
        int?[] frets = [null, fret, null];
        int?[] fingers = [null, null, null];
        Assert.Equal(finger, ChordFingerSuggestion.For(frets, fingers, 1, anchor));
    }

    [Fact]
    public void ASuggestedFinger_SkipsOneAnotherFretAlreadyUses()
    {
        int?[] frets = [5, 5, null];
        int?[] fingers = [1, null, null];
        // String 1 at fret 6 would take finger 2; it is free, so it stays 2. Fret 5 on another string keeps 1.
        Assert.Equal(2, ChordFingerSuggestion.For([5, 6, null], [1, null, null], 1, 5));
        Assert.Equal(1, ChordFingerSuggestion.For(frets, fingers, 1, 5));
    }
}
