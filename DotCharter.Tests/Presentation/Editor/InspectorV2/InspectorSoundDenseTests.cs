using DotCharter.Presentation.Fakes.Editor.InspectorV2;
using DotCharter.Presentation.Screens.Editor.InspectorV2;

namespace DotCharter.Tests.Presentation.Editor.InspectorV2;

/// <summary>
///     The dense table of layouts C and D on the shared Sound view model: a cell stages its technique on
///     its own string, a flag toggles, the fret buttons step, the whole-sound panel sets every played
///     string (or only the picked one), and every icon cell carries a name for its tooltip.
/// </summary>
public sealed class InspectorSoundDenseTests
{
    private static InspectorSoundViewModel New(FakeInspectorSoundSource source) =>
        new(source, FakeLocalization.English(), TimeProvider.System);

    private static SoundCell CellOf(InspectorSoundViewModel vm, int stringIndex, string field, int value) =>
        vm.Strings.Single(r => r.Index == stringIndex).Cells.Single(g => g.Field == field).Cells.Single(c => c.Pick.Value == value);

    [Fact]
    public void ACell_StagesItsTechnique_OnItsOwnString_AndShowsSelected()
    {
        var vm = New(FakeInspectorSoundSource.Chord());
        var palm = CellOf(vm, 3, PendingFields.Mute, (int)MuteType.Palm);

        palm.Command.Execute(palm.Pick);

        Assert.Equal((int)MuteType.Palm, vm.Edits.Value(new PendingKey(PendingFields.Mute, 3)));
        Assert.Equal(1, vm.Edits.Count);
        Assert.True(palm.IsSelected);
        Assert.Equal(3, vm.FocusString);
    }

    [Fact]
    public void AFlagCell_TogglesOnAndOff()
    {
        var vm = New(FakeInspectorSoundSource.Chord());
        var vibrato = CellOf(vm, 2, PendingFields.Vibrato, 1);

        vibrato.Command.Execute(vibrato.Pick);
        Assert.Equal(1, vm.Edits.Value(new PendingKey(PendingFields.Vibrato, 2)));
        Assert.True(vibrato.IsSelected);

        vibrato.Command.Execute(vibrato.Pick);
        Assert.Equal(0, vm.Edits.Count);
        Assert.False(vibrato.IsSelected);
    }

    [Fact]
    public void TheFretButtons_StepTheFret_AndTakeAnOpenStringOut()
    {
        var vm = New(FakeInspectorSoundSource.Chord());
        var row = vm.Strings.Single(r => r.Index == 1);
        row.FretUp!.Command.Execute(row.FretUp.Pick);
        Assert.Equal(1, vm.Edits.Value(new PendingKey(PendingFields.Fret, 1)));
        row.FretDown!.Command.Execute(row.FretDown.Pick);
        row.FretDown.Command.Execute(row.FretDown.Pick);
        Assert.Null(vm.Edits.Value(new PendingKey(PendingFields.Fret, 1)));
    }

    [Fact]
    public void TheWholeSoundPanel_SetsEveryPlayedString_UntilAStringIsPicked()
    {
        var vm = New(FakeInspectorSoundSource.Chord());
        var harmonic = vm.WholeGroups.Single(g => g.Field == PendingFields.Harmonic);
        var natural = harmonic.Cells.Single(c => c.Pick.Value == (int)HarmonicType.Normal);

        natural.Command.Execute(natural.Pick);
        Assert.Equal(5, vm.Edits.Count);
        Assert.False(vm.Edits.IsStaged(new PendingKey(PendingFields.Harmonic, 0)));
        Assert.True(natural.IsSelected);

        vm.UndoAllCommand.Execute(null);
        vm.Pick(new InspectorBoardPick(4, 1, Edit: false));
        natural.Command.Execute(natural.Pick);
        Assert.Equal(1, vm.Edits.Count);
        Assert.Equal((int)HarmonicType.Normal, vm.Edits.Value(new PendingKey(PendingFields.Harmonic, 4)));
    }

    [Fact]
    public void TheBassColumn_ShowsOnlyOnABass()
    {
        var guitar = New(FakeInspectorSoundSource.Chord());
        var bass = New(FakeInspectorSoundSource.Variants.Single(v => v.Name == "Bass4").Create());
        Assert.DoesNotContain(guitar.DenseColumns, c => c.Field == PendingFields.PopSlap);
        Assert.Contains(bass.DenseColumns, c => c.Field == PendingFields.PopSlap);
    }

    [Fact]
    public void ANoteShowsOnlyItsOwnStringsRow()
    {
        var vm = New(FakeInspectorSoundSource.Note());
        Assert.Equal([3], vm.Strings.Where(r => r.IsShown).Select(r => r.Index));
    }

    [Fact]
    public void EveryIconCell_AndEveryIconHeader_IsNamed()
    {
        var vm = New(FakeInspectorSoundSource.Chord());
        var icons = vm.Strings.SelectMany(r => r.Cells).SelectMany(g => g.Cells).Where(c => c.HasGlyph).ToList();
        Assert.NotEmpty(icons);
        Assert.All(icons, c => Assert.Contains(", string ", c.Name));
        Assert.Contains(icons, c => c.Name == "Mute: Palm, string D");
        Assert.All(vm.DenseColumns.Where(c => c.HasGlyph), c => Assert.False(string.IsNullOrWhiteSpace(c.Caption)));
    }

    [Fact]
    public void AStagedTechnique_IsDescribedInTheFooter_AndSurvivesApply()
    {
        var source = FakeInspectorSoundSource.Chord();
        var vm = New(source);
        var accent = CellOf(vm, 2, PendingFields.Accent, 1);
        accent.Command.Execute(accent.Pick);

        Assert.Contains("Accent", vm.PendingItems.Single().Text);
        vm.ApplyStayCommand.Execute(null);
        Assert.True(source.Current.Strings[2].Techniques.Accent);
    }
}
