using DotCharter.Presentation.Contracts.Dialogs;
using DotCharter.Presentation.Screens.Dialogs;

namespace DotCharter.Tests.Presentation.Dialogs;

/// <summary>
///     #1476: the Tempo ramp dialog writes the ramp as ONE undo step, notes follow their beats, and a range it cannot
///     ramp disables Apply with the reason.
/// </summary>
public sealed class TempoRampViewModelTests
{
    private static TempoRampViewModel Open(ChartEditHarness h, int startMeasure, int startBeat, int endMeasure, int endBeat)
    {
        var vm = new TempoRampViewModel(h.Services, h.Tempo);
        vm.Configure(new TempoRampRequest(startMeasure, startBeat, endMeasure, endBeat));
        return vm;
    }

    [Fact]
    public void Apply_writes_the_ramp_as_one_undo_step_and_notes_follow_their_beats()
    {
        var h = new ChartEditHarness();
        var note = new GuitarNote { Position = new FractionalPosition(8) };
        h.Project.Arrangements[0].Levels[0].Notes.Add(note);
        var before = h.Project.Beats.Select(b => (b.Time, b.Bpm)).ToList();

        var vm = Open(h, 2, 1, 4, 1);
        Assert.Equal(120, vm.TargetBpm);
        vm.TargetBpm = 140;
        Assert.True(vm.CanApply);
        vm.ApplyCommand.Execute(null);

        Assert.True(ChartEditHarness.Answer(vm.Result));
        Assert.Equal(130, h.Project.Beats[8].Bpm, 9);
        Assert.Equal(140, h.Project.Beats[12].Bpm, 9);
        Assert.True(h.Project.Beats[8].Time < 4000);
        Assert.Equal(h.Project.Beats[8].Time, note.Position.GetPositionMs(h.Project.Beats), 9);

        h.History.Undo();
        Assert.Equal(before, h.Project.Beats.Select(b => (b.Time, b.Bpm)));
        Assert.Equal(4000, note.Position.GetPositionMs(h.Project.Beats), 9);
    }

    /// <summary>#1513: the dialog takes a start tempo, so "M2 at 80 to M4 at 140" is one edit and one undo step.</summary>
    [Fact]
    public void A_typed_start_tempo_starts_the_ramp_there_in_one_undo_step()
    {
        var h = new ChartEditHarness();
        var before = h.Project.Beats.Select(b => (b.Time, b.Bpm)).ToList();
        var vm = Open(h, 2, 1, 4, 1);

        vm.StartBpm = 80;
        vm.TargetBpm = 140;
        Assert.Contains("80", vm.SummaryText, StringComparison.Ordinal);
        vm.ApplyCommand.Execute(null);

        Assert.True(ChartEditHarness.Answer(vm.Result));
        Assert.Equal(80, h.Project.Beats[4].Bpm, 9);
        Assert.Equal(110, h.Project.Beats[8].Bpm, 9);
        Assert.Equal(140, h.Project.Beats[12].Bpm, 9);
        Assert.Equal(2000, h.Project.Beats[4].Time, 9);
        h.History.Undo();
        Assert.Equal(before, h.Project.Beats.Select(b => (b.Time, b.Bpm)));
        Assert.False(h.History.CanUndo);
    }

    [Fact]
    public void The_start_tempo_follows_the_start_beat_until_one_is_typed()
    {
        var h = new ChartEditHarness();
        h.Project.Beats[8].Bpm = 100;
        var vm = Open(h, 2, 1, 4, 1);
        Assert.Equal(120, vm.StartBpm);

        vm.StartMeasure = 3;
        Assert.Equal(100, vm.StartBpm);

        vm.StartBpm = 90;
        vm.StartMeasure = 2;
        Assert.Equal(90, vm.StartBpm);
        vm.StartBpm = 0;
        Assert.False(vm.CanApply);
    }

    [Fact]
    public void The_summary_names_the_ramp_and_the_start_tempo()
    {
        var vm = Open(new ChartEditHarness(), 2, 1, 4, 1);

        vm.TargetBpm = 140;
        Assert.Equal(120, vm.StartBpm);
        Assert.StartsWith("accel.", vm.SummaryText, StringComparison.Ordinal);

        vm.TargetBpm = 90;
        Assert.StartsWith("rit.", vm.SummaryText, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(3, 1, 2, 1)]
    [InlineData(2, 1, 9, 1)]
    [InlineData(2, 7, 4, 1)]
    public void A_range_it_cannot_ramp_disables_Apply(int startMeasure, int startBeat, int endMeasure, int endBeat)
    {
        var vm = Open(new ChartEditHarness(), startMeasure, startBeat, endMeasure, endBeat);

        Assert.False(vm.CanApply);
        Assert.False(vm.ApplyCommand.CanExecute(null));
        Assert.NotEmpty(vm.SummaryText);
    }

    [Fact]
    public void A_locked_beat_map_is_left_alone()
    {
        var h = new ChartEditHarness();
        h.Project.IsBeatMapLocked = true;

        var vm = Open(h, 2, 1, 4, 1);
        vm.TargetBpm = 140;
        vm.ApplyCommand.Execute(null);

        Assert.False(ChartEditHarness.Answer(vm.Result));
        Assert.All(h.Project.Beats, b => Assert.Equal(120, b.Bpm));
    }

    [Fact]
    public void The_view_model_keeps_its_contract() =>
        Assert.Empty(ContractConformanceTests.Violations(typeof(ITempoRampScreen), Open(new ChartEditHarness(), 2, 1, 4, 1)));
}
