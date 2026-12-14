using DotCharter.Services.Editing.Proposals;
using static DotCharter.Tests.Services.Editing.Proposals.ChartProposalFixture;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Tests.Services.Editing.Proposals;

/// <summary>
///     The smallest anchor set for a range. Five notes on one string with an anchor each get one or two anchors and no
///     new finding; the step is held, writes nothing while it waits, applies as one undo step and is refused once there
///     is nothing left to merge.
/// </summary>
public sealed class AnchorSuggesterTests
{
    private static readonly ChartArrangementTarget Lead = new(0, "Lead");

    [Fact]
    public void FiveNotesOnOneString_GetOneOrTwoAnchors_AndNoNewFinding()
    {
        var f = new ChartProposalFixture();
        PhraseAnchorFixtures.FiveNotesOnOneString(f);

        var suggestion = AnchorSuggester.Suggest(f.Arrangement, 0, f.Project.Beats, At(0), At(8));

        Assert.Null(suggestion.Reason);
        Assert.Equal(5, suggestion.Current.Count);
        Assert.InRange(suggestion.Suggested.Count, 1, 2);
        Assert.True(suggestion.SuggestedFindings <= suggestion.CurrentFindings);
    }

    [Fact]
    public void TheStep_IsHeld_WritesNothing_AppliesAsOneUndoStep_AndThenHasNothingLeftToDo()
    {
        var f = new ChartProposalFixture();
        PhraseAnchorFixtures.FiveNotesOnOneString(f);
        var before = f.Snapshot();

        var verdict = f.Host.Propose(f.Project, Operations(f, new SuggestAnchorsStep(new ChordStepSpan(Lead, null, At(0), At(8)))));
        Assert.True(verdict.IsHeld, string.Join("; ", verdict.Rejections.Select(x => $"{x.Code}: {x.Reason}")));
        var proposal = verdict.Proposal!;
        Assert.Equal(before, f.Snapshot());

        Assert.Equal(ChartProposalApplyResult.Applied, f.Host.Apply(proposal.Id, f.Project, f.History));
        Assert.InRange(f.Level.Anchors.Count, 1, 2);
        Assert.Single(f.History.GetUndoSteps());
        var again = f.Host.Propose(f.Project, Operations(f, new SuggestAnchorsStep(new ChordStepSpan(Lead, null, At(0), At(8)))));
        Assert.False(again.IsHeld);
        Assert.Equal(Codes.NoChange, again.Rejections.Single().Code);

        f.History.Undo();
        Assert.Equal(before, f.Snapshot());
    }

    [Fact]
    public void ARangeWithNoSound_IsRefused()
    {
        var f = new ChartProposalFixture();
        PhraseAnchorFixtures.FiveNotesOnOneString(f);

        var suggestion = AnchorSuggester.Suggest(f.Arrangement, 0, f.Project.Beats, At(20), At(28));

        Assert.Null(suggestion.Action);
        Assert.Equal(Codes.NoChange, suggestion.Code);
    }

    private static ChartProposalRequest Operations(ChartProposalFixture f, params ChartOperationStep[] steps) =>
        new(Client, ChartProposalKind.Operations, -1, "", f.Project.GetRevision()) { Operations = steps };
}
