using System.Globalization;
using DotCharter.Presentation.Contracts.Dialogs;
using DotCharter.Presentation.Screens.Dialogs;
using DotCharter.Tests.Services.Editing.Maintenance;
using DotCharter.Tests.Services.Tempo;

namespace DotCharter.Tests.Presentation.Dialogs;

/// <summary>
///     Tempo map ▸ Align beat grid to notes (#403): the dialog opens with the measured
///     offset in the box, says how far the notes sit from the grid now and after the
///     move the box holds, and Apply moves the grid through the maintenance verb.
/// </summary>
public sealed class AlignBeatGridViewModelTests
{
    [Fact]
    public void Opens_WithTheMeasuredOffset_AndBothReadouts()
    {
        var h = Build(gridErrorMs: -121);

        var vm = Open(h);

        Assert.True(vm.HasEstimate);
        Assert.Equal(121, vm.OffsetMs, 0.5);
        Assert.NotEqual(vm.OffNowText, vm.OffAfterText);
        Assert.Contains("121", vm.EstimateText, StringComparison.Ordinal);
        Assert.Contains(BeatGridFixtures.NotePositions().Count.ToString(CultureInfo.InvariantCulture), vm.EstimateText,
            StringComparison.Ordinal);
    }

    /// <summary>"After" follows the box: a zero move reads exactly what "now" reads.</summary>
    [Fact]
    public void TheAfterReadout_FollowsTheOffset()
    {
        var vm = Open(Build(gridErrorMs: -121));
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        vm.OffsetMs = 0;

        Assert.Equal(vm.OffNowText, vm.OffAfterText);
        Assert.Contains(nameof(IAlignBeatGridScreen.OffAfterText), raised);
    }

    [Fact]
    public async Task Apply_MovesTheGrid_AsOneUndoStep_AndAnswersTrue()
    {
        var h = Build(gridErrorMs: -121);
        var firstBeat = h.State.ActiveProject!.Beats[0].Time;
        var vm = Open(h);

        vm.ApplyCommand.Execute(null);

        Assert.True(vm.Result.IsCompletedSuccessfully);
        Assert.True(await vm.Result);
        Assert.Equal(firstBeat + vm.OffsetMs, h.State.ActiveProject!.Beats[0].Time, 6);
        h.History.Undo();
        Assert.Equal(firstBeat, h.State.ActiveProject!.Beats[0].Time, 6);
    }

    [Fact]
    public async Task Apply_OnALockedBeatMap_AnswersFalse()
    {
        var h = Build(gridErrorMs: -121);
        h.State.ActiveProject!.IsBeatMapLocked = true;
        var vm = Open(h);

        vm.ApplyCommand.Execute(null);

        Assert.True(vm.Result.IsCompleted);
        Assert.False(await vm.Result);
        Assert.False(h.History.CanUndo);
    }

    [Fact]
    public void TooFewNotes_LeavesTheOffsetToTheUser()
    {
        var h = Build(gridErrorMs: -121);
        h.State.ActiveLevel!.Notes.Clear();

        var vm = Open(h);

        Assert.False(vm.HasEstimate);
        Assert.Equal(0, vm.OffsetMs);
        Assert.Equal(FakeLocalization.English()["Dialog_AlignBeatGrid_NoEstimate"], vm.EstimateText);
    }

    [Fact]
    public async Task Cancel_AnswersFalse_AndMovesNothing()
    {
        var h = Build(gridErrorMs: -121);
        var vm = Open(h);

        vm.CancelCommand.Execute(null);

        Assert.True(vm.Result.IsCompleted);
        Assert.False(await vm.Result);
        Assert.False(h.History.CanUndo);
    }

    /// <summary>"Start M1 at" (#1173) and the ms box are one value: typing either moves the other.</summary>
    [Fact]
    public void StartM1At_AndTheMsBox_StayInStep()
    {
        var h = Build(gridErrorMs: -121);
        var firstBeat = h.State.ActiveProject!.Beats[0].Time;
        var vm = Open(h);
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        vm.StartSeconds = 12.5;

        Assert.Equal(12500 - firstBeat, vm.OffsetMs, 6);
        Assert.Contains(nameof(IAlignBeatGridScreen.OffsetMs), raised);

        vm.OffsetMs = 250;

        Assert.Equal((firstBeat + 250) / 1000.0, vm.StartSeconds, 9);
        Assert.Contains(nameof(IAlignBeatGridScreen.StartSeconds), raised);
    }

    /// <summary>No ±1000 ms limit on a typed start, and never a first beat before 0:00.</summary>
    [Fact]
    public void StartM1At_HasNo1000MsLimit_AndStopsAt0()
    {
        var vm = Open(MoveBeatGridTests.Build());

        vm.StartSeconds = 30;
        Assert.Equal(26000, vm.OffsetMs, 6);

        vm.StartSeconds = 0.5;
        Assert.Equal(-3500, vm.OffsetMs, 6);
        Assert.Equal(-4000, vm.MinOffsetMs);

        vm.StartSeconds = -2;
        Assert.Equal(0, vm.StartSeconds, 9);
        Assert.Equal(-4000, vm.OffsetMs, 6);
    }

    /// <summary>Apply after a typed start lands the first beat exactly there, notes kept, one undo step.</summary>
    [Fact]
    public async Task Apply_AfterATypedStart_PutsTheFirstBeatThere()
    {
        var h = MoveBeatGridTests.Build();
        var times = MoveBeatGridTests.NoteTimes(h);
        var spacing = MoveBeatGridTests.Spacing(h.State.ActiveProject!.Beats);
        var vm = Open(h);

        vm.StartSeconds = 1.25;
        vm.ApplyCommand.Execute(null);

        Assert.True(await vm.Result);
        var beats = h.State.ActiveProject!.Beats;
        Assert.Equal(1250, beats[0].Time, 6);
        Assert.Equal(spacing, MoveBeatGridTests.Spacing(beats), new MoveBeatGridTests.Within(1e-6));
        Assert.Equal(times, MoveBeatGridTests.NoteTimes(h), new MoveBeatGridTests.Within(1.0));
        h.History.Undo();
        Assert.False(h.History.CanUndo);
        Assert.Equal(4000, h.State.ActiveProject!.Beats[0].Time, 6);
    }

    [Fact]
    public void Conforms_to_its_contract() =>
        Assert.Empty(ContractConformanceTests.Violations(typeof(IAlignBeatGridScreen), Open(Build(gridErrorMs: -121))));

    private static AlignBeatGridViewModel Open(ChartPowerToolsTests.Harness h) =>
        new(h.State, h.Maintenance, FakeLocalization.English(), new FakeAppLogger());

    private static ChartPowerToolsTests.Harness Build(double gridErrorMs)
    {
        var h = new ChartPowerToolsTests.Harness();
        var chart = BeatGridFixtures.Chart(gridErrorMs);
        var project = h.State.ActiveProject!;
        project.Beats.Clear();
        foreach (var beat in chart.Beats) project.Beats.Add(beat);
        var level = h.State.ActiveLevel!;
        level.Notes.Clear();
        foreach (var note in chart.Arrangements[0].Levels[0].Notes) level.Notes.Add(note);
        return h;
    }
}
