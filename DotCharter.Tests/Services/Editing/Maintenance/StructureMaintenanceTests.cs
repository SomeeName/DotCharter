namespace DotCharter.Tests.Services.Editing.Maintenance;

/// <summary>The structure service on its own: copying the sections to the other arrangements is one undo step.</summary>
public sealed class StructureMaintenanceTests
{
    [Fact]
    public void Copying_the_structure_is_one_undo_step()
    {
        var h = new ChartPowerToolsTests.Harness();
        var project = h.State.ActiveProject!;
        var rhythm = new Arrangement { Name = "Rhythm", ArrangementType = ArrangementType.Rhythm };
        rhythm.Levels.Add(new ChartLevel());
        project.Arrangements.Add(rhythm);
        h.State.ActiveArrangement!.EventPoints.Add(new EventPoint { Position = new FractionalPosition(4), Phrase = "solo" });

        Assert.True(MaintenanceSlices.Structure(h).CopyStructureToOtherArrangements().Succeeded);

        Assert.Contains(project.Arrangements[1].EventPoints, e => e.Phrase == "solo");
        h.History.Undo();
        Assert.DoesNotContain(project.Arrangements[1].EventPoints, e => e.Phrase == "solo");
        Assert.False(h.History.CanUndo);
    }
}
