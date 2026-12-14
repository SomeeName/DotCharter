namespace DotCharter.Tests.Services.Editing.Maintenance;

/// <summary>The export-fix service on its own: a one-click fix is one undo step.</summary>
public sealed class ExportFixMaintenanceTests
{
    [Fact]
    public void Trimming_the_metadata_spaces_is_one_undo_step()
    {
        var h = new ChartPowerToolsTests.Harness();
        var chart = h.State.ActiveProject!.Chart;
        chart.SongName = "  Two  Words ";

        Assert.Equal(1, MaintenanceSlices.ExportFixes(h).TrimMetadataSpaces());

        Assert.Equal("Two Words", h.State.ActiveProject!.Chart.SongName);
        h.History.Undo();
        Assert.Equal("  Two  Words ", h.State.ActiveProject!.Chart.SongName);
        Assert.False(h.History.CanUndo);
    }
}
