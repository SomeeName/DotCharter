using System.Text.Json;
using DotCharter.Mcp.Tools;
using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Proposals;
using static DotCharter.Tests.Services.Editing.Proposals.ChartProposalFixture;

namespace DotCharter.Tests.Services.Editing.Proposals;

/// <summary>#1589: the charter ticks some steps of a chart-steps proposal, accepts those and leaves a note on the rest.</summary>
public sealed class ChartProposalPartialAcceptTests
{
    private sealed class Rig
    {
        public Rig()
        {
            var state = new ProjectState { ActiveProject = F.Project, ActiveArrangement = F.Arrangement, ActiveLevel = F.Level };
            History = new HistoryService(new FakeAppLogger(), new EditingScope(state));
        }

        public ChartProposalFixture F { get; } = new();
        public HistoryService History { get; }
        public ChartProposalHost Host => F.Host;
        public ChartArrangementTarget Lead => new(0, F.Arrangement.Name);

        public ChartProposal Propose(string? baseId, params ChartOperationStep[] steps)
        {
            var verdict = Host.Propose(F.Project, new ChartProposalRequest(Client, ChartProposalKind.Operations, -1, "", F.Project.GetRevision())
            {
                Operations = steps,
                BaseId = baseId
            });
            Assert.True(verdict.IsHeld, string.Join("; ", verdict.Rejections.Select(x => $"{x.Code}: {x.Reason}")));
            return verdict.Proposal!;
        }

        public ChartProposal ThreeEvents() => Propose(null, new AddEventStep(Lead, At(24), ["E3"]), new AddEventStep(Lead, At(28), ["E3"]),
            new AddEventStep(Lead, At(30), ["E3"]));

        public bool HasEvent(int beat) => F.Arrangement.EventPoints.Any(e => e.Position == At(beat) && e.Events == "E3");
    }

    [Fact]
    public async Task ThreeSteps_OneUnticked_TheOthersLandAsOneUndoStep_AndTheMcpAnswerReportsTheDroppedOneWithItsNote()
    {
        var r = new Rig();
        var p = r.ThreeEvents();

        var result = r.Host.ApplySelected(p.Id, r.F.Project, r.History, [1, 3], new Dictionary<int, string?> { [2] = "  too   early here " });

        Assert.Equal(ChartProposalApplyResult.Applied, result.Result);
        Assert.True(r.HasEvent(24));
        Assert.False(r.HasEvent(28));
        Assert.True(r.HasEvent(30));
        Assert.Single(r.History.GetUndoSteps());
        var held = r.Host.List().Single(x => x.Id == p.Id);
        Assert.Equal(ChartProposalStatus.Applied, held.Status);
        Assert.Equal([1, 3], held.Partial!.Landed);
        var dropped = Assert.Single(held.Partial.Dropped);
        Assert.Equal((2, "too early here"), (dropped.Step, dropped.Note));

        var answer = JsonSerializer.Serialize(await new McpWaitProposalTool(r.Host).WaitAsync(Client, new WaitProposalArgs(p.Id)));
        Assert.Contains("\"landed\":[1,3]", answer);
        Assert.Contains("\"step\":2", answer);
        Assert.Contains("too early here", answer);
    }

    [Fact]
    public void AKeptStepThatNeedsAnUntickedOne_IsRefused_NamingBoth_AndNothingIsWritten()
    {
        var r = new Rig();
        var p = r.Propose(null, new AddEventStep(r.Lead, At(24), ["E3"]), new EditEventStep(r.Lead, At(24), ["B0"]));

        var result = r.Host.ApplySelected(p.Id, r.F.Project, r.History, [2]);

        Assert.Equal(ChartProposalApplyResult.PartialRefused, result.Result);
        Assert.Contains("step 2", result.Refusal);
        Assert.Contains("step 1", result.Refusal);
        Assert.False(r.HasEvent(24));
        Assert.Empty(r.History.GetUndoSteps());
        Assert.Equal(ChartProposalStatus.Held, r.Host.List().Single(x => x.Id == p.Id).Status);
    }

    [Fact]
    public void AProposalStackedOnAPartlyAcceptedBase_TurnsStale_WithAReason()
    {
        var r = new Rig();
        var baseProposal = r.Propose(null, new AddEventStep(r.Lead, At(24), ["E3"]), new AddEventStep(r.Lead, At(28), ["E3"]));
        var stacked = r.Propose(baseProposal.Id, new EditEventStep(r.Lead, At(28), ["B0"]));

        Assert.Equal(ChartProposalApplyResult.Applied, r.Host.ApplySelected(baseProposal.Id, r.F.Project, r.History, [1]).Result);

        var now = r.Host.List().Single(x => x.Id == stacked.Id);
        Assert.Equal(ChartProposalStatus.Stale, now.Status);
        Assert.Contains("partly accepted", now.StaleReason);
        Assert.Contains(baseProposal.Id, now.StaleReason);
    }
}
