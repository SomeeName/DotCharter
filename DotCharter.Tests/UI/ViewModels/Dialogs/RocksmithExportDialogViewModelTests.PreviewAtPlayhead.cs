namespace DotCharter.Tests.UI.ViewModels.Dialogs;

/// <summary>The "At playhead" button beside the preview start: it writes the playhead time and keeps it as one undo step.</summary>
public sealed partial class RocksmithExportDialogViewModelTests
{
    [Fact]
    public void At_playhead_fills_the_preview_start_from_the_playhead_as_one_undo_step()
    {
        var project = CreateValidProject();
        project.Chart.PreviewStartMs = 30_000;
        var harness = new Harness(project);
        var vm = harness.Open();
        var stepsBefore = harness.History.GetUndoSteps().Count;
        harness.State.CurrentTimeMs = 87_100;

        vm.PreviewStartAtPlayheadCommand.Execute(null);

        Assert.Equal("1:27.100", vm.PreviewStartText);
        Assert.Equal(87_100, project.Chart.PreviewStartMs);
        Assert.Equal(stepsBefore + 1, harness.History.GetUndoSteps().Count);

        // Closing keeps the same value, so it adds no second step; one undo brings the old start back.
        vm.CloseCommand.Execute(null);
        Assert.Equal(stepsBefore + 1, harness.History.GetUndoSteps().Count);
        harness.History.Undo();
        Assert.Equal(30_000, project.Chart.PreviewStartMs);
    }

    [Fact]
    public void At_playhead_before_the_song_start_writes_zero_not_automatic()
    {
        var project = CreateValidProject();
        var harness = new Harness(project);
        var vm = harness.Open();
        harness.State.CurrentTimeMs = -250;

        vm.PreviewStartAtPlayheadCommand.Execute(null);

        Assert.Equal("0:00.000", vm.PreviewStartText);
        Assert.Equal(0, project.Chart.PreviewStartMs);
    }
}
