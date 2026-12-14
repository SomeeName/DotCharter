using DotCharter.Presentation.Fakes.Editor.InspectorV2;
using DotCharter.Presentation.Screens.Editor.InspectorV2;
using DotCharter.UI.Views.Editor.InspectorV2;

namespace DotCharter.Tests.Presentation.Editor.InspectorV2;

/// <summary>
///     The v3 footer bar and keys as the design has them: nothing selected has no bar, several sounds say only
///     "No changes" and apply in place, a chord with other uses offers "All N uses" (Shift+Enter), F then a digit
///     fingers a note too, "?" is read from the typed text so every keyboard layout reaches it, and several sounds
///     are counted as notes and chords in the head.
/// </summary>
public sealed class InspectorSoundFooterTests
{
    private static InspectorSoundViewModel New(FakeInspectorSoundSource source) => new(source, FakeLocalization.English(), TimeProvider.System);

    [Fact]
    public void NothingSelected_HasNoFooter()
    {
        var vm = New(new FakeInspectorSoundSource(SoundSnapshot.Nothing));
        Assert.False(vm.Footer.IsShown);
    }

    [Fact]
    public void SeveralSounds_SayNoChanges_WithoutKeys_AndApplyInPlace()
    {
        var source = FakeInspectorSoundSource.Variants.Single(v => v.Name == "Multi").Create();
        var vm = New(source);

        Assert.True(vm.Footer.IsShown);
        Assert.False(vm.Footer.IsStepping);
        Assert.Equal("No changes", vm.IdleHint);
        Assert.Equal("Apply", vm.Footer.ApplyText);

        vm.Edits.Set(new PendingKey(PendingFields.AllAccent), 1);
        vm.ApplyCommand.Execute(null);

        Assert.Single(source.Applied);
        Assert.Equal(0, source.Steps);
    }

    [Fact]
    public void SeveralSounds_HeadCountsNotesAndChords_InTheSingularToo()
    {
        var vm = New(new FakeInspectorSoundSource(new SoundSnapshot(SoundKind.Multi, [], StringColorLayout.Standard(6))
        {
            Count = 2, Selection = new SoundSelection(1, 1, 6, 0, "0:00.00", 0)
        }));
        Assert.Equal("1 note", vm.Title);
        Assert.Equal("selected · 1 chord", vm.Subtitle);

        var several = New(FakeInspectorSoundSource.Variants.Single(v => v.Name == "Multi").Create());
        Assert.Equal("10 notes", several.Title);
        Assert.Equal("selected · 2 chords", several.Subtitle);
    }

    [Fact]
    public void ANoteAndAChord_ShowTheKeysAndApplyAndNext()
    {
        var note = New(FakeInspectorSoundSource.Note());
        Assert.True(note.Footer.IsStepping);
        Assert.Contains("F finger", note.IdleHint, StringComparison.Ordinal);
        Assert.Equal("Apply & next ›", note.Footer.ApplyText);
        Assert.False(note.Footer.ShowsAllUses);
    }

    [Fact]
    public void AChordWithOtherUses_OffersAllUses_AndShiftEnterAppliesThere()
    {
        var source = FakeInspectorSoundSource.Chord();
        source.Show(source.Current with { Uses = 3 });
        var vm = New(source);
        Assert.True(vm.Footer.ShowsAllUses);
        Assert.Equal("All 3 uses", vm.Footer.AllUsesText);
        Assert.Contains(vm.Shortcuts, s => s.Keys == "Shift+Enter");

        vm.Edits.Set(new PendingKey(PendingFields.Mute, 2), 1);
        Assert.True(vm.HandleKey(SoundKey.Enter, shift: true));

        Assert.Single(source.AppliedToEveryUse);
        Assert.Empty(source.Applied);
        Assert.Equal(1, source.Steps);
        Assert.Equal("Applied to all 3 uses", vm.IdleHint);
    }

    [Fact]
    public void PlainApply_OnAChord_NeverReachesEveryUse()
    {
        var source = FakeInspectorSoundSource.Chord();
        source.Show(source.Current with { Uses = 3 });
        var vm = New(source);
        vm.Edits.Set(new PendingKey(PendingFields.Mute, 2), 1);

        vm.ApplyCommand.Execute(null);

        Assert.Single(source.Applied);
        Assert.Empty(source.AppliedToEveryUse);
    }

    [Fact]
    public void FThenADigit_FingersANote()
    {
        var vm = New(FakeInspectorSoundSource.Note());
        var stringIndex = vm.FocusString;

        Assert.True(vm.HandleKey(SoundKey.F));
        Assert.True(vm.HandleKey(SoundKey.Digit, digit: 2));

        Assert.Equal(2, vm.Edits.Value(new PendingKey(PendingFields.Finger, stringIndex)));
        Assert.Equal(3, vm.Edits.Value(new PendingKey(PendingFields.Fret, stringIndex)));
    }

    [Fact]
    public void TheQuestionMark_IsReadFromTheTypedText_NotOneKey()
    {
        Assert.Equal(SoundKey.Help, InspectorV2Keys.MapText("?"));
        Assert.Null(InspectorV2Keys.MapText("ß"));
        Assert.Null(InspectorV2Keys.Map(Avalonia.Input.Key.OemQuestion, Avalonia.Input.KeyModifiers.Shift));
    }

    [Fact]
    public void ABendCurveStagedInTheEditor_IsAPendingEdit_AndItsUndoDropsIt()
    {
        var source = FakeInspectorSoundSource.Note();
        var vm = New(source);
        var at = vm.FocusString;

        source.StageBend(at);

        Assert.True(vm.HasPending);
        Assert.Equal("Bend " + source.Current.Strings[at].Label, vm.Shape.BendsSummary);
        vm.PendingItems.Single().UndoCommand.Execute(null);
        Assert.False(vm.HasPending);
        Assert.Empty(source.StagedBendStrings);
    }
}
