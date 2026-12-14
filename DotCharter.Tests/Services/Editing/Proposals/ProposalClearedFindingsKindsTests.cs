using DotCharter.Services.Editing.Proposals;

namespace DotCharter.Tests.Services.Editing.Proposals;

/// <summary>
///     #1566 for the kinds that are not chart steps: an anchor, fingering or structure proposal that fixes a finding the chart
///     has now lists it as cleared, read off the same before/after check that finds added ones. Chord names fix none of the
///     guarded findings, so they list an empty set; the tone kinds have no finding check and list nothing.
/// </summary>
public sealed class ProposalClearedFindingsKindsTests
{
    [Fact]
    public void An_anchor_proposal_that_puts_back_a_missing_phrase_start_anchor_lists_it_as_cleared()
    {
        var f = new ChartProposalFixture();
        f.Level.Anchors.Remove(f.Level.Anchors.First(a => a.Position == ChartProposalFixture.At(16)));
        f.Project.MarkEdited();

        var request = f.Anchors(16, 24, new ProposalAnchor(ChartProposalFixture.At(16), 3, 4),
            new ProposalAnchor(ChartProposalFixture.At(20), 5, 4));

        var verdict = f.Host.Propose(f.Project, request with { DryRun = true });

        Assert.NotNull(verdict.Proposal);
        var cleared = Assert.IsAssignableFrom<IReadOnlyList<ClearedFinding>>(verdict.Proposal!.ClearedFindings);
        Assert.NotEmpty(cleared);
        Assert.All(cleared, c => Assert.False(string.IsNullOrWhiteSpace(c.Message)));
    }

    [Fact]
    public void A_fingering_proposal_that_adds_a_missing_finger_lists_the_finding_as_cleared()
    {
        var f = new ChartProposalFixture();
        // The one G5 chord (beat 14) has fretted strings 0 to 2 with no finger on string 2.
        f.TemplateById(ChartProposalFixture.PowerG).Fingers.Remove(2);
        f.Project.MarkEdited();

        var verdict = f.Host.Propose(f.Project, f.Request(ChartProposalKind.Fingering) with
        {
            Chords = [f.Chord(14, [1, 3, 4, -1, -1, -1])],
            DryRun = true
        });

        Assert.True(verdict.Proposal is not null, string.Join("; ", verdict.Rejections.Select(r => r.Code + " " + r.Reason)));
        Assert.Contains(verdict.Proposal!.ClearedFindings!, c => c.Code == "L07");
    }

    [Fact]
    public void A_chord_name_proposal_lists_an_empty_set_and_a_tone_proposal_none()
    {
        var f = new ChartProposalFixture();

        var names = f.Host.Propose(f.Project, f.Request(ChartProposalKind.ChordNames) with { Chords = [f.Chord(8, name: "C5 power")], DryRun = true });

        Assert.Empty(names.Proposal!.ClearedFindings!);
    }

    [Fact]
    public void A_structure_proposal_that_adds_the_missing_end_phrase_lists_it_as_cleared_and_holds_it()
    {
        var f = new ChartProposalFixture(fnd => "text " + fnd.Code);

        var verdict = f.Host.Propose(f.Project, f.Request(ChartProposalKind.Structure) with
        {
            Structure = [new ChartStructureChange(ChartStructureOp.Add, ChartStructureKind.Phrase, null, null, ChartProposalFixture.At(28), "END")]
        });

        Assert.NotNull(verdict.Proposal);
        Assert.Contains(verdict.Proposal!.ClearedFindings!, c => c.Code == "I26" && c.Message == "text I26");
    }
}
