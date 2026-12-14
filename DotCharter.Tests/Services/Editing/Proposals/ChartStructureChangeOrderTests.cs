using DotCharter.Services.Editing.Proposals;
using static DotCharter.Tests.Services.Editing.Proposals.ChartProposalFixture;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Tests.Services.Editing.Proposals;

/// <summary>
///     A structure proposal is checked as a whole: the order of its changes does not matter, so a section added before
///     the phrase it needs at the same new spot is held just like the other way round.
/// </summary>
public sealed class ChartStructureChangeOrderTests
{
    private static readonly ChartStructureChange AddSection =
        new(ChartStructureOp.Add, ChartStructureKind.Section, null, null, At(8), "chorus");

    private static readonly ChartStructureChange AddPhrase =
        new(ChartStructureOp.Add, ChartStructureKind.Phrase, null, null, At(8), "chorus");

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ASectionAndAPhraseAtOneNewSpot_AreHeldInEitherOrder_OnOneEventPoint(bool sectionFirst)
    {
        var f = new ChartProposalFixture();
        var verdict = f.Host.Propose(f.Project, f.Request(ChartProposalKind.Structure) with
        {
            Structure = sectionFirst ? [AddSection, AddPhrase] : [AddPhrase, AddSection]
        });

        Assert.True(verdict.IsHeld, string.Join("; ", verdict.Rejections.Select(r => $"{r.Code} at {r.At}: {r.Reason}")));
        Assert.Equal(ChartProposalApplyResult.Applied, f.Host.Apply(verdict.Proposal!.Id, f.Project, f.History));

        var point = Assert.Single(f.Arrangement.EventPoints, e => e.Position == At(8));
        Assert.Equal("chorus", point.Section);
        Assert.Equal("chorus", point.Phrase);
    }

    [Fact]
    public void ASectionLeftWithoutItsPhrase_IsStillRejected_AtThatSection()
    {
        var f = new ChartProposalFixture();
        var lonely = AddSection with { To = At(12) };
        var verdict = f.Host.Propose(f.Project, f.Request(ChartProposalKind.Structure) with
        {
            Structure = [AddPhrase, lonely]
        });

        Assert.False(verdict.IsHeld, "the proposal was held");
        // Each finding it adds is its own row at its own place; the section's own one is at the section.
        Assert.All(verdict.Rejections, r => Assert.Equal(Codes.Rules, r.Code));
        Assert.Contains(verdict.Rejections, r => r.At == At(12));
    }
}
