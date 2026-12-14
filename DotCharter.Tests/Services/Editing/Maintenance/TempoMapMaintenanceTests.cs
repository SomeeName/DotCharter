using DotCharter.Services.Editing.Maintenance;

namespace DotCharter.Tests.Services.Editing.Maintenance;

/// <summary>The tempo-map service on its own: a tempo tool is one undo step, and it is the Add silence padding
/// the proposals use.</summary>
public sealed class TempoMapMaintenanceTests
{
    [Fact]
    public void Measures_added_at_the_end_are_one_undo_step()
    {
        var h = new ChartPowerToolsTests.Harness();
        var tempoMap = MaintenanceSlices.TempoMap(h);
        var beats = h.State.ActiveProject!.Beats.Count;

        tempoMap.AddMeasuresAtEnd(2);

        Assert.Equal(beats + 8, h.State.ActiveProject!.Beats.Count);
        h.History.Undo();
        Assert.Equal(beats, h.State.ActiveProject!.Beats.Count);
        Assert.False(h.History.CanUndo);
    }

    [Fact]
    public void It_is_the_silence_padding_service() =>
        Assert.IsAssignableFrom<IProjectSilencePadding>(MaintenanceSlices.TempoMap(new ChartPowerToolsTests.Harness()));
}
