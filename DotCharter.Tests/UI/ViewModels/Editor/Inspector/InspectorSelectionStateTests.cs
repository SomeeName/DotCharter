using DotCharter.UI.ViewModels.Editor;
using DotCharter.UI.ViewModels.Editor.Inspector;

namespace DotCharter.Tests.UI.ViewModels.Editor.Inspector;

/// <summary>
///     The Sound tab's card matrix (04-inspector-redesign.md §3): which kind a
///     selection is, and which cards each kind shows.
/// </summary>
public sealed class InspectorSelectionStateTests
{
    private static InspectorSelectionState State(int notes, int chords, int shapes) =>
        new(Enumerable.Range(0, notes).Select(_ => new GuitarNote()).ToList(),
            Enumerable.Range(0, chords).Select(_ => new Chord()).ToList(),
            Enumerable.Range(0, shapes).Select(_ => new HandShape()).ToList(),
            FakeLocalization.English());

    [Theory]
    [InlineData(0, 0, 0, SoundSelectionKind.Empty)]
    [InlineData(1, 0, 0, SoundSelectionKind.Note)]
    [InlineData(0, 1, 0, SoundSelectionKind.Chord)]
    [InlineData(0, 0, 1, SoundSelectionKind.HandShape)]
    [InlineData(0, 1, 1, SoundSelectionKind.ShapeAndSounds)]
    [InlineData(3, 0, 0, SoundSelectionKind.MultiSame)]
    [InlineData(0, 2, 0, SoundSelectionKind.MultiSame)]
    [InlineData(1, 1, 0, SoundSelectionKind.MultiMixed)]
    public void TheKind_FollowsTheCountsInPriorityOrder(int notes, int chords, int shapes, SoundSelectionKind expected) =>
        Assert.Equal(expected, State(notes, chords, shapes).SelectionKind);

    // notes, chords, shapes → span, note technique, chord technique, note bends, chord bends, bend summary
    [Theory]
    [InlineData(1, 0, 0, false, true, false, true, false, false)]
    [InlineData(0, 1, 0, false, false, true, false, true, false)]
    [InlineData(0, 0, 1, true, false, false, false, false, false)]
    [InlineData(0, 1, 1, true, false, true, false, false, false)]
    [InlineData(2, 0, 0, false, true, false, false, false, true)]
    [InlineData(1, 1, 0, false, true, false, false, false, true)]
    [InlineData(0, 0, 0, false, false, false, false, false, false)]
    public void EachKind_ShowsItsOwnCards(int notes, int chords, int shapes, bool span, bool noteTechnique,
        bool chordTechnique, bool noteBends, bool chordBends, bool bendSummary)
    {
        var state = State(notes, chords, shapes);

        Assert.Equal(span, state.ShowSpanCard);
        Assert.Equal(noteTechnique, state.ShowNoteTechnique);
        Assert.Equal(chordTechnique, state.ShowChordTechnique);
        Assert.Equal(noteBends, state.ShowNoteBends);
        Assert.Equal(chordBends, state.ShowChordBends);
        Assert.Equal(bendSummary, state.ShowBendSummary);
    }

    [Fact]
    public void TheSummary_NamesWhatIsSelected()
    {
        var loc = FakeLocalization.English();

        Assert.Equal(loc["Inspector_Selection_None"], State(0, 0, 0).SelectionSummary);
        Assert.Equal(loc["Inspector_Selection_NoteSingular"], State(1, 0, 0).SelectionSummary);
        Assert.Equal(loc.Format("Inspector_Selection_ChordsPlural", 2), State(0, 2, 0).SelectionSummary);
        Assert.Equal(loc.Format("Inspector_Selection_Mixed", 1, 2), State(1, 2, 0).SelectionSummary);
        Assert.Equal(loc.Plural("Inspector_Scope_SoundsOne", "Inspector_Scope_Sounds", 3), State(1, 2, 0).AppliesToLabel);
    }

    [Fact]
    public void TheState_ReadsTheListsLive()
    {
        var notes = new List<GuitarNote>();
        var state = new InspectorSelectionState(notes, [], [], FakeLocalization.English());
        Assert.Equal(SoundSelectionKind.Empty, state.SelectionKind);

        notes.Add(new GuitarNote());

        Assert.Equal(SoundSelectionKind.Note, state.SelectionKind);
    }

    [Fact]
    public void EveryDerivedName_IsAPropertyOfTheState() =>
        Assert.All(InspectorSelectionState.DerivedPropertyNames,
            name => Assert.NotNull(typeof(InspectorSelectionState).GetProperty(name)));
}
