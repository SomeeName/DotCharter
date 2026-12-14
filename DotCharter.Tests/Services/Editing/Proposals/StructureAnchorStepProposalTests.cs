using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Proposals;
using static DotCharter.Tests.Services.Editing.Proposals.ChartProposalFixture;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Tests.Services.Editing.Proposals;

/// <summary>
///     #1362: the structure, anchor and tone-list steps. addPhrase, removePhrase, addSection and removeSection are one
///     structure proposal change each (same checks, same write, an added phrase brings its anchor); setAnchor, moveAnchor,
///     removeAnchor and setAnchorWidth edit one anchor at one position without quoting notes; setArrangementTones is the
///     arrangement tones proposal's edit. Each is held, applies as one undo step and has its own refusals; one proposal
///     can split a hand shape, add a phrase and its section and edit two anchors as ONE undo step. The Lead is made clean
///     and gets an extra anchor at beat 22 (fret 3, width 4) for the anchor steps to work on.
/// </summary>
public sealed class StructureAnchorStepProposalTests
{
    private static ChartArrangementTarget Lead => new(0, "Lead");

    private static readonly AppConfig Config = new();

    // A note on fret 7 at the beat: the hand on fret 3 needs width 5 for it, so widening is not an idle width (D125).
    private static void NeedsAWiderHand(Rig rig, int beat) => rig.F.Level.Notes.Single(n => n.Position == At(beat)).Fret = 7;

    private sealed class Rig
    {
        public Rig()
        {
            CopyEditsStepProposalTests.MakeLeadClean(F);
            F.Level.Anchors.Add(new FretAnchor(At(22), 3, 4));
            F.Project.ToneDefinitions.Add(new ToneDefinition { Key = "clean", Name = "Clean", Json = "{}" });
            F.Project.ToneDefinitions.Add(new ToneDefinition { Key = "crunch", Name = "Crunch", Json = "{}" });
            var state = new ProjectState { ActiveProject = F.Project, ActiveArrangement = F.Arrangement, ActiveLevel = F.Level };
            History = new HistoryService(new FakeAppLogger(), new EditingScope(state));
        }

        public ChartProposalFixture F { get; } = new();
        public HistoryService History { get; }

        /// <summary>The fixture's snapshot plus the hand shapes' ends and the arrangement's tone list.</summary>
        public string Snapshot() => F.Snapshot() + "|" +
                                    string.Join(";", F.Level.HandShapes.OrderBy(h => h.Position).Select(h => $"{h.Position.BeatId}-{h.EndPosition.BeatId}")) + "|" +
                                    $"{F.Arrangement.ToneBase}:{F.Arrangement.StartingTone}:{string.Join(",", F.Arrangement.ToneNames)}";

        public ChartProposalVerdict Propose(params ChartOperationStep[] steps) =>
            F.Host.Propose(F.Project, new ChartProposalRequest(Client, ChartProposalKind.Operations, -1, "", F.Project.GetRevision()) { Operations = steps });

        /// <summary>Held, nothing written while it waits, applied as ONE undo step; undo restores, redo writes it again.</summary>
        public void HoldApplyUndo(params ChartOperationStep[] steps)
        {
            var before = Snapshot();
            var verdict = Propose(steps);
            Assert.True(verdict.IsHeld, string.Join("; ", verdict.Rejections.Select(x => $"{x.Code}: {x.Reason}")));
            Assert.Equal(before, Snapshot());

            Assert.Equal(ChartProposalApplyResult.Applied, F.Host.Apply(verdict.Proposal!.Id, F.Project, History));
            Assert.Single(History.GetUndoSteps());
            var applied = Snapshot();
            Assert.NotEqual(before, applied);

            History.Undo();
            Assert.Equal(before, Snapshot());
            History.Redo();
            Assert.Equal(applied, Snapshot());
        }

        public string Refusal(params ChartOperationStep[] steps)
        {
            var verdict = Propose(steps);
            Assert.False(verdict.IsHeld);
            return verdict.Rejections[0].Code;
        }
    }

    [Fact]
    public void AddPhrase_WritesWhatAStructureProposalWrites_WithTheAnchorItNeeds()
    {
        var structure = new Rig();
        var request = new ChartProposalRequest(Client, ChartProposalKind.Structure, 0, "Lead", structure.F.Arrangement.GetRevision())
        {
            Structure = [new ChartStructureChange(ChartStructureOp.Add, ChartStructureKind.Phrase, null, null, At(24), "solo")]
        };
        var held = structure.F.Host.Propose(structure.F.Project, request);
        Assert.True(held.IsHeld, string.Join("; ", held.Rejections.Select(x => x.Reason)));
        Assert.Equal(ChartProposalApplyResult.Applied, structure.F.Host.Apply(held.Proposal!.Id, structure.F.Project, structure.History));

        var r = new Rig();
        r.HoldApplyUndo(new AddPhraseStep(Lead, At(24), "solo"));

        Assert.Equal(structure.Snapshot(), r.Snapshot());
        Assert.Contains(r.F.Arrangement.EventPoints, e => e.Position == At(24) && e.Phrase == "solo");
        Assert.Contains(r.F.Level.Anchors, a => a.Position == At(24));
    }

    [Fact]
    public void RemovePhrase_AddSection_AndRemoveSection_WriteTheirMarker()
    {
        var r = new Rig();
        r.F.Arrangement.EventPoints.Add(new EventPoint { Position = At(8), Phrase = "riff" });

        r.HoldApplyUndo(new RemovePhraseStep(Lead, At(8), "riff"));
        Assert.DoesNotContain(r.F.Arrangement.EventPoints, e => e.Position == At(8));

        var s = new Rig();
        s.F.Arrangement.EventPoints.Add(new EventPoint { Position = At(8), Section = "chorus", Phrase = "riff" });
        s.HoldApplyUndo(new AddSectionStep(Lead, At(16), "verse"), new RemoveSectionStep(Lead, At(8), "chorus"));
        Assert.Contains(s.F.Arrangement.EventPoints, e => e.Position == At(16) && e.Section == "verse" && e.Phrase == "verse");
        Assert.Contains(s.F.Arrangement.EventPoints, e => e.Position == At(8) && e.Section == "" && e.Phrase == "riff");
    }

    [Fact]
    public void RemovePhraseAndRemoveSection_TakeThePositionAlone()
    {
        var r = new Rig();
        r.F.Arrangement.EventPoints.Add(new EventPoint { Position = At(8), Section = "chorus", Phrase = "riff" });

        r.HoldApplyUndo(new RemoveSectionStep(Lead, At(8), ""), new RemovePhraseStep(Lead, At(8), ""));
        Assert.DoesNotContain(r.F.Arrangement.EventPoints, e => e.Position == At(8) && (e.Section is { Length: > 0 } || e.Phrase is { Length: > 0 }));

        var none = new Rig();
        Assert.Equal(Codes.UnknownMarker, none.Refusal(new RemoveSectionStep(Lead, At(20), "")));
    }

    [Fact]
    public void StructureSteps_AreRefused_AsAStructureProposalIs()
    {
        var r = new Rig();

        Assert.Equal(Codes.OffGrid, r.Refusal(new AddPhraseStep(Lead, new FractionalPosition(20, new Fraction(1, 2)), "solo")));
        Assert.Equal(Codes.PhraseName, r.Refusal(new AddPhraseStep(Lead, At(20), "badé!")));
        Assert.Equal(Codes.Conflict, r.Refusal(new AddPhraseStep(Lead, At(16), "solo")));
        Assert.Equal(Codes.UnknownMarker, r.Refusal(new RemovePhraseStep(Lead, At(16), "chorus")));
        Assert.Equal(Codes.OffGrid, r.Refusal(new AddSectionStep(Lead, At(18), "verse")));
        Assert.Equal(Codes.SectionName, r.Refusal(new AddSectionStep(Lead, At(20), "not a section")));
        Assert.Equal(Codes.UnknownMarker, r.Refusal(new RemoveSectionStep(Lead, At(16), "verse")));
        Assert.Equal(Codes.UnknownArrangement, r.Refusal(new AddSectionStep(new ChartArrangementTarget(0, "Bass"), At(20), "verse")));
    }

    [Fact]
    public void SetAnchor_AddsOneOrChangesTheOneThere_WithoutQuotingNotes()
    {
        var r = new Rig();
        r.HoldApplyUndo(new SetAnchorStep(Lead, null, At(20), 3, null));
        // A new anchor takes the width of the one in force before it, as the anchor tool does.
        Assert.Contains(r.F.Level.Anchors, a => a.Position == At(20) && a.Fret == 3 && a.Width == 4);

        var s = new Rig();
        NeedsAWiderHand(s, 23);
        s.HoldApplyUndo(new SetAnchorStep(Lead, null, At(22), 3, 5));
        Assert.Contains(s.F.Level.Anchors, a => a.Position == At(22) && a.Fret == 3 && a.Width == 5);
    }

    [Fact]
    public void SetAnchor_IsRefused_BelowTheCapo_OffTheNeck_OffTheMap_OrWhenNothingChanges()
    {
        var r = new Rig();

        Assert.Equal(Codes.AnchorBelowCapo, r.Refusal(new SetAnchorStep(Lead, null, At(21), 0, null)));
        Assert.Equal(Codes.AnchorRange, r.Refusal(new SetAnchorStep(Lead, null, At(21), 23, 4)));
        Assert.Equal(Codes.AnchorRange, r.Refusal(new SetAnchorStep(Lead, null, At(21), 3, 13)));
        Assert.Equal(Codes.NoChange, r.Refusal(new SetAnchorStep(Lead, null, At(22), 3, null)));
        Assert.Equal(Codes.OffGrid, r.Refusal(new SetAnchorStep(Lead, null, At(99), 3, null)));
        Assert.Equal(Codes.Malformed, r.Refusal(new SetAnchorStep(Lead, 5, At(21), 3, null)));
    }

    [Fact]
    public void MoveAnchor_MovesTheOneThere_KeepingFretAndWidth()
    {
        var r = new Rig();
        r.HoldApplyUndo(new MoveAnchorStep(Lead, null, At(22), At(21)));

        Assert.Contains(r.F.Level.Anchors, a => a.Position == At(21) && a.Fret == 3 && a.Width == 4);
        Assert.DoesNotContain(r.F.Level.Anchors, a => a.Position == At(22));
    }

    [Fact]
    public void MoveAnchor_IsRefused_WithoutAnAnchor_OntoAnother_OrInPlace()
    {
        var r = new Rig();

        Assert.Equal(Codes.AnchorPlacement, r.Refusal(new MoveAnchorStep(Lead, null, At(21), At(23))));
        Assert.Equal(Codes.AnchorPlacement, r.Refusal(new MoveAnchorStep(Lead, null, At(22), At(16))));
        Assert.Equal(Codes.NoChange, r.Refusal(new MoveAnchorStep(Lead, null, At(22), At(22))));
        Assert.Equal(Codes.OffGrid, r.Refusal(new MoveAnchorStep(Lead, null, At(22), At(99))));
    }

    [Fact]
    public void RemoveAnchor_RemovesTheOneThere_AndIsRefusedWithoutOne()
    {
        var r = new Rig();
        r.HoldApplyUndo(new RemoveAnchorStep(Lead, null, At(22)));
        Assert.DoesNotContain(r.F.Level.Anchors, a => a.Position == At(22));

        Assert.Equal(Codes.AnchorPlacement, new Rig().Refusal(new RemoveAnchorStep(Lead, null, At(21))));
    }

    [Fact]
    public void SetAnchorWidth_SetsTheWidth_AndIsRefusedOffTheNeck_WithoutAnAnchor_OrUnchanged()
    {
        var r = new Rig();
        NeedsAWiderHand(r, 23);
        r.HoldApplyUndo(new SetAnchorWidthStep(Lead, null, At(22), 5));
        Assert.Contains(r.F.Level.Anchors, a => a.Position == At(22) && a.Fret == 3 && a.Width == 5);

        var s = new Rig();
        Assert.Equal(Codes.AnchorRange, s.Refusal(new SetAnchorWidthStep(Lead, null, At(22), 0)));
        Assert.Equal(Codes.AnchorPlacement, s.Refusal(new SetAnchorWidthStep(Lead, null, At(21), 5)));
        Assert.Equal(Codes.NoChange, s.Refusal(new SetAnchorWidthStep(Lead, null, At(22), 4)));
    }

    [Fact]
    public void SetArrangementTones_TicksTheList_AsTheTonesProposalDoes()
    {
        var r = new Rig();
        r.HoldApplyUndo(new SetArrangementTonesStep(Lead, "clean", ["clean", "crunch"]));

        Assert.Equal(["clean", "crunch"], r.F.Arrangement.ToneNames);
        Assert.Equal("clean", r.F.Arrangement.StartingTone);
    }

    [Fact]
    public void SetArrangementTones_IsRefused_ForAnUnknownOrRepeatedTone_OrNothingToSet()
    {
        var r = new Rig();

        Assert.Equal(Codes.UnknownTone, r.Refusal(new SetArrangementTonesStep(Lead, null, ["clean", "nope"])));
        Assert.Equal(Codes.Duplicate, r.Refusal(new SetArrangementTonesStep(Lead, null, ["clean", "clean"])));
        Assert.Equal(Codes.Malformed, r.Refusal(new SetArrangementTonesStep(Lead, null, null)));
        Assert.Equal(Codes.UnknownArrangement, r.Refusal(new SetArrangementTonesStep(new ChartArrangementTarget(4, "Lead"), null, ["clean"])));
    }

    [Fact]
    public void AddPhrase_SplitsTheHandShapeHeldAcrossIt_WhenAsked()
    {
        var r = new Rig();

        r.HoldApplyUndo(new AddPhraseStep(Lead, At(10), "riff") { SplitHandShapes = Config });

        Assert.Contains(r.F.Level.HandShapes, h => h.Position == At(8) && h.EndPosition <= At(10));
        Assert.Contains(r.F.Level.HandShapes, h => h.Position == At(10));
    }

    [Fact]
    public void AStructureProposal_SplitsTheHandShapeHeldAcrossANewPhrase_WhenAsked_AndIsRefusedWithoutIt()
    {
        foreach (var split in new[] { false, true })
        {
            var r = new Rig();
            var change = new ChartStructureChange(ChartStructureOp.Add, ChartStructureKind.Phrase, null, null, At(10), "riff")
            {
                SplitHandShapes = split ? Config : null
            };
            var request = new ChartProposalRequest(Client, ChartProposalKind.Structure, 0, "Lead", r.F.Arrangement.GetRevision()) { Structure = [change] };
            var verdict = r.F.Host.Propose(r.F.Project, request);

            // A hand shape held across a phrase start is a finding (D18), so only the split proposal is held.
            Assert.Equal(split, verdict.IsHeld);
            if (!split)
            {
                Assert.Contains(verdict.Rejections, x => x.Reason.Contains("D18", StringComparison.Ordinal));
                continue;
            }

            Assert.Equal(ChartProposalApplyResult.Applied, r.F.Host.Apply(verdict.Proposal!.Id, r.F.Project, r.History));
            Assert.Contains(r.F.Level.HandShapes, h => h.Position == At(10));
            Assert.DoesNotContain(r.F.Level.HandShapes, h => h.Position == At(8) && h.EndPosition == At(13));
            Assert.Single(r.History.GetUndoSteps());
        }
    }

    [Fact]
    public void OneProposal_SplitsAHandShape_AddsAPhraseAndItsSection_AndEditsTwoAnchors_AsOneUndoStep()
    {
        var r = new Rig();
        NeedsAWiderHand(r, 20);

        r.HoldApplyUndo(
            new SplitHandShapeStep(Lead, null, At(8), At(10), Config),
            new AddPhraseStep(Lead, At(24), "solo"),
            new AddSectionStep(Lead, At(24), "solo"),
            new SetAnchorWidthStep(Lead, null, At(16), 5),
            new MoveAnchorStep(Lead, null, At(22), At(21)));

        Assert.Equal(2, r.F.Level.HandShapes.Count(h => h.Position >= At(8) && h.EndPosition <= At(13)));
        Assert.Contains(r.F.Arrangement.EventPoints, e => e.Position == At(24) && e.Phrase == "solo" && e.Section == "solo");
        Assert.Contains(r.F.Level.Anchors, a => a.Position == At(16) && a.Width == 5);
        Assert.Contains(r.F.Level.Anchors, a => a.Position == At(21));
    }
}
