using DotCharter.Tests.Services.Editing.Proposals;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     #1566 over a real MCP client: a dry run and a held propose_steps proposal list the chart findings that are there
///     now and gone after it (<c>clearedFindings</c>), read off the same before and after check that finds added ones.
/// </summary>
public sealed class McpProposalClearedFindingsTests
{
    private static readonly object Lead = new { arrangement = 0, arrangementName = "Lead" };

    [Fact]
    public async Task A_dry_run_and_a_held_proposal_that_fix_a_finding_list_it_as_cleared()
    {
        await using var rig = await McpTestRig.StartAsync(new ChartProposalFixture(DotCharter.Mcp.McpFindingText.English));
        var revision = (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();
        // The chart is missing its END phrase (I26); adding one clears it.
        const string code = "I26";
        var step = new { op = "addPhrase", arrangement = Lead, at = "8.1", name = "END" };

        var dry = await rig.ReadAsync("propose_steps", new { projectRevision = revision, steps = new[] { step }, dryRun = true });
        var held = await rig.ReadAsync("propose_steps", new { projectRevision = revision, steps = new[] { step } });
        var listed = (await rig.ReadAsync("list_proposals")).GetProperty("proposals")[0];

        Assert.Equal("checked", dry.GetProperty("status").GetString());
        Assert.Contains(dry.GetProperty("clearedFindings").EnumerateArray(), c => c.GetProperty("code").GetString() == code);
        Assert.Contains(held.GetProperty("clearedFindings").EnumerateArray(), c => c.GetProperty("code").GetString() == code);
        Assert.Contains(listed.GetProperty("clearedFindings").EnumerateArray(), c => c.GetProperty("code").GetString() == code);
        var row = dry.GetProperty("clearedFindings")[0];
        Assert.False(string.IsNullOrWhiteSpace(row.GetProperty("message").GetString()));
        Assert.Contains("END", row.GetProperty("message").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_proposal_that_changes_nothing_relevant_clears_nothing()
    {
        await using var rig = await McpTestRig.StartAsync(new ChartProposalFixture(DotCharter.Mcp.McpFindingText.English));
        var revision = (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();

        var dry = await rig.ReadAsync("propose_steps", new
        {
            projectRevision = revision,
            steps = new object[] { new { op = "setBookmark", slot = 4, ms = 1200.0 } },
            dryRun = true
        });

        Assert.Equal("checked", dry.GetProperty("status").GetString());
        Assert.Equal(0, dry.GetProperty("clearedFindings").GetArrayLength());
    }
}
