using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Proposals;
using static DotCharter.Tests.Services.Editing.Proposals.ChartProposalFixture;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Tests.Services.Editing.Proposals;

/// <summary>
///     Every chart proposal kind that quotes a revision can build on a held proposal, the same way chart steps do (#1564):
///     the check runs on the chart as the base leaves it, applying out of order is refused, and a rejected base turns the
///     stacked one stale. Frets [3,5,5,-1,-1,-1] on the chord at beat 18 only exist after the base steps ran.
/// </summary>
public sealed class ChartProposalStackKindsTests
{
    private static readonly int[] GFrets = [3, 5, 5, -1, -1, -1];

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
        public ProposalChord NewG => new(At(18), GFrets);

        // Chart steps that turn the chord at beat 18 into a G5 shape.
        public ChartProposal Regret() => Held(Host.Propose(F.Project,
            new ChartProposalRequest(Client, ChartProposalKind.Operations, -1, "", F.Project.GetRevision())
            {
                Operations = [new SetChordFretsStep(new ChartArrangementTarget(0, F.Arrangement.Name), null, At(18), GFrets)]
            }));

        // A structure proposal that renames the phrase "verse" at beat 16.
        public ChartProposal RenameVerse() => Held(Host.Propose(F.Project, F.Request(ChartProposalKind.Structure) with
        {
            Structure = [new ChartStructureChange(ChartStructureOp.Rename, ChartStructureKind.Phrase, At(16), "verse", null, "chorus")]
        }));

        public ChartProposalVerdict Propose(ChartProposalRequest request, string? baseId) => Host.Propose(F.Project, request with { BaseId = baseId });

        public ChartProposalApplyResult Apply(ChartProposal p) => Host.Apply(p.Id, F.Project, History);
    }

    private static ChartProposal Held(ChartProposalVerdict verdict)
    {
        Assert.True(verdict.IsHeld, string.Join("; ", verdict.Rejections.Select(x => $"{x.Code}: {x.Reason}")));
        return verdict.Proposal!;
    }

    private static void AssertStacksInOrder(Rig r, ChartProposal first, ChartProposal second)
    {
        Assert.Equal(first.Id, second.BaseId);
        Assert.Contains(first.Id, r.Host.OutOfDateReason(second.Id, r.F.Project));
        Assert.Equal(ChartProposalApplyResult.BaseNotApplied, r.Apply(second));
        Assert.Equal(ChartProposalApplyResult.Applied, r.Apply(first));
        Assert.Null(r.Host.OutOfDateReason(second.Id, r.F.Project));
        Assert.Equal(ChartProposalApplyResult.Applied, r.Apply(second));
    }

    [Fact]
    public void ChordNames_QuoteTheChartTheBaseLeaves()
    {
        var r = new Rig();
        var request = r.F.Request(ChartProposalKind.ChordNames) with { Chords = [r.NewG with { Name = "G" }] };
        Assert.False(r.Propose(request, null).Passed);

        var first = r.Regret();
        var second = Held(r.Propose(request, first.Id));

        AssertStacksInOrder(r, first, second);
        Assert.Equal("G", r.F.TemplateById(r.F.ChordAt(18).TemplateId).Name);
    }

    [Fact]
    public void Fingering_QuotesTheChartTheBaseLeaves()
    {
        var r = new Rig();
        var request = r.F.Request(ChartProposalKind.Fingering) with { Chords = [r.NewG with { Fingers = [1, 2, 4, -1, -1, -1] }] };
        Assert.False(r.Propose(request, null).Passed);

        var first = r.Regret();
        var second = Held(r.Propose(request, first.Id));

        AssertStacksInOrder(r, first, second);
    }

    [Fact]
    public void Anchors_QuoteTheChartTheBaseLeaves()
    {
        var r = new Rig();
        var request = r.F.Request(ChartProposalKind.Anchors) with
        {
            Start = At(16),
            End = At(20),
            Anchors = [new ProposalAnchor(At(16), 3, 5)],
            Notes = [],
            Chords = [r.F.Chord(16), r.NewG]
        };
        Assert.False(r.Propose(request, null).Passed);

        var first = r.Regret();
        var second = Held(r.Propose(request, first.Id));

        AssertStacksInOrder(r, first, second);
    }

    [Fact]
    public void Structure_OnStructure_ChecksTheRenamedMarker()
    {
        var r = new Rig();
        var request = r.F.Request(ChartProposalKind.Structure) with
        {
            Structure = [new ChartStructureChange(ChartStructureOp.Rename, ChartStructureKind.Phrase, At(16), "chorus", null, "bridge")]
        };
        Assert.False(r.Propose(request, null).Passed);

        var first = r.RenameVerse();
        var second = Held(r.Propose(request, first.Id));

        AssertStacksInOrder(r, first, second);
        Assert.Equal("bridge", r.F.Arrangement.EventPoints.Single(e => e.Position == At(16)).Phrase);
    }

    [Fact]
    public void AnchorsOnStructure_AcceptedInOrder_BothGoIn()
    {
        var r = new Rig();
        var first = r.RenameVerse();
        var second = Held(r.Propose(r.F.Anchors(16, 20, new ProposalAnchor(At(16), 3, 5)), first.Id));

        Assert.Equal(ChartProposalKind.Structure, first.Kind);
        Assert.Equal(ChartProposalKind.Anchors, second.Kind);
        AssertStacksInOrder(r, first, second);
        Assert.Contains(r.F.Level.Anchors, a => a.Position == At(16) && a.Fret == 3);
        Assert.Equal("chorus", r.F.Arrangement.EventPoints.Single(e => e.Position == At(16)).Phrase);
        Assert.Equal(2, r.History.GetUndoSteps().Count);
    }

    [Fact]
    public void RejectingAStructureBase_MakesTheStackedAnchorsStale_NamingIt()
    {
        var r = new Rig();
        var first = r.RenameVerse();
        var second = Held(r.Propose(r.F.Anchors(16, 20, new ProposalAnchor(At(16), 3, 5)), first.Id));

        Assert.True(r.Host.Reject(first.Id, "no", r.F.Project));

        var stale = r.Host.List().Single(p => p.Id == second.Id);
        Assert.Equal(ChartProposalStatus.Stale, stale.Status);
        Assert.Equal($"its base {first.Id} was rejected", stale.StaleReason);
    }

    [Fact]
    public void ProjectTones_CannotStack()
    {
        var r = new Rig();
        var first = r.RenameVerse();
        var tone = new ChartProposalRequest(Client, ChartProposalKind.ToneDelete, -1, "", 0)
        {
            Tone = new ToneProposalRequest("x") { Revision = 0 },
            BaseId = first.Id
        };

        Assert.Equal(Codes.BadBase, Assert.Single(r.Host.Propose(r.F.Project, tone).Rejections).Code);
    }

    [Fact]
    public void ABaseOfAnyKind_MustBeHeldAndTheSenders()
    {
        var r = new Rig();
        var first = r.RenameVerse();
        var request = r.F.Request(ChartProposalKind.ChordNames) with { Chords = [r.F.Chord(8) with { Name = "C5" }] };

        Assert.Equal(Codes.BadBase, Assert.Single(r.Propose(request, "p99-zzzz").Rejections).Code);
        var foreign = r.Host.Propose(r.F.Project, request with { Source = "someone else", BaseId = first.Id });
        Assert.Equal(Codes.BadBase, Assert.Single(foreign.Rejections).Code);
    }
}
