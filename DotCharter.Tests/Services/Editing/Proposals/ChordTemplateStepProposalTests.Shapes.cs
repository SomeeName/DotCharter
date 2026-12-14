using DotCharter.Services.Editing.ChordShapes;
using DotCharter.Services.Editing.Proposals;
using static DotCharter.Tests.Services.Editing.Proposals.ChartProposalFixture;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Tests.Services.Editing.Proposals;

/// <summary>
///     #1288: the rest of the Chord shapes panel as chart steps. deleteChordTemplate is the panel's Delete (refused
///     while in use), splitChordTemplate its Split off selection over a range or listed positions, setChordTemplatePinned
///     a card's Pin grip, applySuggestedChordName and applyContainingShape the chord panel's two offers. Each is held,
///     applies as one undo step that one undo takes back, and is refused with its own code. After the rig, OpenEm
///     (template 2) is unused and PowerC is on the chords at beats 16, 18, 24 and 26.
/// </summary>
public sealed partial class ChordTemplateStepProposalTests
{
    [Fact]
    public void DeleteChordTemplate_DeletesAnUnusedTemplate_AndIsRefusedWhileOneIsInUse()
    {
        var r = new Rig();
        AssertRejected(r.Propose(new DeleteChordTemplateStep(Lead, PowerC)), Codes.TemplateInUse, "template 0");
        AssertRejected(r.Propose(new DeleteChordTemplateStep(Lead, 99)), Codes.UnknownTemplate, "99");

        r.HoldApplyUndo((arrangement, _) => Assert.Null(arrangement.FindChordTemplate(OpenEm)), new DeleteChordTemplateStep(Lead, OpenEm));
    }

    [Fact]
    public void SplitChordTemplate_GivesTheUsesInARange_ACopyOfTheirOwn()
    {
        var r = new Rig();

        r.HoldApplyUndo((arrangement, _) =>
        {
            var copy = arrangement.FindChordTemplate(r.F.ChordAt(16).TemplateId)!;
            Assert.NotEqual(PowerC, copy.Id);
            Assert.Equal(copy.Id, r.F.ChordAt(18).TemplateId);
            Assert.Equal(PowerC, r.F.ChordAt(24).TemplateId);
            Assert.Equal("C5", copy.Name);
            Assert.True(copy.HasFrets(r.F.TemplateById(PowerC).Frets));
        }, new SplitChordTemplateStep(Beats(16, 20), PowerC, null));
    }

    [Fact]
    public void SplitChordTemplate_ByListedPositions_TakesOnlyThoseUses()
    {
        var r = new Rig();

        r.HoldApplyUndo((_, _) =>
        {
            Assert.NotEqual(PowerC, r.F.ChordAt(16).TemplateId);
            Assert.Equal(r.F.ChordAt(16).TemplateId, r.F.ChordAt(26).TemplateId);
            Assert.Equal(PowerC, r.F.ChordAt(18).TemplateId);
            Assert.Equal(PowerC, r.F.ChordAt(24).TemplateId);
        }, new SplitChordTemplateStep(Beats(16, 26), PowerC, [At(16), At(26)]));
    }

    [Fact]
    public void SplitChordTemplate_IsRefusedForEveryUse_AndForNothing()
    {
        var r = new Rig();
        AssertRejected(r.Propose(new SplitChordTemplateStep(Beats(16, 28), PowerC, null)), Codes.EveryUse, "every use");
        AssertRejected(r.Propose(new SplitChordTemplateStep(Beats(0, 4), PowerC, null)), Codes.NoChange, "template 0");
        AssertRejected(r.Propose(new SplitChordTemplateStep(Beats(16, 20), 99, null)), Codes.UnknownTemplate, "99");
    }

    [Fact]
    public void SetChordTemplatePinned_PinsAndUnpins_AndRefusesAGhostGripOrNoChange()
    {
        var r = new Rig();
        AssertRejected(r.Propose(new SetChordTemplatePinnedStep(Lead, PowerC, false)), Codes.NoChange, "already unpinned");

        var pinned = r.Propose(new SetChordTemplatePinnedStep(Lead, PowerC, true));
        Assert.True(pinned.IsHeld);
        Assert.False(r.F.TemplateById(PowerC).Pinned);
        Assert.Equal(ChartProposalApplyResult.Applied, r.F.Host.Apply(pinned.Proposal!.Id, r.F.Project, r.History));
        Assert.Single(r.History.GetUndoSteps());
        Assert.True(r.F.TemplateById(PowerC).Pinned);

        var unpin = r.Propose(new SetChordTemplatePinnedStep(Lead, PowerC, false));
        Assert.True(unpin.IsHeld);
        Assert.Equal(ChartProposalApplyResult.Applied, r.F.Host.Apply(unpin.Proposal!.Id, r.F.Project, r.History));
        Assert.False(r.F.TemplateById(PowerC).Pinned);
        r.History.Undo();
        Assert.True(r.F.TemplateById(PowerC).Pinned);
        r.History.Undo();
        Assert.False(r.F.TemplateById(PowerC).Pinned);

        r.F.TemplateById(PowerG).GhostMask = 1;
        AssertRejected(r.Propose(new SetChordTemplatePinnedStep(Lead, PowerG, false)), Codes.GhostGrip, "ghost grip");
    }

    [Fact]
    public void ApplySuggestedChordName_NamesTheTemplateForEveryUse_WithTheFirstSuggestionOrTheNamedOne()
    {
        var r = new Rig();
        var offers = NewChordNames.Offers(r.F.Arrangement, r.F.TemplateById(Copy).Frets,
            ChordNamingOptions.For(ChordNamingStyle.Eof, r.F.Arrangement, r.F.Project.Chart)).ToList();
        Assert.NotEmpty(offers);
        AssertRejected(r.Propose(new ApplySuggestedChordNameStep(Lead, Copy, "Not a name", ChordNamingStyle.Eof)), Codes.NotOffered, "Not a name");

        r.HoldApplyUndo((_, _) =>
        {
            Assert.All(new[] { 8, 10, 12 }, beat => Assert.Equal(offers[^1], r.NameOf(beat)));
            Assert.Equal(offers[^1], r.F.TemplateById(Copy).Name);
        }, new ApplySuggestedChordNameStep(Lead, Copy, offers[^1], ChordNamingStyle.Eof));
    }

    [Fact]
    public void ApplySuggestedChordName_LeftOut_TakesTheFirst_AndIsRefusedWhenAlreadySoOrNoneIsOffered()
    {
        var r = new Rig();
        var first = NewChordNames.Offers(r.F.Arrangement, r.F.TemplateById(Copy).Frets,
            ChordNamingOptions.For(ChordNamingStyle.Eof, r.F.Arrangement, r.F.Project.Chart)).First();
        r.HoldApplyUndo((_, _) => Assert.Equal(first, r.NameOf(8)), new ApplySuggestedChordNameStep(Lead, Copy, null, ChordNamingStyle.Eof));

        r.F.TemplateById(OpenEm).Frets.Clear();
        AssertRejected(r.Propose(new ApplySuggestedChordNameStep(Lead, OpenEm, null, ChordNamingStyle.Eof)), Codes.NoSuggestion, "no name");
        r.F.TemplateById(PowerG).Name = NewChordNames.Offers(r.F.Arrangement, r.F.TemplateById(PowerG).Frets,
            ChordNamingOptions.For(ChordNamingStyle.Eof, r.F.Arrangement, r.F.Project.Chart)).First();
        AssertRejected(r.Propose(new ApplySuggestedChordNameStep(Lead, PowerG, null, ChordNamingStyle.Eof)), Codes.NoChange, "already named");
    }

    [Fact]
    public void ApplyContainingShape_MovesTheChordsAndTheirBar_OntoTheShapeThatContainsTheirs()
    {
        var r = new Rig();
        MakeCopyTwoStrings(r);

        r.HoldApplyUndo((arrangement, level) =>
        {
            Assert.All(new[] { 8, 10, 12 }, beat => Assert.Equal(PowerC, r.F.ChordAt(beat).TemplateId));
            Assert.All(new[] { 8, 10, 12 }, beat => Assert.Equal(3, r.F.ChordAt(beat).ChordNotes.Count));
            Assert.Equal(PowerC, level.HandShapes.Single(h => h.Position == At(8)).TemplateId);
        }, new ApplyContainingShapeStep(Beats(8, 14), Copy, PowerC));
    }

    [Fact]
    public void ApplyContainingShape_IsRefusedForAShapeThatDoesNotContainIt_OrNothingThere()
    {
        var r = new Rig();
        MakeCopyTwoStrings(r);
        AssertRejected(r.Propose(new ApplyContainingShapeStep(Beats(8, 14), Copy, PowerG)), Codes.NotOffered, "template 1");
        AssertRejected(r.Propose(new ApplyContainingShapeStep(Beats(0, 4), Copy, PowerC)), Codes.NoChange, "template 7");
        AssertRejected(r.Propose(new ApplyContainingShapeStep(Beats(8, 14), Copy, 99)), Codes.UnknownTemplate, "99");
    }

    [Fact]
    public void TheShapeSteps_AreOnTheAllowList()
    {
        Assert.Contains(typeof(DeleteChordTemplateStep), ChartOperationRegistry.Default.StepTypes);
        Assert.Contains(typeof(SplitChordTemplateStep), ChartOperationRegistry.Default.StepTypes);
        Assert.Contains(typeof(SetChordTemplatePinnedStep), ChartOperationRegistry.Default.StepTypes);
        Assert.Contains(typeof(ApplySuggestedChordNameStep), ChartOperationRegistry.Default.StepTypes);
        Assert.Contains(typeof(ApplyContainingShapeStep), ChartOperationRegistry.Default.StepTypes);
    }

    // The copy (template 7) becomes the two lower strings of C5, as a bar generated over part of the grip is.
    private static void MakeCopyTwoStrings(Rig r)
    {
        var copy = r.F.TemplateById(Copy);
        copy.Frets.Remove(3);
        copy.Fingers.Remove(3);
        foreach (var beat in new[] { 8, 10, 12 })
        {
            var chord = r.F.ChordAt(beat);
            chord.ChordNotes.Remove(chord.ChordNotes.Single(n => n.StringIndex == 3));
        }
    }
}
