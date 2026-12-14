namespace DotCharter.Tests.Services.Editing.Maintenance;

/// <summary>The power-tools service on its own: Generate levels builds the ladder as one undo step.</summary>
public sealed class PowerToolMaintenanceTests
{
    [Fact]
    public void Generate_levels_is_one_undo_step()
    {
        var h = new ChartPowerToolsTests.Harness();

        Assert.True(MaintenanceSlices.PowerTools(h).GenerateLevels(4).Succeeded);

        Assert.Equal(4, h.State.ActiveArrangement!.Levels.Count);
        h.History.Undo();
        Assert.Single(h.State.ActiveArrangement!.Levels);
        Assert.False(h.History.CanUndo);
    }
}
