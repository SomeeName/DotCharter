using DotCharter.Tests.UI.ViewModels.Panels;
using DotCharter.UI.ViewModels.Panels;

namespace DotCharter.Tests.UI.ViewModels.Editor;

/// <summary>
///     The whole-chord Ignore chip ignores every string of the chord, and turning it off clears every string.
///     The Technique tab's per-string chip reads each string's own flag, so a write to the chord flag alone looked like
///     nothing happened. A per-string chip still sets only its own string.
/// </summary>
public sealed class ChordWholeIgnoreTests
{
    [Fact]
    public void TheWholeChordChip_IgnoresEveryString_InOneUndoStep_AndUndoRestoresBothLevels()
    {
        var f = new ChordLadderFixture();
        using var pages = InspectorStagedPagesTests.Pages(f, applyStep: false);
        f.Choose(ChordApplyRung.ThisChord);
        var chord = pages.Engine.Source as Chord ?? throw new InvalidOperationException("no chord on the page");
        chord.IgnoreDerived = true;

        pages.ChordTechnique.ChordIgnore = true;

        Assert.True(chord.Ignore);
        Assert.False(chord.IgnoreDerived);
        Assert.All(chord.ChordNotes, n => Assert.True(n.Ignore));
        Assert.True(pages.ChordTechnique.StringIgnore);
        Assert.Single(f.History.GetUndoSteps());

        f.History.Undo();
        pages.Refresh();

        Assert.False(chord.Ignore);
        Assert.All(chord.ChordNotes, n => Assert.False(n.Ignore));
        Assert.False(pages.ChordTechnique.StringIgnore);
        Assert.False(pages.ChordTechnique.ChordIgnore);
    }

    [Fact]
    public void TurningTheWholeChordChipOff_ClearsEveryString()
    {
        var f = new ChordLadderFixture();
        using var pages = InspectorStagedPagesTests.Pages(f, applyStep: false);
        f.Choose(ChordApplyRung.ThisChord);
        var chord = pages.Engine.Source as Chord ?? throw new InvalidOperationException("no chord on the page");
        chord.Ignore = true;
        chord.ChordNotes[0].Ignore = true;
        pages.Refresh();

        pages.ChordTechnique.ChordIgnore = false;

        Assert.False(chord.Ignore);
        Assert.All(chord.ChordNotes, n => Assert.False(n.Ignore));
    }

    [Fact]
    public void WithTheApplyStep_TheStagedWholeChordChip_ShowsOnTheStringChip_AndApplyWritesBothLevels()
    {
        var f = new ChordLadderFixture();
        using var pages = InspectorStagedPagesTests.Pages(f);
        f.Choose(ChordApplyRung.ThisChord);
        var chord = pages.Engine.Source as Chord ?? throw new InvalidOperationException("no chord on the page");

        pages.ChordTechnique.ChordIgnore = true;

        Assert.False(chord.Ignore);
        Assert.True(pages.ChordTechnique.StringIgnore);
        pages.Footer.ApplyCommand.Execute(null);

        Assert.True(chord.Ignore);
        Assert.All(chord.ChordNotes, n => Assert.True(n.Ignore));
        Assert.Single(f.History.GetUndoSteps());
    }

    [Fact]
    public void ThePerStringChip_SetsOnlyItsOwnString()
    {
        var f = new ChordLadderFixture();
        using var pages = InspectorStagedPagesTests.Pages(f, applyStep: false);
        f.Choose(ChordApplyRung.ThisChord);
        var chord = pages.Engine.Source as Chord ?? throw new InvalidOperationException("no chord on the page");

        pages.ChordTechnique.StringIgnore = true;

        Assert.False(chord.Ignore);
        Assert.Single(chord.ChordNotes, n => n.Ignore);
    }
}
