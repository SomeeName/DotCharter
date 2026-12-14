using DotCharter.Presentation.Fakes.Editor.InspectorV2;
using DotCharter.Presentation.Screens.Editor.InspectorV2;

namespace DotCharter.Tests.Presentation.Editor.InspectorV2;

/// <summary>
///     The ghost cell of the upright neck (side layouts C and D, #1472): a fretted chord string toggles its
///     ghost flag as a staged edit that Apply hands to the source; a note or an unplayed string has none; and
///     the neck's columns run lowest string first.
/// </summary>
public sealed class InspectorSoundGhostTests
{
    private static InspectorSoundViewModel Vm(FakeInspectorSoundSource source) =>
        new(source, FakeLocalization.English(), TimeProvider.System);

    [Fact]
    public void ToggleGhost_OnAFrettedChordString_StagesIt_AndApplyHandsItOn()
    {
        var source = FakeInspectorSoundSource.Chord();
        using var vm = Vm(source);
        var row = vm.Columns.Single(r => r.Index == 2);
        Assert.True(row.CanGhost);
        Assert.False(row.IsGhost);

        row.GhostCommand!.Execute(2);

        Assert.True(row.IsGhost);
        Assert.True(row.IsStaged);
        Assert.Equal(2, vm.FocusString);
        Assert.True(vm.Board.Dots.Single(d => d.StringIndex == 2).IsGhost);
        Assert.Single(vm.PendingItems);
        vm.ApplyCommand.Execute(null);
        Assert.Contains(source.Applied.Single(), e => e.Key == new PendingKey(PendingFields.Ghost, 2) && e.Value == 1);
        Assert.True(source.Current.Strings[2].Ghost);
    }

    [Fact]
    public void AnOpenOrUnplayedString_AndANote_HaveNoGhost()
    {
        using var chord = Vm(FakeInspectorSoundSource.Chord());
        Assert.False(chord.Columns.Single(r => r.Index == 0).CanGhost);
        Assert.False(chord.Columns.Single(r => r.Index == 1).CanGhost);
        chord.Columns[0].GhostCommand!.Execute(0);
        Assert.False(chord.HasPending);

        using var note = Vm(FakeInspectorSoundSource.Note());
        Assert.All(note.Columns, r => Assert.False(r.CanGhost));
        note.Columns[3].GhostCommand!.Execute(3);
        Assert.False(note.HasPending);
    }

    [Fact]
    public void TheNeckColumns_RunLowestStringFirst_AndAreTheSameRowsAsTheTable()
    {
        using var vm = Vm(FakeInspectorSoundSource.Chord());
        Assert.Equal(Enumerable.Range(0, 6), vm.Columns.Select(r => r.Index));
        Assert.Equal(vm.Strings.Reverse(), vm.Columns);
        Assert.Equal("Ghost, string E", vm.Columns[0].GhostName);
    }
}
