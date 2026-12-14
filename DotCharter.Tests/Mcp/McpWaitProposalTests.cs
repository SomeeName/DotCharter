using DotCharter.Services.Editing.Proposals;
using DotCharter.Tests.Services.Editing.Proposals;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     wait_proposal answers when the charter accepts, rejects or the sender withdraws a held proposal, answers at
///     once for one already decided, and ends cleanly (state held) when the timeout passes.
/// </summary>
public sealed class McpWaitProposalTests
{
    private static readonly int[] PowerC = [-1, 3, 5, 5, -1, -1];

    private static async Task<string> HoldAsync(McpTestRig rig)
    {
        var verdict = await rig.ReadAsync("propose_fingering", new
        {
            chords = new[] { new { at = "3.1", frets = PowerC, fingers = new[] { -1, 1, 3, 3, -1, -1 } } },
            arrangement = 0,
            arrangementName = "Lead",
            revision = rig.Fixture.Arrangement.GetRevision()
        });
        Assert.Equal("held", verdict.GetProperty("status").GetString());
        return verdict.GetProperty("id").GetString()!;
    }

    [Fact]
    public async Task Accepting_a_held_proposal_while_waiting_answers_applied_with_the_new_revision()
    {
        await using var rig = await McpTestRig.StartAsync();
        var id = await HoldAsync(rig);
        var wait = rig.ReadAsync("wait_proposal", new { id, timeoutSeconds = 30 });

        Assert.Equal(ChartProposalApplyResult.Applied, rig.Fixture.Host.Apply(id, rig.Fixture.Project, rig.Fixture.History));

        var answer = await wait;
        Assert.Equal("applied", answer.GetProperty("state").GetString());
        Assert.True(answer.GetProperty("answered").GetBoolean());
        Assert.Equal(rig.Fixture.Project.GetRevision(), answer.GetProperty("appliedRevision").GetInt64());
    }

    [Fact]
    public async Task Rejecting_with_a_reason_answers_the_reason()
    {
        await using var rig = await McpTestRig.StartAsync();
        var id = await HoldAsync(rig);
        var wait = rig.ReadAsync("wait_proposal", new { id, timeoutSeconds = 30 });

        Assert.True(rig.Fixture.Host.Reject(id, "too busy"));

        var answer = await wait;
        Assert.Equal("rejected", answer.GetProperty("state").GetString());
        Assert.Equal("too busy", answer.GetProperty("reason").GetString());
    }

    [Fact]
    public async Task A_proposal_already_decided_and_an_unknown_id_answer_at_once()
    {
        await using var rig = await McpTestRig.StartAsync();
        var id = await HoldAsync(rig);
        Assert.True(rig.Fixture.Host.Reject(id));

        var decided = await rig.ReadAsync("wait_proposal", new { id, timeoutSeconds = 600 });
        var unknown = await rig.ReadAsync("wait_proposal", new { id = "nope", timeoutSeconds = 600 });

        Assert.Equal("rejected", decided.GetProperty("state").GetString());
        Assert.False(decided.TryGetProperty("reason", out _));
        Assert.Equal("unknown", unknown.GetProperty("state").GetString());
        Assert.False(unknown.GetProperty("answered").GetBoolean());
    }

    [Fact]
    public async Task A_timeout_answers_the_proposal_still_held()
    {
        await using var rig = await McpTestRig.StartAsync();
        var id = await HoldAsync(rig);

        var answer = await rig.ReadAsync("wait_proposal", new { id, timeoutSeconds = 1 });

        Assert.Equal("held", answer.GetProperty("state").GetString());
        Assert.False(answer.GetProperty("answered").GetBoolean());
    }

    [Fact]
    public async Task The_host_wait_holds_until_the_state_changes_and_a_timeout_returns_the_held_proposal()
    {
        await using var rig = await McpTestRig.StartAsync();
        var host = rig.Fixture.Host;
        var id = await HoldAsync(rig);

        var timedOut = await host.WaitAnsweredAsync(ChartProposalFixture.Client, id, TimeSpan.FromMilliseconds(30), TestContext.Current.CancellationToken);
        var waiting = host.WaitAnsweredAsync(ChartProposalFixture.Client, id, TimeSpan.FromMinutes(5), TestContext.Current.CancellationToken);
        await Task.Yield();
        Assert.False(waiting.IsCompleted);
        Assert.True(host.Withdraw(ChartProposalFixture.Client, id));

        Assert.Equal(ChartProposalStatus.Held, timedOut!.Status);
        Assert.Equal(ChartProposalStatus.Withdrawn, (await waiting)!.Status);
        Assert.Null(await host.WaitAnsweredAsync("someone else", id, TimeSpan.FromMilliseconds(30), TestContext.Current.CancellationToken));
    }
}
