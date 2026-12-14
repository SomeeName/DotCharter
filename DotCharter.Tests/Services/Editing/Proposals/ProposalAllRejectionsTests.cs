using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Editing.Quality;
using static DotCharter.Tests.Services.Editing.Proposals.ChartProposalFixture;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Tests.Services.Editing.Proposals;

/// <summary>
///     a refused proposal lists every problem the checks found, not only the first, each at the spot it is about,
///     and a dry run runs the same checks, gives the same list and holds nothing.
/// </summary>
public sealed class ProposalAllRejectionsTests
{
    [Fact]
    public void AStructureProposalWithThreeBadChanges_ListsAllThree_EachAtItsOwnSpot()
    {
        var f = new ChartProposalFixture();
        var offBeat = new FractionalPosition(6, new Fraction(1, 2));
        var request = f.Request(ChartProposalKind.Structure) with
        {
            Structure =
            [
                new(ChartStructureOp.Rename, ChartStructureKind.Phrase, At(4), "nope", null, "bridge"),
                new(ChartStructureOp.Add, ChartStructureKind.Phrase, null, null, offBeat, "bridge"),
                new(ChartStructureOp.Add, ChartStructureKind.Section, null, null, At(20), "not a section"),
            ]
        };

        var verdict = f.Host.Propose(f.Project, request);

        Assert.False(verdict.IsHeld, "the proposal was held");
        Assert.Equal([(Codes.UnknownMarker, At(4)), (Codes.OffGrid, offBeat), (Codes.SectionName, At(20))],
            verdict.Rejections.Select(r => (r.Code, r.At!.Value)));
    }

    [Fact]
    public void FindingsAStructureProposalAdds_AreEachPlacedAtTheFinding_NotAtTheFirstChange()
    {
        var f = new ChartProposalFixture();
        // The empty phrase is added first, the section without a phrase of its own second, at an earlier beat.
        var request = f.Request(ChartProposalKind.Structure) with
        {
            Structure =
            [
                new(ChartStructureOp.Add, ChartStructureKind.Phrase, null, null, At(28), "outro"),
                new(ChartStructureOp.Add, ChartStructureKind.Section, null, null, At(12), "chorus"),
            ]
        };

        var verdict = f.Host.Propose(f.Project, request);

        Assert.False(verdict.IsHeld, "the proposal was held");
        Assert.All(verdict.Rejections, r => Assert.Equal(Codes.Rules, r.Code));
        Assert.Contains(verdict.Rejections, r => r.At == At(12));
        Assert.Contains(verdict.Rejections, r => r.At == At(28) && r.Reason.Contains("D03", StringComparison.Ordinal));
    }

    [Fact]
    public void AnAnchorProposal_ListsEveryBadEcho_EachAtItsNote()
    {
        var f = new ChartProposalFixture();
        var request = f.Anchors(0, 8, new ProposalAnchor(At(0), 4, 4));
        var notes = request.Notes!.Where(n => n.Position != At(5))
            .Select(n => n.Position == At(1) || n.Position == At(3) ? n with { Fret = n.Fret + 1 } : n).ToList();

        var verdict = f.Host.Propose(f.Project, request with { Notes = notes });

        Assert.Equal([(Codes.FretsChanged, At(1)), (Codes.FretsChanged, At(3)), (Codes.SoundMissing, At(5))],
            verdict.Rejections.Select(r => (r.Code, r.At!.Value)));
    }

    [Fact]
    public void ChartStepsThatFail_AreAllListed_NotOnlyTheFirst()
    {
        var f = new ChartProposalFixture();
        var reporter = new ChartQualityReporter(new ArrangementValidationService(new FakeAppLogger()));
        var lead = new ChartArrangementTarget(0, "Lead");
        var request = new ChartProposalRequest(Client, ChartProposalKind.Operations, -1, "", f.Project.GetRevision())
        {
            Operations =
            [
                new FixFindingStep(lead, "E04", 100, null, false, reporter),
                new FixFindingStep(lead, "L07", 200, null, false, reporter),
                new FixFindingStep(lead, "I20", 300, null, false, reporter),
            ]
        };

        var verdict = f.Host.Propose(f.Project, request);

        Assert.Equal(3, verdict.Rejections.Count);
        Assert.All(verdict.Rejections, r => Assert.Equal(Codes.StepFailed, r.Code));
        Assert.Equal(["step 1", "step 2", "step 3"], verdict.Rejections.Select(r => r.Reason[..6]));
    }

    [Fact]
    public void AnchorStepsThatFail_AreListedWithTheOtherFailingSteps_AndADryRunShowsTheAnchorTheGoodStepSets()
    {
        var f = new ChartProposalFixture();
        var reporter = new ChartQualityReporter(new ArrangementValidationService(new FakeAppLogger()));
        var lead = new ChartArrangementTarget(0, "Lead");
        var request = new ChartProposalRequest(Client, ChartProposalKind.Operations, -1, "", f.Project.GetRevision())
        {
            Operations =
            [
                new SetAnchorStep(lead, null, At(4), 23, 4),
                new FixFindingStep(lead, "E04", 100, null, false, reporter),
                new SetAnchorStep(lead, null, At(12), 7, 4),
                new SetAnchorWidthStep(lead, null, At(16), 13),
            ]
        };

        var verdict = f.Host.Propose(f.Project, request with { DryRun = true });

        // The steps' rows come first; the findings the good step's anchor would add follow them.
        var steps = verdict.Rejections.Where(r => r.Reason.StartsWith("step ", StringComparison.Ordinal)).ToList();
        Assert.Equal([Codes.AnchorRange, Codes.StepFailed, Codes.AnchorRange], steps.Select(r => r.Code));
        Assert.Equal(["step 1", "step 2", "step 4"], steps.Select(r => r.Reason[..6]));
        var added = Assert.Single(verdict.Preview!.Arrangements).AddedAnchors;
        Assert.Equal(new PreviewAnchor(0, At(12), 7, 4), Assert.Single(added));
        Assert.Equal(f.Host.Propose(f.Project, request).Rejections, verdict.Rejections);
    }

    [Fact]
    public void ADryRun_GivesTheSameList_AndHoldsNothing()
    {
        var f = new ChartProposalFixture();
        var bad = f.Request(ChartProposalKind.Structure) with
        {
            Structure =
            [
                new(ChartStructureOp.Rename, ChartStructureKind.Phrase, At(4), "nope", null, "bridge"),
                new(ChartStructureOp.Add, ChartStructureKind.Section, null, null, At(20), "not a section"),
            ]
        };
        var good = f.Request(ChartProposalKind.Structure) with
        {
            Structure = [new(ChartStructureOp.Rename, ChartStructureKind.Phrase, At(16), "verse", null, "chorus")]
        };
        var projectRevision = f.Project.GetRevision();
        var revision = f.Arrangement.GetRevision();
        var before = f.Snapshot();

        var dryBad = f.Host.Propose(f.Project, bad with { DryRun = true });
        var dryGood = f.Host.Propose(f.Project, good with { DryRun = true });

        Assert.True(dryBad.IsDryRun);
        Assert.Equal(f.Host.Propose(f.Project, bad).Rejections, dryBad.Rejections);
        Assert.True(dryGood.Passed, string.Join("; ", dryGood.Rejections.Select(r => r.Reason)));
        Assert.False(dryGood.IsHeld, "a dry run was held");
        Assert.Equal("", dryGood.Proposal!.Id);
        Assert.Empty(f.Host.List());
        Assert.Equal(projectRevision, f.Project.GetRevision());
        Assert.Equal(revision, f.Arrangement.GetRevision());
        Assert.Equal(before, f.Snapshot());
        Assert.Equal("p1-" + f.Host.RunTag, f.Host.Propose(f.Project, good).Proposal!.Id);
    }

    [Fact]
    public void AnAnswerWithTooManyProblems_IsCut_WithOneRowSayingHowManyAreLeft()
    {
        var rows = Enumerable.Range(0, ChartProposalVerdict.MaxRejections + 7)
            .Select(i => new ChartProposalRejection(Codes.OffGrid, "x", At(i))).ToList();

        var verdict = ChartProposalVerdict.Refused(rows);

        Assert.Equal(ChartProposalVerdict.MaxRejections + 1, verdict.Rejections.Count);
        Assert.Equal(Codes.MoreRejections, verdict.Rejections[^1].Code);
        Assert.StartsWith("7 more", verdict.Rejections[^1].Reason, StringComparison.Ordinal);
    }
}
