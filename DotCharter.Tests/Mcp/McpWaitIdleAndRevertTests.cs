using System.Text.Json;
using DotCharter.Mcp;
using DotCharter.Mcp.Tools;
using DotCharter.Services.Editing.Proposals;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     #1382 over MCP: <c>wait_idle</c> answers once the charter stopped editing for the quiet time and gives up at its
///     bound while edits go on (on a step clock, no wall time); <c>propose_steps</c> with <c>skipFailingSteps</c> holds the
///     steps that run and lists the one left out; <c>revert_proposal</c> holds a revert of an applied proposal and never
///     applies it.
/// </summary>
public sealed class McpWaitIdleAndRevertTests
{
    private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(100);

    [Fact]
    public async Task Wait_idle_returns_after_the_edits_stop_for_the_quiet_time()
    {
        var (time, chart, project) = Rig();
        var wait = new McpWaitIdleTool(new TestUiDispatcher(), chart, time).WaitAsync(new WaitIdleArgs(QuietMs: 300, TimeoutMs: 5000));

        // The charter edits for half a second, then stops.
        for (var i = 0; i < 5; i++)
        {
            project.MarkEdited();
            await StepAsync(time, wait);
        }

        while (!wait.IsCompleted) await StepAsync(time, wait);

        var result = Json(await wait);
        Assert.True(result.GetProperty("idle").GetBoolean());
        Assert.InRange(result.GetProperty("waitedMs").GetInt64(), 800, 1000);
        Assert.Equal(project.GetRevision(), result.GetProperty("projectRevision").GetInt64());
        Assert.Equal("idle", result.GetProperty("state").GetString());
    }

    [Fact]
    public async Task Wait_idle_gives_up_at_its_bound_while_the_charter_keeps_editing()
    {
        var (time, chart, project) = Rig();
        var wait = new McpWaitIdleTool(new TestUiDispatcher(), chart, time).WaitAsync(new WaitIdleArgs(QuietMs: 300, TimeoutMs: 1000));

        for (var i = 0; i < 50 && !wait.IsCompleted; i++)
        {
            project.MarkEdited();
            await StepAsync(time, wait);
        }

        Assert.True(wait.IsCompleted, "wait_idle did not stop at its bound");
        var result = Json(await wait);
        Assert.False(result.GetProperty("idle").GetBoolean());
        Assert.InRange(result.GetProperty("waitedMs").GetInt64(), 1000, 1100);
    }

    [Fact]
    public async Task Wait_idle_waits_while_a_dialog_is_open()
    {
        var (time, chart, _) = Rig();
        chart.State = McpAppState.Dialog;
        var wait = new McpWaitIdleTool(new TestUiDispatcher(), chart, time).WaitAsync(new WaitIdleArgs(QuietMs: 200, TimeoutMs: 600));

        while (!wait.IsCompleted) await StepAsync(time, wait);

        var result = Json(await wait);
        Assert.False(result.GetProperty("idle").GetBoolean());
        Assert.Equal("dialog", result.GetProperty("state").GetString());
    }

    [Fact]
    public async Task Propose_steps_with_skipFailingSteps_holds_the_rest_and_lists_the_skipped_step()
    {
        await using var rig = await McpTestRig.StartAsync();
        var revision = rig.Fixture.Project.GetRevision();
        var steps = new[] { "1.2", "1.3", "1.4" }.Select(at => AddEvent(at, "B0")).Append(AddEvent("2.2", "X9")).ToArray();

        var refused = await rig.ReadAsync("propose_steps", new { projectRevision = revision, steps });
        var held = await rig.ReadAsync("propose_steps", new { projectRevision = revision, steps, skipFailingSteps = true });

        Assert.Equal("rejected", refused.GetProperty("status").GetString());
        Assert.Equal("held", held.GetProperty("status").GetString());
        var skipped = Assert.Single(held.GetProperty("skipped").EnumerateArray());
        Assert.Equal(ChartProposalRejectionCodes.UnknownEvent, skipped.GetProperty("code").GetString());
        Assert.Equal(3, rig.Fixture.Host.List().Single().Operations!.Steps.Count);
    }

    [Fact]
    public async Task Revert_proposal_holds_a_revert_of_an_applied_proposal_and_writes_nothing()
    {
        await using var rig = await McpTestRig.StartAsync();
        var f = rig.Fixture;
        var held = await rig.ReadAsync("propose_steps", new { projectRevision = f.Project.GetRevision(), steps = new[] { AddEvent("7.1", "E3") } });
        var id = held.GetProperty("id").GetString()!;
        Assert.Equal(ChartProposalApplyResult.Applied, f.Host.Apply(id, f.Project, f.History));
        var markers = f.Arrangement.EventPoints.Count;

        var revert = await rig.ReadAsync("revert_proposal", new { id });
        var again = await rig.ReadAsync("revert_proposal", new { id });

        Assert.Equal("held", revert.GetProperty("status").GetString());
        Assert.Equal(markers, f.Arrangement.EventPoints.Count);
        Assert.Equal("rejected", again.GetProperty("status").GetString());
        Assert.Equal(ChartProposalRejectionCodes.NotRevertable, again.GetProperty("rejections")[0].GetProperty("code").GetString());
        var listed = await rig.ReadAsync("list_proposals");
        Assert.Contains(listed.GetProperty("proposals").EnumerateArray(),
            p => p.TryGetProperty("reverts", out var of) && of.GetString() == id);
    }

    private static object AddEvent(string at, string code) =>
        new { op = "addEvent", arrangement = new { arrangement = 0, arrangementName = "Lead" }, at, events = new[] { code } };

    private static (StepTimeProvider Time, FakeOpenChart Chart, ChartProject Project) Rig()
    {
        var project = new ChartProject();
        return (new StepTimeProvider(), new FakeOpenChart { Project = project, State = McpAppState.Idle }, project);
    }

    // One poll: the clock moves a tick, then the wait either finishes or parks on its next delay.
    private static async Task StepAsync(StepTimeProvider time, Task wait)
    {
        time.Advance(Tick);
        var cap = DateTime.UtcNow + BoundedWait.DeadlockCap;
        while (!wait.IsCompleted && time.PendingTimers == 0 && DateTime.UtcNow < cap) await Task.Delay(1);
        Assert.True(wait.IsCompleted || time.PendingTimers > 0, "the wait neither parked on its next poll nor finished (the box was starved?)");
    }

    private static JsonElement Json(object result) => JsonSerializer.SerializeToElement(result);
}
