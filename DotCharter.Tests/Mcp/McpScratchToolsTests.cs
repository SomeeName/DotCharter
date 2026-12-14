using System.Runtime.CompilerServices;
using System.Text.Json;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Tests.Services.Editing.Proposals;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     Over a real MCP client, steps run on a scratch copy, the reads and the findings read the copy with
///     scratch: id, and scratch_to_proposal turns them into one held proposal that applies to the live chart as one undo
///     step. The live chart stays as it was until then; a scratch is gone once closed.
/// </summary>
public sealed class McpScratchToolsTests
{
    private static readonly object Lead = new { arrangement = 0, arrangementName = "Lead" };

    [Fact]
    public async Task Three_steps_on_a_scratch_read_back_and_become_one_undo_step_on_the_live_chart()
    {
        var fixture = new ChartProposalFixture();
        CopyEditsStepProposalTests.MakeLeadClean(fixture);
        CopyEditsStepProposalTests.LetTheVerseNeedAWiderHand(fixture);
        await using var rig = await McpTestRig.StartAsync(fixture);
        var before = fixture.Snapshot();
        var scratch = (await rig.ReadAsync("open_scratch")).GetProperty("scratch").GetString()!;

        var first = await rig.ReadAsync("apply_scratch_steps", new
        {
            scratch,
            steps = new object[]
            {
                new { op = "addPhrase", arrangement = Lead, at = "7.1", name = "solo" },
                new { op = "addSection", arrangement = Lead, at = "7.1", name = "solo" }
            }
        });
        var second = await rig.ReadAsync("apply_scratch_steps", new { scratch, steps = new[] { new { op = "setAnchorWidth", arrangement = Lead, at = "5.1", width = 5 } } });
        var onScratch = await rig.ReadAsync("get_structure", new { arrangement = 0, arrangementName = "Lead", scratch });
        var anchors = await rig.ReadAsync("get_anchors", new { arrangement = 0, arrangementName = "Lead", scratch });
        var live = await rig.ReadAsync("get_structure", Lead);
        var findings = await rig.ReadAsync("get_findings", new { arrangement = 0, arrangementName = "Lead", scratch });

        Assert.True(first.GetProperty("status").GetString() == "applied", first.ToString());
        Assert.Equal(3, second.GetProperty("steps").GetInt32());
        Assert.Contains("solo", onScratch.ToString(), StringComparison.Ordinal);
        Assert.Contains("\"width\":5", anchors.GetRawText(), StringComparison.Ordinal);
        Assert.DoesNotContain("solo", live.ToString(), StringComparison.Ordinal);
        Assert.Equal(JsonValueKind.Object, findings.ValueKind);
        Assert.Equal(before, fixture.Snapshot());

        var held = await rig.ReadAsync("scratch_to_proposal", new { scratch });
        Assert.True(held.GetProperty("status").GetString() == "held", held.ToString());
        Assert.Equal(before, fixture.Snapshot());
        var undoSteps = fixture.History.GetUndoSteps().Count;

        Assert.Equal(ChartProposalApplyResult.Applied, fixture.Host.Apply(held.GetProperty("id").GetString()!, fixture.Project, fixture.History));

        Assert.Equal(undoSteps + 1, fixture.History.GetUndoSteps().Count);
        Assert.Contains("solo", (await rig.ReadAsync("get_structure", Lead)).ToString(), StringComparison.Ordinal);
        fixture.History.Undo();
        Assert.Equal(before, fixture.Snapshot());
    }

    [Fact]
    public async Task A_live_edit_where_the_steps_work_turns_the_scratch_stale_an_edit_that_changes_nothing_there_does_not()
    {
        var fixture = new ChartProposalFixture();
        CopyEditsStepProposalTests.MakeLeadClean(fixture);
        CopyEditsStepProposalTests.LetTheVerseNeedAWiderHand(fixture);
        await using var rig = await McpTestRig.StartAsync(fixture);
        var scratch = (await rig.ReadAsync("open_scratch")).GetProperty("scratch").GetString()!;
        await rig.ReadAsync("apply_scratch_steps", new { scratch, steps = new[] { new { op = "setAnchorWidth", arrangement = Lead, at = "5.1", width = 5 } } });

        fixture.Project.MarkEdited();
        var fits = await rig.ReadAsync("scratch_to_proposal", new { scratch, dryRun = true });
        fixture.Level.Anchors.First(a => a.Position == ChartProposalFixture.At(16)).Width = 6;
        fixture.Project.MarkEdited();
        var stale = await rig.ReadAsync("scratch_to_proposal", new { scratch });

        Assert.True(fits.GetProperty("status").GetString() == "checked", fits.ToString());
        Assert.Equal(ChartProposalRejectionCodes.StaleRevision, stale.GetProperty("rejections")[0].GetProperty("code").GetString());
    }

    [Fact]
    public async Task A_refused_step_leaves_the_scratch_as_it_was_and_a_closed_scratch_is_released()
    {
        await using var rig = await McpTestRig.StartAsync();
        var scratch = (await rig.ReadAsync("open_scratch")).GetProperty("scratch").GetString()!;

        var refused = await rig.ReadAsync("apply_scratch_steps", new { scratch, steps = new[] { new { op = "setAnchor", arrangement = Lead, at = "6.2", fret = 0 } } });
        await rig.ReadAsync("get_structure", new { arrangement = 0, arrangementName = "Lead", scratch });
        var released = WeakScratch(rig, scratch);
        var closed = await rig.ReadAsync("close_scratch", new { scratch });
        var (gone, isError) = await rig.CallAsync("get_structure", new { arrangement = 0, arrangementName = "Lead", scratch });
        var (empty, emptyError) = await rig.CallAsync("scratch_to_proposal", new { scratch = (await rig.ReadAsync("open_scratch")).GetProperty("scratch").GetString() });

        Assert.Equal("rejected", refused.GetProperty("status").GetString());
        Assert.True(closed.GetProperty("closed").GetBoolean());
        Assert.True(isError, gone);
        Assert.Contains("open_scratch", gone, StringComparison.Ordinal);
        Assert.False(emptyError, empty);
        Assert.Contains(ChartProposalRejectionCodes.NoChange, empty, StringComparison.Ordinal);
        for (var i = 0; i < 3 && released.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.False(released.IsAlive, "a closed scratch is still held");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference WeakScratch(McpTestRig rig, string id) => new(rig.Server.Scratches.Get(ChartProposalFixture.Client, id));
}
