using DotCharter.Services.Editing.Proposals;
using DotCharter.Tests.Services.Editing.Proposals;
using DotCharter.Tests.Services.State.Linking;

namespace DotCharter.Tests.Mcp;

/// <summary>#1584 and #1585 over a real MCP client: <c>find_near_repeats</c> and the <c>copyToNearRepeats</c> step.</summary>
public sealed class McpNearRepeatToolsTests
{
    [Fact]
    public async Task Find_near_repeats_names_the_odd_bar_and_its_note()
    {
        await using var rig = await McpTestRig.StartAsync(Fixture());

        var result = await rig.ReadAsync("find_near_repeats");

        var group = Assert.Single(result.GetProperty("groups").EnumerateArray());
        Assert.Equal([1, 3, 7], group.GetProperty("riff").EnumerateArray().Select(m => m.GetInt32()));
        Assert.Equal(3, group.GetProperty("copies").GetInt32());
        var bar = Assert.Single(group.GetProperty("nearRepeats").EnumerateArray());
        Assert.Equal(5, bar.GetProperty("measure").GetInt32());
        var note = Assert.Single(bar.GetProperty("differences").EnumerateArray());
        Assert.Equal("4/9", note.GetProperty("plays").GetString());
        Assert.Equal("4/8", note.GetProperty("riffPlays").GetString());
    }

    [Fact]
    public async Task A_copy_to_near_repeats_step_is_held_then_applied_and_lists_the_bars_it_changed()
    {
        await using var rig = await McpTestRig.StartAsync(Fixture());
        var project = rig.Fixture.Project;

        var held = await rig.ReadAsync("propose_steps", new
        {
            projectRevision = project.GetRevision(),
            steps = new[] { new { op = "copyToNearRepeats", arrangement = new { arrangement = 0, arrangementName = "Lead" }, fromMeasure = 1 } }
        });

        Assert.True(held.GetProperty("status").GetString() == "held", held.ToString());
        Assert.Contains("bar 5", held.ToString(), StringComparison.Ordinal);
        Assert.Contains(rig.Fixture.Level.Notes, n => n.Fret == NearRepeatChart.SlipFret);
        Assert.Equal(ChartProposalApplyResult.Applied, rig.Fixture.Host.Apply(held.GetProperty("id").GetString()!, project, rig.Fixture.History));
        Assert.DoesNotContain(rig.Fixture.Level.Notes, n => n.Fret == NearRepeatChart.SlipFret);
    }

    private static ChartProposalFixture Fixture()
    {
        var fixture = new ChartProposalFixture();
        fixture.Level.Notes.Clear();
        fixture.Level.Chords.Clear();
        fixture.Level.HandShapes.Clear();
        fixture.Level.Anchors.Clear();
        NearRepeatChart.Fill(fixture.Level);
        fixture.Project.MarkEdited();
        return fixture;
    }
}
