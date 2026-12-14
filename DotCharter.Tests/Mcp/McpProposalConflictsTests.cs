using System.Text.Json;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Tests.Services.Editing.Proposals;
using static DotCharter.Tests.Services.Editing.Proposals.ChartProposalFixture;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     #1487 over a real MCP client: get_proposal_conflicts names exactly the steps of a held proposal whose spot the
///     charter changed and what changed there; recheck_proposal holds the steps that still fit as a new proposal and
///     withdraws the old one. A scratch runs more than the old 200 steps, and keeps the audio and project file of the
///     project it was copied from once another project is open.
/// </summary>
public sealed class McpProposalConflictsTests
{
    private static readonly object Lead = new { arrangement = 0, arrangementName = "Lead" };

    [Fact]
    public async Task A_changed_anchor_names_exactly_the_step_on_it_and_a_recheck_keeps_the_others()
    {
        var fixture = new ChartProposalFixture();
        CopyEditsStepProposalTests.MakeLeadClean(fixture);
        await using var rig = await McpTestRig.StartAsync(fixture);
        var revision = (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();
        var held = await rig.ReadAsync("propose_steps", new
        {
            projectRevision = revision,
            steps = new[] { Width("1.1"), Width("5.1") }
        });
        Assert.True(held.GetProperty("status").GetString() == "held", held.ToString());
        var id = held.GetProperty("id").GetString()!;

        // The charter changes the anchor the second step works on (measure 5 starts on beat 16).
        var at = fixture.Level.Anchors.IndexOf(fixture.Level.Anchors.Single(a => a.Position == At(16)));
        fixture.Level.Anchors[at] = new FretAnchor(At(16), 3, 3);
        fixture.Arrangement.MarkEdited();
        fixture.Project.MarkEdited();

        var read = await rig.ReadAsync("get_proposal_conflicts", new { id });
        var conflict = Assert.Single(read.GetProperty("conflicts").EnumerateArray());
        Assert.Equal(2, conflict.GetProperty("step").GetInt32());
        Assert.Equal(["anchors"], conflict.GetProperty("changed").EnumerateArray().Select(c => c.GetString()));
        var span = Assert.Single(conflict.GetProperty("spans").EnumerateArray());
        Assert.Equal((5, 5), (span.GetProperty("fromMeasure").GetInt32(), span.GetProperty("toMeasure").GetInt32()));
        Assert.Equal([1], read.GetProperty("stillFit").EnumerateArray().Select(s => s.GetInt32()));
        Assert.Equal(JsonValueKind.String, read.GetProperty("outOfDate").ValueKind);

        var dry = await rig.ReadAsync("recheck_proposal", new { id, dryRun = true });
        Assert.Equal("checked", dry.GetProperty("proposal").GetProperty("status").GetString());
        Assert.False(dry.GetProperty("withdrawn").GetBoolean());

        var recheck = await rig.ReadAsync("recheck_proposal", new { id });
        Assert.True(recheck.GetProperty("proposal").GetProperty("status").GetString() == "held", recheck.ToString());
        Assert.Equal(1, recheck.GetProperty("proposal").GetProperty("changes").GetInt32());
        Assert.Equal([2], recheck.GetProperty("leftOut").EnumerateArray().Select(s => s.GetInt32()));
        Assert.True(recheck.GetProperty("withdrawn").GetBoolean());
        Assert.Equal(ChartProposalStatus.Withdrawn, rig.Fixture.Host.List().Single(p => p.Id == id).Status);

        var (gone, isError) = await rig.CallAsync("get_proposal_conflicts", new { id });
        Assert.True(isError, gone);
    }

    [Fact]
    public async Task A_scratch_runs_more_than_200_steps_and_keeps_its_projects_audio()
    {
        var fixture = new ChartProposalFixture();
        CopyEditsStepProposalTests.MakeLeadClean(fixture);
        await using var rig = await McpTestRig.StartAsync(fixture);
        rig.Chart.AudioLengthMs = 16000;
        var scratch = (await rig.ReadAsync("open_scratch")).GetProperty("scratch").GetString()!;

        var steps = Enumerable.Range(0, 300).Select(i => Width("5.1", i % 2 == 0 ? 5 : 4)).ToArray();
        var applied = await rig.ReadAsync("apply_scratch_steps", new { scratch, steps });
        Assert.True(applied.GetProperty("status").GetString() == "applied", applied.ToString());
        Assert.Equal(300, applied.GetProperty("steps").GetInt32());
        Assert.True(ChartScratch.MaxSteps >= 1000);

        // While the same project is open the scratch follows its audio; once another is open it keeps its own.
        rig.Chart.AudioLengthMs = 17000;
        Assert.Equal(17000, (await rig.ReadAsync("get_project", new { scratch })).GetProperty("audioLengthMs").GetDouble());
        rig.Chart.Project = new ChartProposalFixture().Project;
        rig.Chart.AudioLengthMs = 0;
        Assert.Equal(16000, (await rig.ReadAsync("get_project", new { scratch })).GetProperty("audioLengthMs").GetDouble());
    }

    private static object Width(string at, int width = 5) => new { op = "setAnchorWidth", arrangement = Lead, at, width };
}
