using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Proposals;
using static DotCharter.Tests.Services.Editing.Proposals.ChartProposalFixture;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Tests.Services.Editing.Proposals;

/// <summary>
///     a chart-steps proposal that builds on a held one. The first adds an event at beat 24; the second edits that
///     event, so it can only be checked on the chart as it is after the first.
/// </summary>
public sealed class ChartProposalStackTests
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

        public ChartProposalVerdict Propose(string? baseId, params ChartOperationStep[] steps) =>
            Host.Propose(F.Project, new ChartProposalRequest(Client, ChartProposalKind.Operations, -1, "", F.Project.GetRevision())
            {
                Operations = steps,
                BaseId = baseId
            });

        public ChartProposal AddEvent() => AssertHeld(Propose(null, new AddEventStep(Lead, At(24), ["E3"])));

        public ChartProposal EditEventOn(string baseId) => AssertHeld(Propose(baseId, new EditEventStep(Lead, At(24), ["B0"])));

        public string? EventsAt24() => F.Arrangement.EventPoints.SingleOrDefault(e => e.Position == At(24))?.Events;
    }

    private static ChartProposal AssertHeld(ChartProposalVerdict verdict)
    {
        Assert.True(verdict.IsHeld, string.Join("; ", verdict.Rejections.Select(x => $"{x.Code}: {x.Reason}")));
        return verdict.Proposal!;
    }

    [Fact]
    public void BothAccepted_InOrder_TheSecondAppliesOnTheNewRevision()
    {
        var r = new Rig();
        var first = r.AddEvent();
        var second = r.EditEventOn(first.Id);

        Assert.Equal(first.Id, second.BaseId);
        Assert.Contains(first.Id, r.Host.OutOfDateReason(second.Id, r.F.Project));

        Assert.Equal(ChartProposalApplyResult.Applied, r.Host.Apply(first.Id, r.F.Project, r.History));
        Assert.Null(r.Host.OutOfDateReason(second.Id, r.F.Project));
        Assert.Equal(ChartProposalApplyResult.Applied, r.Host.Apply(second.Id, r.F.Project, r.History));

        Assert.Equal("B0", r.EventsAt24());
        Assert.Equal(2, r.History.GetUndoSteps().Count);
    }

    [Fact]
    public void RejectingTheBase_MakesTheStackedOneStale_NamingTheBase()
    {
        var r = new Rig();
        var first = r.AddEvent();
        var second = r.EditEventOn(first.Id);
        var third = AssertHeld(r.Propose(second.Id, new EditEventStep(r.Lead, At(24), ["E3"])));

        Assert.True(r.Host.Reject(first.Id, "no", r.F.Project));

        var stale = r.Host.List().Single(p => p.Id == second.Id);
        Assert.Equal(ChartProposalStatus.Stale, stale.Status);
        Assert.Equal($"its base {first.Id} was rejected", stale.StaleReason);
        var deeper = r.Host.List().Single(p => p.Id == third.Id);
        Assert.Equal(ChartProposalStatus.Stale, deeper.Status);
        Assert.Contains(second.Id, deeper.StaleReason);
        Assert.Equal(ChartProposalApplyResult.NotHeld, r.Host.Apply(second.Id, r.F.Project, r.History));
        Assert.Null(r.EventsAt24());
    }

    [Fact]
    public void WithdrawingTheBase_MakesTheStackedOneStale()
    {
        var r = new Rig();
        var first = r.AddEvent();
        var second = r.EditEventOn(first.Id);

        Assert.True(r.Host.Withdraw(Client, first.Id, r.F.Project));

        Assert.Equal(ChartProposalStatus.Stale, r.Host.List().Single(p => p.Id == second.Id).Status);
        Assert.Contains("withdrawn", r.Host.List().Single(p => p.Id == second.Id).StaleReason);
    }

    [Fact]
    public void AcceptingTheStackedOneFirst_IsRefused_WithAReason_AndWritesNothing()
    {
        var r = new Rig();
        var first = r.AddEvent();
        var second = r.EditEventOn(first.Id);
        var before = r.F.Snapshot();

        Assert.Equal(ChartProposalApplyResult.BaseNotApplied, r.Host.Apply(second.Id, r.F.Project, r.History));

        Assert.Contains(first.Id, r.Host.WaitingForBase(second.Id));
        Assert.Equal(ChartProposalStatus.Held, r.Host.List().Single(p => p.Id == second.Id).Status);
        Assert.Equal(before, r.F.Snapshot());
        Assert.Empty(r.History.GetUndoSteps());
        Assert.Equal(ChartProposalApplyResult.Applied, r.Host.Apply(first.Id, r.F.Project, r.History));
        Assert.Null(r.Host.WaitingForBase(second.Id));
    }

    [Fact]
    public void WithoutABase_TheSameSteps_AreRefused_OnTheLiveChart()
    {
        var r = new Rig();

        var verdict = r.Propose(null, new EditEventStep(r.Lead, At(24), ["B0"]));

        Assert.False(verdict.Passed);
    }

    [Fact]
    public void ABaseThatIsNotHeldAndTheSenders_IsRefused()
    {
        var r = new Rig();
        var first = r.AddEvent();

        Assert.Equal(Codes.BadBase, Assert.Single(r.Propose("p99-zzzz", new AddEventStep(r.Lead, At(25), ["B0"])).Rejections).Code);
        var foreign = r.Host.Propose(r.F.Project, new ChartProposalRequest("someone else", ChartProposalKind.Operations, -1, "", r.F.Project.GetRevision())
        {
            Operations = [new AddEventStep(r.Lead, At(25), ["B0"])],
            BaseId = first.Id
        });
        Assert.Equal(Codes.BadBase, Assert.Single(foreign.Rejections).Code);
    }
}
