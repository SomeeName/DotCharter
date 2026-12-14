using DotCharter.Presentation.Fakes.Editor.InspectorV2;
using DotCharter.Presentation.Screens.Editor.InspectorV2;

namespace DotCharter.Tests.Presentation.Editor.InspectorV2;

/// <summary>
///     A finding's fixes and the chord's shape options are staged like any other edit: the footer lists them, Undo all
///     takes them back and Apply hands them to the source with the rest.
/// </summary>
public sealed class InspectorSoundFixesTests
{
    private static readonly PendingKey Anchor = new(PendingFields.Anchor, null);

    private static InspectorSoundViewModel New(FakeInspectorSoundSource source) => new(source, FakeLocalization.KeysOnly(), TimeProvider.System);

    [Fact]
    public void AnOffAnchorChord_OffersMoveAnchorFirst_ThenDetails()
    {
        var vm = New(FakeInspectorSoundSource.OffAnchor());
        var finding = Assert.Single(vm.Findings);
        Assert.Equal(["L05", "E04"], finding.Codes);
        Assert.Equal([SoundFixKind.Anchor, SoundFixKind.Details], finding.Fixes.Select(f => f.Kind));
        Assert.Equal(1, finding.Fixes[0].Fret);
        // One fixable card: its own button does it, so there is no Fix all (the design hides it below two).
        Assert.False(vm.Shape.CanFixAll);
    }

    [Fact]
    public void MoveAnchor_StagesTheAnchor_AndSettlesTheFinding()
    {
        var source = FakeInspectorSoundSource.OffAnchor();
        var vm = New(source);
        vm.Shape.FindingRows[0].Fixes[0].Command.Execute(null);
        Assert.True(vm.Edits.IsStaged(Anchor));
        Assert.Equal(1, vm.Edits.Value(Anchor));
        Assert.Empty(vm.Findings);
        Assert.Single(vm.PendingItems);
        vm.ApplyCommand.Execute(null);
        Assert.Contains(source.Applied.Single(), e => e.Key == Anchor && e.Value == 1);
    }

    [Fact]
    public void UndoAll_TakesTheAnchorMoveBack()
    {
        var vm = New(FakeInspectorSoundSource.OffAnchor());
        vm.Shape.FixAllCommand.Execute(null);
        Assert.Empty(vm.Findings);
        vm.UndoAllCommand.Execute(null);
        Assert.Single(vm.Findings);
    }

    [Fact]
    public void Details_AsksTheSourceForTheIssuesArea_AndStagesNothing()
    {
        var source = FakeInspectorSoundSource.OffAnchor();
        var vm = New(source);
        vm.Shape.FindingRows[0].Fixes.Single(f => f.IsDetails).Command.Execute(null);
        Assert.Equal(1, source.DetailsShown);
        Assert.Equal(0, vm.Edits.Count);
    }

    [Fact]
    public void Refinger_FingersTheChordFromItsAnchor()
    {
        Assert.Equal([null, null, 2, 3, 1, null], SoundFindings.Refinger([null, 0, 3, 3, 2, 0], 2));
        Assert.Equal([1, 3, 4, null], SoundFindings.Refinger([5, 7, 7, null], 5));
    }

    [Fact]
    public void AnIndexFingerOffTheAnchor_OnItsOwn_OffersReFingerFirst_AndReFingerSettlesIt()
    {
        string[] labels = ["E", "A", "D", "G", "B", "E"];
        int?[] frets = [null, null, 6, 6, null, null];
        int?[] fingers = [null, null, 1, 2, null, null];
        var strings = labels.Select((l, i) => new SoundString(l, frets[i], fingers[i])).ToList();
        var sound = new SoundSnapshot(SoundKind.Chord, strings, StringColorLayout.Standard(6)) with { AnchorFret = 5, Name = "X" };
        var vm = New(new FakeInspectorSoundSource(sound));
        var e04 = Assert.Single(vm.Findings);
        Assert.Equal("E04", e04.Code);
        Assert.Equal([SoundFixKind.Refinger, SoundFixKind.Anchor, SoundFixKind.Details], e04.Fixes.Select(f => f.Kind));
        vm.Shape.FindingRows[0].Fixes[0].Command.Execute(null);
        Assert.Equal(2, vm.Edits.Value(new PendingKey(PendingFields.Finger, 2)));
        Assert.Equal(3, vm.Edits.Value(new PendingKey(PendingFields.Finger, 3)));
    }

    [Fact]
    public void TheShapeOptions_AndATypedName_AreStaged_AndTheNameReachesTheSource()
    {
        var source = FakeInspectorSoundSource.Chord();
        var vm = New(source);
        vm.Options.ToggleArpeggioCommand.Execute(null);
        vm.Options.SetNameCommand.Execute("Am7");
        Assert.True(vm.Options.IsArpeggio);
        Assert.Equal("Am7", vm.Name);
        Assert.Equal(2, vm.PendingItems.Count);
        vm.ApplyCommand.Execute(null);
        Assert.Equal("Am7", source.StagedName);
        Assert.Contains(source.Applied.Single(), e => e.Key.Field == PendingFields.Arpeggio && e.Value == 1);
    }

    [Fact]
    public void TypingTheChartsNameBack_TakesTheNameEditOut()
    {
        var vm = New(FakeInspectorSoundSource.Chord());
        var name = vm.Name;
        vm.Options.SetNameCommand.Execute("X");
        vm.Options.SetNameCommand.Execute(name);
        Assert.Equal(0, vm.Edits.Count);
    }
}
