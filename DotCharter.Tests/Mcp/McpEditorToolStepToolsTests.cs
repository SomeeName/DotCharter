using DotCharter.Services.Editing.Proposals;
using DotCharter.Tests.Services.Editing.Proposals;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     #1287 over a real MCP client: <c>refret</c>, <c>doubleTime</c>, <c>halfTime</c> and <c>handShapesFromLetRing</c>
///     are listed by <c>list_operations</c> with their fields and refusals, read from <c>propose_steps</c>, held or refused
///     with the planner's reason, and write nothing while they wait.
/// </summary>
public sealed class McpEditorToolStepToolsTests
{
    private static readonly object Lead = new { arrangement = 0, arrangementName = "Lead" };

    [Fact]
    public async Task Editor_tool_steps_are_listed_and_held_or_refused()
    {
        var fixture = new ChartProposalFixture();
        CopyEditsStepProposalTests.MakeLeadClean(fixture);
        EditorToolStepProposalTests.AddClosingRun(fixture);
        var stray = fixture.Level.Notes.Single(n => n.Position == ChartProposalFixture.At(30));
        await using var rig = await McpTestRig.StartAsync(fixture);
        var revision = (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();
        var before = fixture.Snapshot();
        var beats = fixture.Project.Beats.Count;

        var rows = (await rig.ReadListAsync("list_operations", "operations")).ToList();
        string[] Fields(string op) => [.. rows.Single(r => r.GetProperty("op").GetString() == op).GetProperty("fields").EnumerateArray().Select(f => f.GetString()!)];
        string[] Refusals(string op) => [.. rows.Single(r => r.GetProperty("op").GetString() == op).GetProperty("refusals").EnumerateArray().Select(f => f.GetString()!)];
        Assert.Equal(["arrangement", "level", "fromMeasure", "toMeasure"], Fields("refret"));
        Assert.Equal(["arrangement", "level", "fromMeasure", "toMeasure"], Fields("handShapesFromLetRing"));
        Assert.Equal(["arrangement", "level", "fromMeasure", "toMeasure"], Fields("slideInToSlide"));
        Assert.Contains(ChartProposalRejectionCodes.NoChange, Refusals("slideInToSlide"));
        Assert.Equal(["fromMeasure", "toMeasure"], Fields("doubleTime"));
        Assert.Equal(["fromMeasure", "toMeasure"], Fields("halfTime"));
        Assert.Contains(ChartProposalRejectionCodes.NoChange, Refusals("refret"));
        Assert.Contains(ChartProposalRejectionCodes.BeatMapLocked, Refusals("doubleTime"));
        Assert.Contains(ChartProposalRejectionCodes.BeatMapLocked, Refusals("halfTime"));
        Assert.Contains(ChartProposalRejectionCodes.NoChange, Refusals("handShapesFromLetRing"));

        var refret = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "refret", arrangement = Lead, fromMeasure = 8, toMeasure = 8 }));
        var still = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "refret", arrangement = Lead, fromMeasure = 6, toMeasure = 6 }));
        var noMark = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "slideInToSlide", arrangement = Lead, fromMeasure = 1, toMeasure = 2 }));
        var twice = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "doubleTime", fromMeasure = 2, toMeasure = 2 }));
        var half = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "halfTime", fromMeasure = 8, toMeasure = 8 }));
        var ring = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "handShapesFromLetRing", arrangement = Lead, fromMeasure = 1, toMeasure = 2 }));
        var (stray2, strayError) = await rig.CallAsync("propose_steps", Steps(revision, new { op = "doubleTime", arrangement = Lead, fromMeasure = 2, toMeasure = 2 }));
        var (off, offError) = await rig.CallAsync("propose_steps", Steps(revision, new { op = "halfTime", fromMeasure = 3, toMeasure = 99 }));

        Assert.True(refret.GetProperty("status").GetString() == "held", refret.ToString());
        Assert.Equal(ChartProposalRejectionCodes.NoChange, still.GetProperty("rejections")[0].GetProperty("code").GetString());
        Assert.Equal(ChartProposalRejectionCodes.NoChange, noMark.GetProperty("rejections")[0].GetProperty("code").GetString());
        Assert.True(twice.GetProperty("status").GetString() == "held", twice.ToString());
        Assert.True(half.GetProperty("status").GetString() == "held", half.ToString());
        Assert.Equal(ChartProposalRejectionCodes.NoChange, ring.GetProperty("rejections")[0].GetProperty("code").GetString());
        Assert.True(strayError, stray2);
        Assert.Contains("takes only", stray2, StringComparison.Ordinal);
        Assert.True(offError, off);
        Assert.Contains("not on the grid", off, StringComparison.Ordinal);
        Assert.Equal(before, fixture.Snapshot());
        Assert.Equal(beats, fixture.Project.Beats.Count);
        Assert.Equal(10, stray.Fret);
    }

    private static object Steps(long revision, object step) => new { projectRevision = revision, steps = new[] { step } };
}
