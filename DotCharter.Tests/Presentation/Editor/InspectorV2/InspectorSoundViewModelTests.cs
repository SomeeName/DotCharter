using DotCharter.Presentation.Fakes.Editor.InspectorV2;
using DotCharter.Presentation.Screens.Editor.InspectorV2;

namespace DotCharter.Tests.Presentation.Editor.InspectorV2;

/// <summary>
///     The shared Sound view model every Inspector v2 layout binds: a plain board click selects, Shift+click
///     edits, the keyboard follows the prototype's shortcuts, and Apply hands the pending edits to the source.
/// </summary>
public sealed class InspectorSoundViewModelTests
{
    private readonly ManualClock _clock = new();

    private sealed class ManualClock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan by) => _now += by;
    }

    private InspectorSoundViewModel New(FakeInspectorSoundSource source) => new(source, FakeLocalization.KeysOnly(), _clock);

    private static PendingKey Fret(int s) => new(PendingFields.Fret, s);

    [Fact]
    public void APlainClick_SelectsTheStringAndFret_AndStagesNothing()
    {
        var vm = New(FakeInspectorSoundSource.Chord());
        vm.Pick(new InspectorBoardPick(3, 7, Edit: false));
        Assert.Equal(3, vm.FocusString);
        Assert.Equal(7, vm.FocusFret);
        Assert.Equal(0, vm.Edits.Count);
        Assert.Equal(3, vm.Board.FocusString);
    }

    [Fact]
    public void AShiftClick_PlacesTheFret_AndSuggestsAFinger()
    {
        var vm = New(FakeInspectorSoundSource.Chord());
        vm.Pick(new InspectorBoardPick(5, 3, Edit: true));
        Assert.Equal(3, vm.Edits.Value(Fret(5)));
        Assert.True(vm.Edits.IsStaged(Fret(5)));
        Assert.NotNull(vm.Edits.Value(new PendingKey(PendingFields.Finger, 5)));
        Assert.True(vm.HasPending);
    }

    [Fact]
    public void AShiftClickOnTheFretAChordStringAlreadyHolds_ClearsThatString()
    {
        var source = FakeInspectorSoundSource.Chord();
        var vm = New(source);
        var held = source.Current.Strings[2].Fret!.Value;
        vm.Pick(new InspectorBoardPick(2, held, Edit: true));
        Assert.Null(vm.Edits.Value(Fret(2)));
    }

    [Fact]
    public void AShiftClickOnANote_MovesIt_ToTheClickedStringAndFret()
    {
        var source = FakeInspectorSoundSource.Note();
        var vm = New(source);
        var from = source.Current.Strings.Select((s, i) => (s, i)).Single(p => p.s.Fret is not null).i;
        var to = from == 0 ? 1 : 0;
        vm.Pick(new InspectorBoardPick(to, 9, Edit: true));
        Assert.Equal(9, vm.Edits.Value(Fret(to)));
        Assert.Null(vm.Edits.Value(Fret(from)));
    }

    [Fact]
    public void Apply_HandsTheStagedEditsToTheSource_ThenStepsToTheNextSound()
    {
        var source = FakeInspectorSoundSource.Chord();
        var vm = New(source);
        vm.Pick(new InspectorBoardPick(5, 3, Edit: true));
        vm.ApplyCommand.Execute(null);
        Assert.Contains(source.Applied.Single(), e => e.Key == Fret(5) && e.Value == 3);
        Assert.Equal(1, source.Steps);
        Assert.False(vm.HasPending);
    }

    [Fact]
    public void ApplyAndStay_DoesNotStep_AndUndoAll_DropsTheEdits()
    {
        var source = FakeInspectorSoundSource.Chord();
        var vm = New(source);
        vm.Pick(new InspectorBoardPick(5, 3, Edit: true));
        vm.UndoAllCommand.Execute(null);
        Assert.False(vm.HasPending);

        vm.Pick(new InspectorBoardPick(5, 3, Edit: true));
        vm.ApplyStayCommand.Execute(null);
        Assert.Equal(0, source.Steps);
        Assert.Single(source.Applied);
    }

    [Fact]
    public void TwoDigitsTypedQuickly_JoinIntoOneFret_ButNotAfterAPause()
    {
        var vm = New(FakeInspectorSoundSource.Chord());
        vm.Pick(new InspectorBoardPick(1, 0, Edit: false));
        Assert.True(vm.HandleKey(SoundKey.Digit, digit: 1));
        _clock.Advance(TimeSpan.FromMilliseconds(300));
        vm.HandleKey(SoundKey.Digit, digit: 2);
        Assert.Equal(12, vm.Edits.Value(Fret(1)));

        _clock.Advance(TimeSpan.FromSeconds(2));
        vm.HandleKey(SoundKey.Digit, digit: 3);
        Assert.Equal(3, vm.Edits.Value(Fret(1)));
    }

    [Fact]
    public void ArrowsPickTheString_XMutesIt_LeftRightNudgeTheFret_EscapeUndoes()
    {
        var source = FakeInspectorSoundSource.Chord();
        var vm = New(source);
        Assert.Equal(InspectorSoundViewModel.AllStrings, vm.FocusString);
        vm.HandleKey(SoundKey.Up);
        Assert.Equal(0, vm.FocusString);
        vm.HandleKey(SoundKey.Up);
        Assert.Equal(1, vm.FocusString);
        vm.HandleKey(SoundKey.Down);
        vm.HandleKey(SoundKey.Down);
        Assert.Equal(InspectorSoundViewModel.AllStrings, vm.FocusString);

        vm.HandleKey(SoundKey.Up);
        vm.HandleKey(SoundKey.Up);
        vm.HandleKey(SoundKey.X);
        Assert.Null(vm.Edits.Value(Fret(1)));
        vm.HandleKey(SoundKey.Escape);
        Assert.False(vm.HasPending);

        var before = source.Current.Strings[2].Fret!.Value;
        vm.HandleKey(SoundKey.Up);
        vm.HandleKey(SoundKey.Right);
        Assert.Equal(before + 1, vm.Edits.Value(Fret(2)));
    }

    [Fact]
    public void WithAllStringsPicked_TypingAShape_FillsTheStringsFromTheLowest()
    {
        var vm = New(FakeInspectorSoundSource.Chord());
        foreach (var c in "x02210")
        {
            if (c == 'x') vm.HandleKey(SoundKey.X);
            else vm.HandleKey(SoundKey.Digit, digit: c - '0');
        }
        Assert.Equal<int?>([null, 0, 2, 2, 1, 0], Enumerable.Range(0, 6).Select(i => vm.Edits.Value(Fret(i))).ToArray());
    }

    [Fact]
    public void MCyclesTheMute_AndHTogglesTheHammerOn_OnThePickedString()
    {
        var vm = New(FakeInspectorSoundSource.Chord());
        vm.Pick(new InspectorBoardPick(2, 2, Edit: false));
        vm.HandleKey(SoundKey.M);
        Assert.Equal((int)MuteType.Palm, vm.Edits.Value(new PendingKey(PendingFields.Mute, 2)));
        vm.HandleKey(SoundKey.M);
        Assert.Equal((int)MuteType.Full, vm.Edits.Value(new PendingKey(PendingFields.Mute, 2)));
        vm.HandleKey(SoundKey.H);
        Assert.Equal((int)HopoType.HammerOn, vm.Edits.Value(new PendingKey(PendingFields.Legato, 2)));
        vm.HandleKey(SoundKey.H);
        Assert.Equal((int)HopoType.None, vm.Edits.Value(new PendingKey(PendingFields.Legato, 2)));
    }

    [Fact]
    public void ANewSoundFromTheSource_ReloadsTheBaseline_AndDropsWhatWasStaged()
    {
        var source = FakeInspectorSoundSource.Chord();
        var vm = New(source);
        vm.Pick(new InspectorBoardPick(5, 3, Edit: true));
        source.Show(FakeInspectorSoundSource.Note().Current);
        Assert.False(vm.HasPending);
        Assert.True(vm.IsNote);
    }

    [Fact]
    public void AFretOutsideTheAnchor_IsAFinding_AndRingsItsDot()
    {
        var vm = New(FakeInspectorSoundSource.Chord());
        vm.Pick(new InspectorBoardPick(5, 9, Edit: true));
        var finding = Assert.Single(vm.Findings, f => f.Code == "L05");
        Assert.Contains(5, finding.Strings);
        Assert.Contains(vm.Board.Dots, d => d.StringIndex == 5 && d.IsFinding);
    }

    [Fact]
    public void TheFooter_SaysNoChanges_ThenListsEachEdit_WhichUndoesOnItsOwn()
    {
        var vm = New(FakeInspectorSoundSource.Chord());
        Assert.False(vm.HasPending);
        vm.Pick(new InspectorBoardPick(5, 3, Edit: true));
        var item = Assert.Single(vm.PendingItems, i => i.Text.Contains("InspectorV2_Field_Fret"));
        item.UndoCommand.Execute(null);
        Assert.False(vm.HasPending);
    }
}
