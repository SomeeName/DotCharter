using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Proposals;
using static DotCharter.Tests.Services.Editing.Proposals.ChartProposalFixture;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Tests.Services.Editing.Proposals;

/// <summary>
///     #1382: a chart-steps proposal may ask to hold the steps that can run and leave out the others (never the default),
///     and an applied proposal can be reverted by its id: exactly what it changed goes back, an edit the charter made
///     somewhere else since stays, and the revert is refused once the same place was edited after it.
/// </summary>
public sealed class ProposalPartialHoldAndRevertTests
{
    private static readonly ChartArrangementTarget Lead = new(0, "Lead");

    private sealed class Rig
    {
        public Rig()
        {
            CopyEditsStepProposalTests.MakeLeadClean(F);
            var state = new ProjectState { ActiveProject = F.Project, ActiveArrangement = F.Arrangement, ActiveLevel = F.Level };
            History = new HistoryService(new FakeAppLogger(), new EditingScope(state));
        }

        public ChartProposalFixture F { get; } = new();
        public HistoryService History { get; }

        public ChartProposalVerdict Propose(bool skipFailing, params ChartOperationStep[] steps) =>
            F.Host.Propose(F.Project, new ChartProposalRequest(Client, ChartProposalKind.Operations, -1, "", F.Project.GetRevision())
            {
                Operations = steps,
                SkipFailingSteps = skipFailing
            });

        public string Markers() => string.Join(";", F.Arrangement.EventPoints.OrderBy(e => e.Position)
            .Select(e => $"{e.Position.BeatId}:{e.Phrase}:{e.Events}"));

        public string Apply(ChartProposalVerdict verdict)
        {
            var proposal = AssertHeld(verdict);
            Assert.Equal(ChartProposalApplyResult.Applied, F.Host.Apply(proposal.Id, F.Project, History));
            return proposal.Id;
        }
    }

    private static ChartOperationStep[] TenSteps() =>
    [
        .. new[] { 1, 2, 3, 5, 6, 7, 9, 10, 11 }.Select(b => (ChartOperationStep)new AddEventStep(Lead, At(b), ["B0"])),
        new AddEventStep(Lead, At(13), ["X9"])
    ];

    [Fact]
    public void SkipFailingSteps_HoldsTheNineThatRun_AndListsTheOneLeftOut()
    {
        var r = new Rig();

        var verdict = r.Propose(true, TenSteps());

        var held = AssertHeld(verdict);
        Assert.Equal(9, held.Operations!.Steps.Count);
        var skipped = Assert.Single(verdict.Skipped);
        Assert.Equal(Codes.UnknownEvent, skipped.Code);
        Assert.StartsWith("step 10 (add-event)", skipped.Reason, StringComparison.Ordinal);
        r.Apply(verdict);
        Assert.Equal(9, r.F.Arrangement.EventPoints.Count(e => e.Events == "B0"));
    }

    [Fact]
    public void WithoutTheOption_OneFailingStepStillRefusesTheWholeProposal()
    {
        var r = new Rig();

        var verdict = r.Propose(false, TenSteps());

        Assert.Null(verdict.Proposal);
        Assert.Empty(verdict.Skipped);
        Assert.Contains(verdict.Rejections, x => x.Code == Codes.UnknownEvent);
    }

    [Fact]
    public void SkipFailingSteps_WhenEveryStepFails_IsARefusal()
    {
        var r = new Rig();

        var verdict = r.Propose(true, new AddEventStep(Lead, At(13), ["X9"]), new AddEventStep(Lead, At(14), ["X8"]));

        Assert.Null(verdict.Proposal);
        Assert.Equal(2, verdict.Rejections.Count(x => x.Code == Codes.UnknownEvent));
    }

    [Fact]
    public void Revert_PutsBackExactlyWhatTheProposalChanged_AndALaterUnrelatedEditSurvives()
    {
        var r = new Rig();
        var before = r.Markers();
        var applied = r.Apply(r.Propose(false, new AddEventStep(Lead, At(24), ["E3"]), new AddEventStep(Lead, At(25), ["B0"])));
        Assert.Contains("24::E3", r.Markers(), StringComparison.Ordinal);
        // The charter edits somewhere else afterwards: a new marker in measure 3.
        r.F.Arrangement.EventPoints.Add(new EventPoint { Position = At(8), Events = "e1" });

        var revert = AssertHeld(r.F.Host.ProposeRevert(r.F.Project, Client, applied));
        Assert.Equal(ChartProposalApplyResult.Applied, r.F.Host.Apply(revert.Id, r.F.Project, r.History));

        Assert.Equal(before, string.Join(";", r.Markers().Split(';').Where(m => m != "8::e1")));
        Assert.DoesNotContain("24::", r.Markers(), StringComparison.Ordinal);
        Assert.Contains("8::e1", r.Markers(), StringComparison.Ordinal);
        Assert.Equal(revert.Id, r.F.Host.List().Single(p => p.Id == applied).RevertedBy);
        // One undo takes the revert back.
        r.History.Undo();
        Assert.Contains("24::E3", r.Markers(), StringComparison.Ordinal);
        Assert.Contains("8::e1", r.Markers(), StringComparison.Ordinal);
    }

    [Fact]
    public void Revert_IsRefused_AfterAnEditInTheSamePlace_AndAHeldRevertTurnsStale()
    {
        var r = new Rig();
        var applied = r.Apply(r.Propose(false, new AddEventStep(Lead, At(24), ["E3"])));
        var revert = AssertHeld(r.F.Host.ProposeRevert(r.F.Project, Client, applied));

        r.F.Arrangement.EventPoints.Single(e => e.Position == At(24)).Events = "E3,B0";

        Assert.Equal(ChartProposalHost.StaleEditedSince, r.F.Host.OutOfDateReason(revert.Id, r.F.Project));
        Assert.Equal(ChartProposalApplyResult.Stale, r.F.Host.Apply(revert.Id, r.F.Project, r.History));
        AssertRejected(r.F.Host.ProposeRevert(r.F.Project, Client, applied), Codes.NotRevertable, "edited since");
        Assert.Contains("24::E3,B0", r.Markers(), StringComparison.Ordinal);
    }

    [Fact]
    public void Revert_IsRefused_ForAProposalThatIsNotApplied_OrAWholeProjectStep()
    {
        var r = new Rig();
        var held = AssertHeld(r.Propose(false, new AddEventStep(Lead, At(24), ["E3"])));

        AssertRejected(r.F.Host.ProposeRevert(r.F.Project, Client, held.Id), Codes.NotRevertable, "no applied proposal");
        AssertRejected(r.F.Host.ProposeRevert(r.F.Project, Client, "p99-zzzz"), Codes.NotRevertable, "no applied proposal");
    }

    private static ChartProposal AssertHeld(ChartProposalVerdict verdict)
    {
        Assert.True(verdict.IsHeld, string.Join("; ", verdict.Rejections.Select(x => $"{x.Code}: {x.Reason}")));
        return verdict.Proposal!;
    }

    private static void AssertRejected(ChartProposalVerdict verdict, string code, string reasonPart)
    {
        Assert.False(verdict.IsHeld, "the proposal was held");
        var rejection = verdict.Rejections.Single();
        Assert.Equal(code, rejection.Code);
        Assert.Contains(reasonPart, rejection.Reason, StringComparison.Ordinal);
    }
}
