namespace DotCharter.Tests.Services.Editing.Maintenance;

/// <summary>The generation-and-repair service on its own: the single-undo-step runner the importers use.</summary>
public sealed class ChartGenerationMaintenanceTests
{
    [Fact]
    public void A_bulk_change_run_through_it_is_one_undo_step()
    {
        var h = new ChartPowerToolsTests.Harness();
        var generation = MaintenanceSlices.Generation(h);

        Assert.True(generation.RunAsSingleUndoStep(() =>
            h.State.ActiveLevel!.Notes.Add(new GuitarNote { Position = new FractionalPosition(20), StringIndex = 2, Fret = 7 })));

        Assert.Equal(7, h.State.ActiveLevel!.Notes.Count);
        h.History.Undo();
        Assert.Equal(6, h.State.ActiveLevel!.Notes.Count);
        Assert.False(h.History.CanUndo);
    }

    [Fact]
    public void With_no_project_it_runs_nothing()
    {
        var h = new ChartPowerToolsTests.Harness();
        h.State.ActiveProject = null;
        var ran = false;

        Assert.False(MaintenanceSlices.Generation(h).RunAsSingleUndoStep(() => ran = true));
        Assert.False(ran);
    }
}
