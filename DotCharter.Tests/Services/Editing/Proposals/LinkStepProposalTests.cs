using DotCharter.Services.Editing.FretAnchors;
using DotCharter.Services.Editing.Fingering;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Editing.Quality;
using DotCharter.Tests.Core.Linking;
using DotCharter.Tests.Services.State.Linking;
using DotCharter.Presentation.Screens.Editor.Inspector;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Tests.Services.Editing.Proposals;

/// <summary>
///     #1177: the link steps of a chart-steps proposal, on <see cref="LinkFixture" />'s chart (one pattern measure at
///     bars 1, 4 and 7) with a Rhythm copied from Lead and a Bass that may not share links with either. Each step runs
///     the editor's own link edit; nothing changes until Apply, which is one undo step.
/// </summary>
public sealed class LinkStepProposalTests
{
    private const string Client = "Test client";

    private sealed class Rig
    {
        public Rig()
        {
            var bass = ChartProjectCloner.CloneArrangement(H.Lead);
            bass.Name = "Bass";
            bass.ArrangementType = ArrangementType.Bass;
            H.Project.Arrangements.Add(bass);
            Host = new ChartProposalHost(new FingeringGenerationService(),
                new ChartQualityReporter(new ArrangementValidationService(new FakeAppLogger())), new FretAnchorGenerationService());
        }

        public LinkHarness H { get; } = LinkHarness.WithRhythm();
        public ChartProposalHost Host { get; }
        public ChartProject Project => H.Project;

        public static ChartArrangementTarget Lead => new(0, "Lead");
        public static ChartArrangementTarget Rhythm => new(1, "Rhythm");
        public static ChartArrangementTarget Bass => new(2, "Bass");

        public static LinkRunTarget Run(ChartArrangementTarget arrangement, int measure) =>
            new(arrangement, LinkFixture.At(measure, 0), LinkFixture.At(measure + 1, 0));

        public ChartProposalVerdict Propose(params ChartOperationStep[] steps) =>
            Host.Propose(Project, new ChartProposalRequest(Client, ChartProposalKind.Operations, -1, "", Project.GetRevision()) { Operations = steps });

        public CreateLinkStep Create(string? name, params LinkRunTarget[] runs) => new(runs, name, H.Rule);
    }

    private static string Groups(ChartProject project) => string.Join(" | ", project.LinkGroups.Select(g =>
        $"{g.Letter}:{g.Name}:" + string.Join(",", g.Placements.Select(p =>
            $"{project.Arrangements.IndexOf(p.Arrangement!)}@{p.Position.BeatId}-{p.EndPosition.BeatId}"))));

    [Fact]
    public void CreateLink_IsHeld_ChangesNothingUntilApply_ThenIsOneUndoStep()
    {
        var r = new Rig();
        var before = r.H.Snapshot();

        var proposal = AssertHeld(r.Propose(r.Create("Riff", Rig.Run(Rig.Lead, 4), Rig.Run(Rig.Rhythm, 4))));

        Assert.Equal(2, proposal.ChangeCount);
        Assert.Empty(r.Project.LinkGroups);
        Assert.Equal(ChartProposalApplyResult.Applied, r.Host.Apply(proposal.Id, r.Project, r.H.History));

        var group = Assert.Single(r.Project.LinkGroups);
        Assert.Equal("Riff", group.Name);
        Assert.Equal([r.H.Lead, r.H.Rhythm], group.Placements.Select(p => p.Arrangement));
        LinkHarness.AssertLinkedAndEqual(r.H, group, 2);
        Assert.Single(r.H.History.GetUndoSteps());
        var applied = Groups(r.Project);

        r.H.History.Undo();
        Assert.Empty(r.Project.LinkGroups);
        Assert.Equal(before, r.H.Snapshot());
        r.H.History.Redo();
        Assert.Equal(applied, Groups(r.Project));
    }

    [Fact]
    public void CreateLink_RefusesIncompatibleArrangements_DifferentContent_AndUnknownTargets()
    {
        var r = new Rig();

        var bass = r.Propose(r.Create(null, Rig.Run(Rig.Lead, 4), Rig.Run(Rig.Bass, 4)));
        var different = r.Propose(r.Create(null, Rig.Run(Rig.Lead, 4), Rig.Run(Rig.Rhythm, 5)));
        var renamed = r.Propose(r.Create(null, Rig.Run(Rig.Lead, 4), Rig.Run(new ChartArrangementTarget(1, "Lead"), 4)));

        AssertRejected(bass, Codes.StepFailed);
        Assert.Contains("cannot share links", bass.Rejections[0].Reason, StringComparison.Ordinal);
        AssertRejected(different, Codes.StepFailed);
        AssertRejected(renamed, Codes.UnknownArrangement);
        Assert.Empty(r.Project.LinkGroups);
    }

    [Fact]
    public void AProposalMadeBeforeAnEdit_IsRefusedOrTurnsStale_AndWritesNothing()
    {
        var r = new Rig();
        var step = r.Create(null, Rig.Run(Rig.Lead, 4), Rig.Run(Rig.Rhythm, 4));
        var old = r.Project.GetRevision();
        var proposal = AssertHeld(r.Propose(step));

        r.H.Link((r.H.Lead, 1), (r.H.Rhythm, 1));
        var groups = Groups(r.Project);

        Assert.Equal(ChartProposalApplyResult.Stale, r.Host.Apply(proposal.Id, r.Project, r.H.History));
        Assert.Equal(groups, Groups(r.Project));
        AssertRejected(r.Host.Propose(r.Project,
            new ChartProposalRequest(Client, ChartProposalKind.Operations, -1, "", old) { Operations = [step] }), Codes.StaleRevision);
    }

    [Fact]
    public void LinkAll_LinksTheRepeatsAcrossArrangements_AsOneUndoStep()
    {
        var r = new Rig();

        var proposal = AssertHeld(r.Propose(new LinkAllStep([Rig.Lead, Rig.Rhythm], r.H.Rule)));
        Assert.Empty(r.Project.LinkGroups);
        Assert.Equal(ChartProposalApplyResult.Applied, r.Host.Apply(proposal.Id, r.Project, r.H.History));

        Assert.NotEmpty(r.Project.LinkGroups);
        Assert.Contains(r.Project.LinkGroups, g => g.Placements.Any(p => p.Arrangement == r.H.Lead) &&
            g.Placements.Any(p => p.Arrangement == r.H.Rhythm));
        Assert.DoesNotContain(r.Project.LinkGroups.SelectMany(g => g.Placements), p => p.Arrangement == r.Project.Arrangements[2]);
        Assert.Single(r.H.History.GetUndoSteps());
        r.H.History.Undo();
        Assert.Empty(r.Project.LinkGroups);
    }

    [Fact]
    public void LinkAll_IsRefused_WhenNothingIsLeftToLink()
    {
        var r = new Rig();
        r.H.Link((r.H.Lead, 1), (r.H.Lead, 4), (r.H.Lead, 7));
        var lead = r.Propose(new LinkAllStep([Rig.Lead], r.H.Rule));

        AssertRejected(lead, Codes.StepFailed);
    }

    [Fact]
    public void GroupEdits_RenameAddUnlinkSplit_RunInOrder_AndOneUndoRestoresTheGroups()
    {
        var r = new Rig();
        var group = r.H.Link((r.H.Lead, 4), (r.H.Rhythm, 4), (r.H.Lead, 7));
        var target = new LinkGroupTarget(group.Id, group.Letter);
        var before = Groups(r.Project);
        var steps = new ChartOperationStep[]
        {
            new RenameLinkGroupStep(target, "Hook"),
            new AddLinkPlacementStep(target, [Rig.Run(Rig.Rhythm, 7)]),
            new UnlinkStep(target, [Rig.Run(Rig.Lead, 7)]),
            new SplitLinkGroupStep(target)
        };

        var proposal = AssertHeld(r.Propose(steps));
        Assert.Equal(before, Groups(r.Project));
        Assert.Equal(ChartProposalApplyResult.Applied, r.Host.Apply(proposal.Id, r.Project, r.H.History));

        // Lead keeps only bar 4, so after the split Lead's part is alone and unlinked; Rhythm's two runs keep a group.
        var left = Assert.Single(r.Project.LinkGroups);
        Assert.Equal("Hook", left.Name);
        Assert.All(left.Placements, p => Assert.Same(r.H.Rhythm, p.Arrangement));
        Assert.Equal(2, left.Placements.Count);
        Assert.Equal(2, r.H.History.GetUndoSteps().Count);

        r.H.History.Undo();
        Assert.Equal(before, Groups(r.Project));
    }

    [Fact]
    public void GroupEdits_RefuseAnUnknownGroup_AMissingPlacement_AndABlankName()
    {
        var r = new Rig();
        var group = r.H.Link((r.H.Lead, 4), (r.H.Rhythm, 4));
        var target = new LinkGroupTarget(group.Id, group.Letter);

        AssertRejected(r.Propose(new RenameLinkGroupStep(new LinkGroupTarget(group.Id, "Z"), "Hook")), Codes.UnknownLinkGroup);
        AssertRejected(r.Propose(new UnlinkStep(target, [Rig.Run(Rig.Lead, 7)])), Codes.StepFailed);
        AssertRejected(r.Propose(new RenameLinkGroupStep(target, "  ")), Codes.StepFailed);
        AssertRejected(r.Propose(new AddLinkPlacementStep(target, [Rig.Run(Rig.Bass, 7)])), Codes.StepFailed);
        Assert.Equal("A", Assert.Single(r.Project.LinkGroups).Letter);
    }

    [Fact]
    public void Planning_IsDeterministic_TwoClonesLinkTheSame()
    {
        var r = new Rig();
        ChartOperationStep[] steps = [new LinkAllStep([Rig.Lead, Rig.Rhythm], r.H.Rule)];

        var results = Enumerable.Range(0, 2).Select(_ =>
        {
            var clone = ChartProjectCloner.Clone(r.Project);
            var plan = ChartOperationRegistry.Default.Plan(clone, steps, out var rejection);
            Assert.Null(rejection);
            Assert.Empty(clone.LinkGroups);
            plan!.Action.Execute();
            return (plan.Changes, Groups(clone));
        }).ToList();

        Assert.Equal(results[0], results[1]);
    }

    [Fact]
    public void UnlinkAll_TakesEveryLinkOutOfTheNamedArrangements_OrTheWholeProject_AsOneUndoStep()
    {
        var r = new Rig();
        r.H.Link((r.H.Lead, 1), (r.H.Lead, 4), (r.H.Lead, 7));
        r.H.Link((r.H.Rhythm, 1), (r.H.Rhythm, 4));
        var linked = Groups(r.Project);

        var lead = AssertHeld(r.Propose(new UnlinkAllStep([Rig.Lead])));
        Assert.Equal(linked, Groups(r.Project));
        Assert.Equal(ChartProposalApplyResult.Applied, r.Host.Apply(lead.Id, r.Project, r.H.History));
        var left = Assert.Single(r.Project.LinkGroups);
        Assert.All(left.Placements, p => Assert.Same(r.H.Rhythm, p.Arrangement));
        r.H.History.Undo();
        Assert.Equal(linked, Groups(r.Project));

        var all = AssertHeld(r.Propose(new UnlinkAllStep(null)));
        Assert.Equal(ChartProposalApplyResult.Applied, r.Host.Apply(all.Id, r.Project, r.H.History));
        Assert.Empty(r.Project.LinkGroups);
        r.H.History.Undo();
        Assert.Equal(linked, Groups(r.Project));
    }

    [Fact]
    public void UnlinkAll_IsRefused_WithNoLinks_OrAnUnknownArrangement()
    {
        var r = new Rig();
        AssertRejected(r.Propose(new UnlinkAllStep(null)), Codes.StepFailed);
        r.H.Link((r.H.Rhythm, 1), (r.H.Rhythm, 4));
        AssertRejected(r.Propose(new UnlinkAllStep([Rig.Lead])), Codes.StepFailed);
        AssertRejected(r.Propose(new UnlinkAllStep([new ChartArrangementTarget(0, "Nope")])), Codes.UnknownArrangement);
    }

    [Fact]
    public void UnlinkAll_ReadsAsAPlainLine_InTheReviewBlock()
    {
        var english = FakeLocalization.English();

        Assert.Equal("1. Unlink everything in Lead, Rhythm",
            ChartOperationProposalText.Full([new UnlinkAllStep([Rig.Lead, Rig.Rhythm])], english, []));
        Assert.Equal("1. Unlink everything in the project",
            ChartOperationProposalText.Full([new UnlinkAllStep(null)], english, []));
    }

    private static ChartProposal AssertHeld(ChartProposalVerdict verdict)
    {
        Assert.True(verdict.IsHeld, string.Join("; ", verdict.Rejections.Select(x => $"{x.Code}: {x.Reason}")));
        return verdict.Proposal!;
    }

    private static void AssertRejected(ChartProposalVerdict verdict, string code)
    {
        Assert.False(verdict.IsHeld, "the proposal was held");
        Assert.Equal(code, verdict.Rejections.Single().Code);
    }
}
