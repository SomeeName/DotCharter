using DotCharter.Services.Editing.Proposals;
using DotCharter.Tests.Services.Editing.Proposals;
using static DotCharter.Tests.Services.Editing.Proposals.ChartProposalFixture;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     #1179 over a real MCP client: <c>fixFinding</c>, <c>generateFingerings</c>, <c>generateFhpRange</c> and
///     <c>dlcBuilderFixes</c> are read from <c>propose_steps</c>, held or refused with the planner's reason, and write nothing
///     while they wait. A <c>fixFinding</c> step looks the finding up in the same quality report <c>get_findings</c> reads.
/// </summary>
public sealed class McpFindingStepToolsTests
{
    private static readonly object Lead = new { arrangement = 0, arrangementName = "Lead" };

    [Fact]
    public async Task Finding_and_generator_steps_are_read_held_or_refused_and_write_nothing()
    {
        var fixture = new ChartProposalFixture();
        CopyEditsStepProposalTests.MakeLeadClean(fixture);
        fixture.Level.Anchors.Add(new FretAnchor(At(8), 12, 4));
        await using var rig = await McpTestRig.StartAsync(fixture);
        var revision = (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();
        var before = fixture.Snapshot();
        var anchors = fixture.Level.Anchors.Count;

        // Measures 3 and 4 are beats 8 to 15, where the anchor on fret 12 is.
        var range = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "generateFhpRange", arrangement = Lead, fromMeasure = 3, toMeasure = 4 }));
        var missing = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "fixFinding", arrangement = Lead, code = "E04", ms = 123.4 }));
        var fingerings = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "generateFingerings", arrangement = Lead }));
        var (mixed, mixedError) = await rig.CallAsync("propose_steps", Steps(revision, new { op = "dlcBuilderFixes", arrangement = Lead, code = "E04" }));
        var (noCode, noCodeError) = await rig.CallAsync("propose_steps", Steps(revision, new { op = "fixFinding", arrangement = Lead, ms = 0 }));

        Assert.True(range.GetProperty("status").GetString() == "held", range.ToString());
        Assert.Equal(ChartProposalRejectionCodes.StepFailed, missing.GetProperty("rejections")[0].GetProperty("code").GetString());
        Assert.Contains("there is no finding E04 at 123.4 ms", missing.GetProperty("rejections")[0].GetProperty("reason").GetString(), StringComparison.Ordinal);
        Assert.Equal(ChartProposalRejectionCodes.NoChange, fingerings.GetProperty("rejections")[0].GetProperty("code").GetString());
        Assert.True(mixedError, mixed);
        Assert.Contains("takes only arrangement", mixed, StringComparison.Ordinal);
        Assert.True(noCodeError, noCode);
        Assert.Contains("code", noCode, StringComparison.Ordinal);
        Assert.Equal(before, fixture.Snapshot());
        Assert.Equal(anchors, fixture.Level.Anchors.Count);
    }

    private static object Steps(long revision, params object[] steps) => new { projectRevision = revision, steps };
}
