using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Proposals;
using static DotCharter.Tests.Services.Editing.Proposals.ChartProposalFixture;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Tests.Services.Editing.Proposals;

/// <summary>
///     #1256: a hand shape's start and end, split, merge and remove, and a grip from held notes, as chart steps. Each is held,
///     changes nothing until Apply, applies as one undo step that one undo takes back, and is refused with a reason when it
///     cannot run. Resize and merge go through the same <c>HandShapeResize</c> the timeline wheel uses; split and the grip
///     through the editor's own planners and the highway's drag-and-drop commit.
/// </summary>
public sealed class HandShapeStepProposalTests
{
    private static readonly AppConfig Config = new();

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
        public static ChartArrangementTarget Lead => new(0, "Lead");

        public ChartProposalVerdict Propose(params ChartOperationStep[] steps) =>
            F.Host.Propose(F.Project, new ChartProposalRequest(Client, ChartProposalKind.Operations, -1, "", F.Project.GetRevision()) { Operations = steps });

        /// <summary>The bars and the templates by value.</summary>
        public string State() => string.Join("|",
            string.Join(";", F.Level.HandShapes.OrderBy(h => h.Position).Select(h => $"{h.Position.BeatId}-{h.EndPosition.BeatId}:{h.TemplateId}")),
            string.Join(";", F.Arrangement.ChordTemplates.Select(t => t.Id)));

        /// <summary>Held, nothing written while it waits, applied as ONE undo step; undo restores, redo writes it again.</summary>
        public void HoldApplyUndo(string expectedBars, params ChartOperationStep[] steps)
        {
            var before = State();
            var proposal = AssertHeld(Propose(steps));
            Assert.Equal(before, State());

            Assert.Equal(ChartProposalApplyResult.Applied, F.Host.Apply(proposal.Id, F.Project, History));
            Assert.Single(History.GetUndoSteps());
            Assert.Equal(expectedBars, State().Split('|')[0]);

            var applied = State();
            History.Undo();
            Assert.Equal(before, State());
            History.Redo();
            Assert.Equal(applied, State());
            History.Undo();
            History.Clear();
        }

        /// <summary>A second bar over the chords at 16 and 18, on the power-chord grip.</summary>
        public void AddSecondBar() => F.Level.HandShapes.Add(new HandShape { Position = At(16), EndPosition = At(19), TemplateId = PowerC });
    }

    [Fact]
    public void SetSpan_ExtendsTheEnd_AsOneUndoStep()
    {
        var r = new Rig();

        r.HoldApplyUndo("8-14:0", new SetHandShapeSpanStep(Rig.Lead, null, At(8), null, At(14), Config));
    }

    [Fact]
    public void SetSpan_MovesTheStart()
    {
        var r = new Rig();

        r.HoldApplyUndo("7-13:0", new SetHandShapeSpanStep(Rig.Lead, 0, At(8), new FractionalPosition(7, new Fraction(1, 2)), null, Config));
    }

    [Fact]
    public void SetSpan_IsRefused_ForNoBar_NoSpan_AnEmptyBar_OffTheMap_AnOverlap_NoChange_AndAnUnknownArrangementOrLevel()
    {
        var r = new Rig();
        r.AddSecondBar();
        var before = r.State();

        AssertRejected(r.Propose(new SetHandShapeSpanStep(Rig.Lead, null, At(9), null, At(15), Config)), Codes.UnknownHandShape, "no hand shape");
        AssertRejected(r.Propose(new SetHandShapeSpanStep(Rig.Lead, null, At(8), null, null, Config)), Codes.NoChange, "neither");
        AssertRejected(r.Propose(new SetHandShapeSpanStep(Rig.Lead, null, At(8), null, At(8), Config)), Codes.Malformed, "ends after");
        AssertRejected(r.Propose(new SetHandShapeSpanStep(Rig.Lead, null, At(8), At(14), null, Config)), Codes.Malformed, "ends after");
        AssertRejected(r.Propose(new SetHandShapeSpanStep(Rig.Lead, null, At(8), null, At(99), Config)), Codes.OffGrid, "beat map");
        AssertRejected(r.Propose(new SetHandShapeSpanStep(Rig.Lead, null, At(8), null, At(17), Config)), Codes.Conflict, "overlap");
        AssertRejected(r.Propose(new SetHandShapeSpanStep(Rig.Lead, null, At(8), At(8), At(13), Config)), Codes.NoChange, "already");
        AssertRejected(r.Propose(new SetHandShapeSpanStep(new ChartArrangementTarget(0, "Rhythm"), null, At(8), null, At(15), Config)), Codes.UnknownArrangement, "no arrangement");
        AssertRejected(r.Propose(new SetHandShapeSpanStep(Rig.Lead, 5, At(8), null, At(15), Config)), Codes.Malformed, "no level");
        Assert.Equal(before, r.State());
    }

    [Fact]
    public void Split_CutsTheBarInTwo_AsOneUndoStep_AndRefusesABeatNotStrictlyInside()
    {
        var r = new Rig();
        var proposal = AssertHeld(r.Propose(new SplitHandShapeStep(Rig.Lead, null, At(8), At(10), Config)));
        Assert.Equal(ChartProposalApplyResult.Applied, r.F.Host.Apply(proposal.Id, r.F.Project, r.History));
        Assert.Single(r.History.GetUndoSteps());

        var bars = r.F.Level.HandShapes.OrderBy(h => h.Position).ToList();
        Assert.Equal(2, bars.Count);
        Assert.Equal(At(8), bars[0].Position);
        Assert.True(bars[0].EndPosition <= At(10));
        Assert.True(bars[1].Position >= At(10) && bars[1].Position < At(11));
        Assert.Equal(At(13), bars[1].EndPosition);
        r.History.Undo();
        Assert.Equal("8-13:0|0;1;2", r.State());

        AssertRejected(r.Propose(new SplitHandShapeStep(Rig.Lead, null, At(8), At(8), Config)), Codes.Malformed, "strictly inside");
        AssertRejected(r.Propose(new SplitHandShapeStep(Rig.Lead, null, At(8), At(13), Config)), Codes.Malformed, "strictly inside");
        AssertRejected(r.Propose(new SplitHandShapeStep(Rig.Lead, null, At(9), At(10), Config)), Codes.UnknownHandShape, "no hand shape");
    }

    [Fact]
    public void Merge_JoinsTheBarWithTheNextOne_AsOneUndoStep()
    {
        var r = new Rig();
        r.F.Level.Chords.Remove(r.F.ChordAt(14));
        r.F.Level.HandShapes.Add(new HandShape { Position = At(14), EndPosition = At(15), TemplateId = PowerC });

        r.HoldApplyUndo("8-15:0", new MergeHandShapesStep(Rig.Lead, null, At(8), Config));
        AssertRejected(r.Propose(new MergeHandShapesStep(Rig.Lead, null, At(14), Config)), Codes.UnknownHandShape, "no hand shape after");
        AssertRejected(r.Propose(new MergeHandShapesStep(Rig.Lead, null, At(9), Config)), Codes.UnknownHandShape, "no hand shape starting");
    }

    [Fact]
    public void Remove_TakesTheBarOut_AsOneUndoStep_AndRefusesAnUnknownBar()
    {
        var r = new Rig();
        r.AddSecondBar();
        r.F.Level.Chords.Remove(r.F.ChordAt(16));
        r.F.Level.Chords.Remove(r.F.ChordAt(18));

        r.HoldApplyUndo("8-13:0", new RemoveHandShapeStep(Rig.Lead, null, At(16)));
        AssertRejected(r.Propose(new RemoveHandShapeStep(Rig.Lead, null, At(17))), Codes.UnknownHandShape, "no hand shape");
        AssertRejected(r.Propose(new RemoveHandShapeStep(new ChartArrangementTarget(0, "Rhythm"), null, At(16))), Codes.UnknownArrangement, "no arrangement");
    }

    [Fact]
    public void Remove_OfABarThatLeavesAChordWithoutOne_IsRefusedByTheFindingCheck()
    {
        var r = new Rig();

        var verdict = r.Propose(new RemoveHandShapeStep(Rig.Lead, null, At(8)));

        Assert.False(verdict.IsHeld);
        Assert.Equal("8-13:0|0;1;2", r.State());
    }

    [Fact]
    public void GenerateGrip_MakesAHandShapeAndItsTemplateFromTheNotes_AsOneUndoStep()
    {
        var r = new Rig();
        foreach (var (beat, @string, fret) in new[] { (28, 1, 3), (29, 2, 5), (30, 3, 5), (31, 2, 5) })
            r.F.Level.Notes.Add(new GuitarNote { Position = At(beat), StringIndex = @string, Fret = fret });
        var before = r.State();
        var proposal = AssertHeld(r.Propose(new GenerateGripStep(new ChordStepSpan(Rig.Lead, null, At(28), At(32)), Config)));
        Assert.Equal(before, r.State());

        Assert.Equal(ChartProposalApplyResult.Applied, r.F.Host.Apply(proposal.Id, r.F.Project, r.History));
        Assert.Single(r.History.GetUndoSteps());
        var added = r.F.Level.HandShapes.Single(h => h.Position >= At(28));
        Assert.Equal(At(32), added.EndPosition);
        Assert.NotNull(r.F.Arrangement.FindChordTemplate(added.TemplateId));

        r.History.Undo();
        Assert.Equal(before, r.State());
    }

    [Fact]
    public void GenerateGrip_IsRefused_ForABackwardsRange_NoSounds_AndAnUnknownArrangement()
    {
        var r = new Rig();

        AssertRejected(r.Propose(new GenerateGripStep(new ChordStepSpan(Rig.Lead, null, At(24), At(20)), Config)), Codes.Malformed, "ends before");
        AssertRejected(r.Propose(new GenerateGripStep(new ChordStepSpan(Rig.Lead, null, At(30), At(32)), Config)), Codes.NoChange, "no note or chord");
        AssertRejected(r.Propose(new GenerateGripStep(new ChordStepSpan(new ChartArrangementTarget(0, "Rhythm"), null, At(20), At(24)), Config)),
            Codes.UnknownArrangement, "no arrangement");
    }

    [Fact]
    public void EveryStepIsOnTheRegistry()
    {
        Type[] steps =
            [typeof(SetHandShapeSpanStep), typeof(SplitHandShapeStep), typeof(MergeHandShapesStep), typeof(RemoveHandShapeStep), typeof(GenerateGripStep)];

        Assert.All(steps, t => Assert.Contains(t, ChartOperationRegistry.Default.StepTypes));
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
