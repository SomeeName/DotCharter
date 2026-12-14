using DotCharter.Mcp;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Tests.Services.Editing.Proposals;
using DotCharter.Tone.Diagnostics;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     A read the app's UI thread never answers ends with a clear tool error after the read timeout instead of holding the
///     pipe, the next call still works, <c>ping</c> says whether the app is alive and what it is doing, <c>list_proposals</c>
///     filters by status, and proposal ids carry the app run they were made in.
/// </summary>
public sealed class McpPingAndTimeoutTests
{
    [Fact]
    public async Task A_read_the_ui_thread_never_answers_returns_a_timeout_error_and_the_next_call_still_works()
    {
        var ui = new StallingDispatcher();
        await using var rig = await McpTestRig.StartAsync(ui: ui, readTimeout: TimeSpan.FromMilliseconds(200));

        ui.Stall = true;
        var (text, isError) = await rig.CallAsync("get_structure", new { arrangement = 0, arrangementName = rig.Fixture.Project.Arrangements[0].Name });

        Assert.True(isError);
        Assert.Contains("did not answer", text, StringComparison.Ordinal);
        ui.Stall = false;
        var project = await rig.ReadAsync("get_project");
        Assert.True(project.GetProperty("projectRevision").GetInt64() >= 0);
    }

    [Fact]
    public async Task Ping_reports_alive_the_revision_and_the_app_state()
    {
        await using var rig = await McpTestRig.StartAsync();
        rig.Chart.State = McpAppState.Dialog;

        var ping = await rig.ReadAsync("ping");

        Assert.True(ping.GetProperty("alive").GetBoolean());
        Assert.True(ping.GetProperty("uiResponding").GetBoolean());
        Assert.Equal("dialog", ping.GetProperty("state").GetString());
        Assert.Equal(rig.Fixture.Project.GetRevision(), ping.GetProperty("projectRevision").GetInt64());
        Assert.Equal(rig.Fixture.Host.RunTag, ping.GetProperty("proposalRun").GetString());
    }

    [Fact]
    public async Task Ping_answers_busy_when_the_ui_thread_does_not_answer()
    {
        var ui = new StallingDispatcher { Stall = true };
        await using var rig = await McpTestRig.StartAsync(ui: ui, readTimeout: TimeSpan.FromMilliseconds(200));

        var ping = await rig.ReadAsync("ping");

        Assert.True(ping.GetProperty("alive").GetBoolean());
        Assert.False(ping.GetProperty("uiResponding").GetBoolean());
        Assert.Equal("busy", ping.GetProperty("state").GetString());
    }

    [Fact]
    public async Task List_proposals_filters_by_status()
    {
        await using var rig = await McpTestRig.StartAsync();
        var held = rig.Fixture.Host.Propose(rig.Fixture.Project, Good(rig.Fixture)).Proposal!;
        var withdrawn = rig.Fixture.Host.Propose(rig.Fixture.Project, Good(rig.Fixture)).Proposal!;
        Assert.True(rig.Fixture.Host.Withdraw(ChartProposalFixture.Client, withdrawn.Id));

        var onlyHeld = (await rig.ReadAsync("list_proposals", new { status = "held" })).GetProperty("proposals").EnumerateArray().ToList();
        var all = (await rig.ReadAsync("list_proposals")).GetProperty("proposals").EnumerateArray().ToList();
        var (bad, isError) = await rig.CallAsync("list_proposals", new { status = "pending" });

        Assert.Equal(held.Id, Assert.Single(onlyHeld).GetProperty("id").GetString());
        Assert.Equal(2, all.Count);
        Assert.True(isError);
        Assert.Contains("held", bad, StringComparison.Ordinal);
    }

    [Fact]
    public void Proposal_ids_carry_the_app_run_so_an_old_id_never_names_a_new_proposal()
    {
        var before = new ChartProposalFixture();
        var after = new ChartProposalFixture();

        var oldId = before.Host.Propose(before.Project, Good(before)).Proposal!.Id;
        var newId = after.Host.Propose(after.Project, Good(after)).Proposal!.Id;

        Assert.NotEqual(before.Host.RunTag, after.Host.RunTag);
        Assert.NotEqual(oldId, newId);
        Assert.EndsWith("-" + after.Host.RunTag, newId, StringComparison.Ordinal);
        Assert.False(after.Host.Withdraw(ChartProposalFixture.Client, oldId));
    }

    // A structure rename the fixture's chart takes (as ProposalAllRejectionsTests' good proposal).
    private static ChartProposalRequest Good(ChartProposalFixture f) => f.Request(ChartProposalKind.Structure) with
    {
        Structure = [new(ChartStructureOp.Rename, ChartStructureKind.Phrase, ChartProposalFixture.At(16), "verse", null, "chorus")]
    };

    /// <summary>Runs inline, or (while <see cref="Stall" />) never runs at all, like a UI thread stuck in a long command.</summary>
    private sealed class StallingDispatcher : IUiDispatcher
    {
        public volatile bool Stall;

        public bool CheckAccess() => true;

        public void Post(Action action) => action();

        public void PostNormal(Action action) => action();

        public Task InvokeAsync(Action action)
        {
            if (Stall) return new TaskCompletionSource().Task;
            action();
            return Task.CompletedTask;
        }

        public Task<T> InvokeAsync<T>(Func<T> func) => Stall ? new TaskCompletionSource<T>().Task : Task.FromResult(func());

        public Task<T> InvokeAsync<T>(Func<Task<T>> func) => Stall ? new TaskCompletionSource<T>().Task : func();
    }
}
