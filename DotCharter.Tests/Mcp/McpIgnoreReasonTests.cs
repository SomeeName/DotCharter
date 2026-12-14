using DotCharter.Services.Editing.Proposals;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     #1569 over a real MCP client: an <c>ignoreFinding</c> step with a <c>reason</c> keeps the reason with the ignore,
///     and <c>get_findings</c> returns it on the ignored row. A step without a reason leaves the row without one.
/// </summary>
public sealed class McpIgnoreReasonTests
{
    private static readonly object Lead = new { arrangement = 0, arrangementName = "Lead" };

    [Fact]
    public async Task IgnoreFinding_WithAReason_ReadsBackFromGetFindings()
    {
        await using var rig = await McpTestRig.StartAsync();
        rig.Chart.AudioLengthMs = 12500;
        var revision = (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();

        var held = await rig.ReadAsync("propose_steps", new
        {
            projectRevision = revision,
            steps = new object[] { new { op = "ignoreFinding", arrangement = Lead, code = "I29", ms = 13000, reason = "  the charter's tab ends here  " } }
        });
        Assert.Equal(ChartProposalApplyResult.Applied, rig.Fixture.Host.Apply(held.GetProperty("id").GetString()!, rig.Fixture.Project, rig.Fixture.History));

        var row = Assert.Single(await rig.ReadListAsync("get_findings", "findings",
            new Dictionary<string, object?> { ["arrangement"] = 0, ["arrangementName"] = "Lead", ["codes"] = new[] { "I29" } }));
        Assert.True(row.GetProperty("ignored").GetBoolean());
        Assert.Equal("the charter's tab ends here", row.GetProperty("reason").GetString());
    }

    [Fact]
    public async Task IgnoreFinding_WithoutAReason_ListsNoReason()
    {
        await using var rig = await McpTestRig.StartAsync();
        rig.Chart.AudioLengthMs = 12500;
        var revision = (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();

        var held = await rig.ReadAsync("propose_steps", new
        {
            projectRevision = revision,
            steps = new object[] { new { op = "ignoreFinding", arrangement = Lead, code = "I29", ms = 13000 } }
        });
        Assert.Equal(ChartProposalApplyResult.Applied, rig.Fixture.Host.Apply(held.GetProperty("id").GetString()!, rig.Fixture.Project, rig.Fixture.History));

        var row = Assert.Single(await rig.ReadListAsync("get_findings", "findings",
            new Dictionary<string, object?> { ["arrangement"] = 0, ["arrangementName"] = "Lead", ["codes"] = new[] { "I29" } }));
        Assert.True(row.GetProperty("ignored").GetBoolean());
        Assert.True(!row.TryGetProperty("reason", out var reason) || reason.ValueKind == System.Text.Json.JsonValueKind.Null);
    }
}
