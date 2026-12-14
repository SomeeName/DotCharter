using DotCharter.Presentation.Fakes.Editor.InspectorV2;
using DotCharter.Presentation.Screens.Editor.InspectorV2;

namespace DotCharter.Tests.Presentation.Editor.InspectorV2;

/// <summary>
///     The parts of Inspector v3 the design added to the dense table, the Technique rows and the Shape board: the slide
///     target stepper, Pass other on a whole chord, the per-string dots and the Full board / Fit shape buttons.
/// </summary>
public sealed class InspectorSoundV3PartsTests
{
    private static InspectorSoundViewModel New(FakeInspectorSoundSource source) => new(source, FakeLocalization.KeysOnly(), TimeProvider.System);

    private static SoundCellGroup Group(InspectorSoundViewModel vm, int stringIndex, string field) =>
        vm.Strings.Single(r => r.Index == stringIndex).Cells.Single(c => c.Field == field);

    [Fact]
    public void TheSlideTarget_StartsAFretAboveTheString_StepsAndGoesBackToNone()
    {
        var vm = New(FakeInspectorSoundSource.Chord());
        var slide = Group(vm, 2, PendingFields.SlideTo);
        Assert.Equal("—", slide.Text);

        vm.SetCellCommand.Execute(slide.Cells[1].Pick);
        Assert.Equal(3, vm.Edits.Value(new PendingKey(PendingFields.SlideTo, 2)));
        Assert.Equal("3", Group(vm, 2, PendingFields.SlideTo).Text);

        vm.SetCellCommand.Execute(slide.Cells[0].Pick);
        vm.SetCellCommand.Execute(slide.Cells[0].Pick);
        Assert.Equal(1, vm.Edits.Value(new PendingKey(PendingFields.SlideTo, 2)));
        vm.SetCellCommand.Execute(slide.Cells[0].Pick);
        Assert.Null(vm.Edits.Value(new PendingKey(PendingFields.SlideTo, 2)));
    }

    [Fact]
    public void PassOther_OnOneStringOfAChord_IsSetOnEveryString()
    {
        var vm = New(FakeInspectorSoundSource.Chord());
        vm.SetCellCommand.Execute(Group(vm, 3, PendingFields.PassOther).Cells[0].Pick);
        Assert.All(Enumerable.Range(0, 6), i => Assert.Equal(1, vm.Edits.Value(new PendingKey(PendingFields.PassOther, i))));
        Assert.All(vm.Strings, r => Assert.True(r.Cells.Single(c => c.Field == PendingFields.PassOther).Cells[0].IsSelected));
    }

    [Fact]
    public void TheTechniqueRowsDots_ShowWhichStringsCarryIt_RingOff_DashNotPlayed()
    {
        var vm = New(FakeInspectorSoundSource.Chord());
        var mute = vm.WholeGroups.Single(g => g.Field == PendingFields.Mute);
        Assert.Equal(6, mute.Dots.Count);
        Assert.False(mute.Dots[0].IsPlayed);
        Assert.True(mute.Dots[1].IsSet);
        Assert.True(mute.Dots[2].IsOff);
        Assert.Contains("A", mute.DotsTip);
    }

    [Fact]
    public void FullBoard_ShowsTheWholeNeck_AndCloseUpBringsThePagerBack()
    {
        var vm = New(FakeInspectorSoundSource.Chord());
        vm.Shape.BoardCount = 6;
        vm.Shape.PageNextCommand.Execute(null);
        Assert.True(vm.Shape.CanFit);

        vm.Shape.ToggleFullBoardCommand.Execute(null);
        Assert.True(vm.Shape.IsFullBoard);
        Assert.False(vm.Shape.CanPagePrevious || vm.Shape.CanPageNext || vm.Shape.CanFit);
        Assert.Equal("InspectorV2_CloseUp", vm.Shape.FullBoardText);

        vm.Shape.ToggleFullBoardCommand.Execute(null);
        Assert.Equal(0, vm.Shape.BoardPage);
        Assert.False(vm.Shape.CanFit);
        Assert.Equal("InspectorV2_FullBoard", vm.Shape.FullBoardText);
    }

    [Fact]
    public void ANotesPosition_MovesStringAndFret_AndStagesFingerPickAndLength()
    {
        var vm = New(FakeInspectorSoundSource.Note());
        var note = vm.Note;
        Assert.Equal(3, note.Fret);
        Assert.True(note.Strings.Single(s => s.Value == 3).IsSelected);

        note.FretUpCommand.Execute(null);
        Assert.Equal(4, vm.Edits.Value(new PendingKey(PendingFields.Fret, 3)));
        note.Strings.Single(s => s.Value == 1).ChooseCommand.Execute(1);
        Assert.Equal(4, vm.Edits.Value(new PendingKey(PendingFields.Fret, 1)));
        Assert.Null(vm.Edits.Value(new PendingKey(PendingFields.Fret, 3)));
        Assert.True(note.Strings.Single(s => s.Value == 1).IsSelected);

        note.Fingers.Single(f => f.Value == 2).ChooseCommand.Execute(2);
        note.Picks.Single(p => p.Value == 1).ChooseCommand.Execute(1);
        note.LengthUpCommand.Execute(null);
        note.LengthUpCommand.Execute(null);
        Assert.Equal(2, vm.Edits.Value(new PendingKey(PendingFields.Finger, 1)));
        Assert.Equal(1, vm.Edits.Value(new PendingKey(PendingFields.Pick, 1)));
        Assert.Equal(2, vm.Edits.Value(new PendingKey(PendingFields.Length)));
        Assert.Equal(2, note.Length);
        Assert.True(note.Picks.Single(p => p.Value == 1).IsSelected);

        // A pick staged on the old string moves with the note.
        note.Strings.Single(s => s.Value == 2).ChooseCommand.Execute(2);
        Assert.Equal(1, vm.Edits.Value(new PendingKey(PendingFields.Pick, 2)));
        Assert.Equal("InspectorV2_NoteSummary(" + vm.Note.Strings[2].Caption + ", 4)", note.Summary);
    }

    [Fact]
    public void ANote_HasNoStringDots_AndShowsItsSlideTarget()
    {
        var vm = New(FakeInspectorSoundSource.Note());
        Assert.All(vm.WholeGroups, g => Assert.Empty(g.Dots));
        Assert.NotNull(vm.Note.SlideTo);
        Assert.Null(New(FakeInspectorSoundSource.Chord()).Note.SlideTo);
    }

    [Fact]
    public void SeveralSounds_StageMoveSteps_AndSetOnAllValues_KeepUnstages()
    {
        var vm = New(FakeInspectorSoundSource.Variants.Single(v => v.Name == "Multi").Create());
        var multi = vm.Multi;
        Assert.Equal("InspectorV2_NoneSet", multi.MoveSummary);

        multi.FretUp12Command.Execute(null);
        multi.FretDownCommand.Execute(null);
        multi.StringUpCommand.Execute(null);
        Assert.Equal(11, vm.Edits.Value(new PendingKey(PendingFields.MoveFret)));
        Assert.Equal(1, vm.Edits.Value(new PendingKey(PendingFields.MoveString)));
        Assert.Contains("+11", multi.MoveSummary);

        var mute = multi.Techniques.Single(r => r.Field == PendingFields.AllMute);
        mute.Choices.Single(c => c.Caption == "InspectorV2_Mute_Palm").ChooseCommand.Execute(2);
        var accent = multi.Flags.Single(r => r.Field == PendingFields.AllAccent);
        accent.Choices.Single(c => c.Caption == "+").ChooseCommand.Execute(1);
        Assert.Equal(2, vm.Edits.Value(new PendingKey(PendingFields.AllMute)));
        Assert.True(mute.Choices.Single(c => c.Value == 2).IsSelected);
        Assert.Equal("InspectorV2_All_Set(2)", multi.SetAllSummary);

        mute.Choices[0].ChooseCommand.Execute(mute.Choices[0].Value);
        Assert.False(vm.Edits.IsStaged(new PendingKey(PendingFields.AllMute)));
        Assert.True(mute.Choices[0].IsSelected);
        Assert.Equal(3, vm.Edits.Count);
    }
}
