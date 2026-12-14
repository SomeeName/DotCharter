using DotCharter.Presentation.Contracts.Dialogs;
using DotCharter.Presentation.Screens.Dialogs;

namespace DotCharter.Tests.Presentation.Dialogs;

/// <summary>
///     The Beat dialog is the only place a charter edits one beat's tempo,
///     time signature and anchor, and its two time-moving cases are exact
///     opposites — which is why they belong in one file.
///     <list type="bullet">
///         <item>Editing the BPM must NOT move the beat: the tempo on a beat governs what follows it.</item>
///         <item>
///             Clearing the ANCHOR must move it — un-anchoring says "the tempo
///             map, not me, decides where this beat sits".
///         </item>
///     </list>
///     Both are only visible on a grid whose spacing does not already match its
///     printed BPM, which is why the fixtures move beat 4 off the grid first.
/// </summary>
public sealed class BeatViewModelTests
{
    private static BeatViewModel Open(ChartEditHarness h, int index)
    {
        var vm = new BeatViewModel(h.Services, h.Tempo);
        vm.Configure(new BeatRequest(h.Project.Beats[index], index));
        return vm;
    }

    [Fact]
    public void EditingTheBpm_DoesNotMoveTheEditedBeat()
    {
        var h = new ChartEditHarness();
        h.Project.Beats[4].Time = 2300;

        var vm = Open(h, 4);
        vm.Bpm = 90;
        vm.SaveCommand.Execute(null);

        Assert.True(ChartEditHarness.Answer(vm.Result));
        Assert.Equal(2300.0, h.Project.Beats[4].Time, 6);
        Assert.Equal(90.0, h.Project.Beats[4].Bpm, 6);
        Assert.Equal(2300.0 + 60000.0 / 90.0, h.Project.Beats[5].Time, 6);
    }

    [Fact]
    public void ClearingTheAnchor_MovesTheBeatBackOntoTheGrid()
    {
        var h = new ChartEditHarness();
        h.Project.Beats[4].Time = 2300;
        h.Project.Beats[4].IsAnchor = true;

        var vm = Open(h, 4);
        vm.IsAnchor = false;
        vm.SaveCommand.Execute(null);

        Assert.False(h.Project.Beats[4].IsAnchor);
        Assert.Equal(2000.0, h.Project.Beats[4].Time, 6);
        Assert.Equal(2500.0, h.Project.Beats[5].Time, 6);
    }

    [Fact]
    public void SettingTheAnchor_LeavesTheBeatWhereItIs()
    {
        var h = new ChartEditHarness();
        h.Project.Beats[4].Time = 2300;

        var vm = Open(h, 4);
        vm.IsAnchor = true;
        vm.SaveCommand.Execute(null);

        Assert.True(h.Project.Beats[4].IsAnchor);
        Assert.Equal(2300.0, h.Project.Beats[4].Time, 6);
    }

    /// <summary>A signature runs from the edited beat to the next signature change, and re-flags the downbeats.</summary>
    [Fact]
    public void ChangingTheSignature_PropagatesItAndMovesTheDownbeats()
    {
        var h = new ChartEditHarness();

        var vm = Open(h, 0);
        vm.BeatsInMeasure = 3;
        vm.SaveCommand.Execute(null);

        Assert.All(h.Project.Beats, b => Assert.Equal(3, b.BeatsInMeasure));
        Assert.True(h.Project.Beats[3].IsMeasure);
        Assert.False(h.Project.Beats[4].IsMeasure);
        h.History.Undo();
        Assert.All(h.Project.Beats, b => Assert.Equal(4, b.BeatsInMeasure));
    }

    [Fact]
    public void Open_ShowsTheBeatItWasGiven()
    {
        var h = new ChartEditHarness();
        h.Project.Beats[2].Bpm = 97;
        h.Project.Beats[2].IsAnchor = true;

        var vm = Open(h, 2);

        Assert.Equal(97, vm.Bpm);
        Assert.Equal(4, vm.BeatsInMeasure);
        Assert.Equal(4, vm.NoteDenominator);
        Assert.True(vm.IsAnchor);
    }

    [Fact]
    public void Save_OnALockedBeatMap_ChangesNothing_AndAnswersFalse()
    {
        var h = new ChartEditHarness();
        h.Project.IsBeatMapLocked = true;

        var vm = Open(h, 4);
        vm.Bpm = 60;
        vm.SaveCommand.Execute(null);

        Assert.False(ChartEditHarness.Answer(vm.Result));
        Assert.Equal(120, h.Project.Beats[4].Bpm);
    }

    [Fact]
    public void Esc_AnswersFalse_AndTouchesNothing()
    {
        var h = new ChartEditHarness();

        var vm = Open(h, 4);
        vm.Bpm = 60;
        Assert.True(vm.TryCancel());

        Assert.False(ChartEditHarness.Answer(vm.Result));
        Assert.False(h.History.CanUndo);
    }

    /// <summary>The fermata hold goes in with the rest of the dialog's edit, as one undo step.</summary>
    [Fact]
    public void AFermata_HoldsTheBeat_AsOneUndoStep()
    {
        var h = new ChartEditHarness();

        var vm = Open(h, 4);
        vm.HoldFermata = true;
        vm.FermataAmount = 2;
        vm.SaveCommand.Execute(null);

        Assert.True(ChartEditHarness.Answer(vm.Result));
        Assert.True(h.Project.Beats[4].HasFermata);
        Assert.Equal(3000.0, h.Project.Beats[5].Time, 6);
        h.History.Undo();
        Assert.False(h.Project.Beats[4].HasFermata);
        Assert.Equal(2500.0, h.Project.Beats[5].Time, 6);
        Assert.False(h.History.CanUndo);
    }

    [Fact]
    public void AFermata_InMs_KeepingLaterBeats_LeavesTheNextBarLine()
    {
        var h = new ChartEditHarness();

        var vm = Open(h, 4);
        vm.HoldFermata = true;
        vm.FermataInMs = true;
        vm.FermataAmount = 200;
        vm.KeepLaterBeatsInPlace = true;
        vm.SaveCommand.Execute(null);

        Assert.Equal(2700.0, h.Project.Beats[5].Time, 6);
        Assert.Equal(4000.0, h.Project.Beats[8].Time, 6);
    }

    [Fact]
    public void AFermata_ThatDoesNotFit_KeepsTheDialogOpen_AndChangesNothing()
    {
        var h = new ChartEditHarness();

        var vm = Open(h, 4);
        vm.HoldFermata = true;
        vm.FermataInMs = true;
        vm.FermataAmount = 1500;
        vm.KeepLaterBeatsInPlace = true;
        vm.SaveCommand.Execute(null);

        Assert.False(vm.Result.IsCompleted);
        Assert.False(h.History.CanUndo);
        Assert.False(h.Project.Beats[4].HasFermata);
        Assert.Equal(2500.0, h.Project.Beats[5].Time, 6);
    }

    [Fact]
    public void Conforms_to_its_contract() =>
        Assert.Empty(ContractConformanceTests.Violations(typeof(IBeatScreen), Open(new ChartEditHarness(), 4)));

    [Fact]
    public void A_tempo_point_opens_with_its_transition_and_can_be_deleted_as_one_undo_step()
    {
        var h = new ChartEditHarness();
        for (var i = 8; i < 16; i++) h.Project.Beats[i].Bpm = 150;
        var before = h.Project.Beats.Select(b => (b.Time, b.Bpm)).ToList();

        var vm = Open(h, 8);
        Assert.True(vm.CanDeletePoint);
        Assert.False(vm.IsProgressive);
        Assert.False(Open(h, 0).CanDeletePoint);
        Assert.False(Open(h, 5).CanDeletePoint);

        vm.DeletePointCommand.Execute(null);

        Assert.True(ChartEditHarness.Answer(vm.Result));
        Assert.All(h.Project.Beats, b => Assert.Equal(120, b.Bpm, 9));
        h.History.Undo();
        Assert.Equal(before, h.Project.Beats.Select(b => (b.Time, b.Bpm)).ToList());
    }

    [Fact]
    public void Progressive_with_later_beats_kept_glides_and_leaves_the_next_point_in_place()
    {
        var h = new ChartEditHarness();
        for (var i = 8; i < 16; i++) h.Project.Beats[i].Bpm = 150;
        var nextPoint = h.Project.Beats[8].Time;

        var vm = Open(h, 0);
        vm.Bpm = 100;
        vm.IsProgressive = true;
        vm.KeepLaterBeats = true;
        vm.SaveCommand.Execute(null);

        Assert.True(ChartEditHarness.Answer(vm.Result));
        Assert.Equal(nextPoint, h.Project.Beats[8].Time, 6);
        Assert.Equal(100, h.Project.Beats[0].Bpm, 9);
        Assert.True(h.Project.Beats[7].Bpm > h.Project.Beats[1].Bpm);
        Assert.True(Open(h, 0).IsProgressive);
    }

    [Fact]
    public void Keep_later_beats_starts_off_and_remembers_the_last_choice_for_the_session()
    {
        var h = new ChartEditHarness();

        var first = Open(h, 0);
        Assert.False(first.KeepLaterBeats);
        first.KeepLaterBeats = true;
        first.CancelCommand.Execute(null);

        Assert.True(Open(h, 0).KeepLaterBeats);
        Assert.False(Open(new ChartEditHarness(), 0).KeepLaterBeats);
    }

    [Fact]
    public void An_anchor_after_the_point_is_named_as_holding_the_beats()
    {
        var h = new ChartEditHarness();
        h.Project.Beats[12].IsAnchor = true;

        Assert.Equal("Held by anchor at M4", Open(h, 0).HeldByAnchor);
        Assert.Equal("", Open(h, 13).HeldByAnchor);
    }
}
