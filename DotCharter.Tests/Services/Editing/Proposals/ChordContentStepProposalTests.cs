using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Proposals;
using static DotCharter.Tests.Services.Editing.Proposals.ChartProposalFixture;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Tests.Services.Editing.Proposals;

/// <summary>
///     #1258: the chord content steps: set the frets of a chord, repeat the previous chord, add and edit a chord template.
///     Each is held, changes nothing until Apply, applies as one undo step that one undo takes back, and is refused with its
///     own code when it cannot run. The fixture's Lead is made clean first so a step is judged on what it adds.
/// </summary>
public sealed class ChordContentStepProposalTests
{
    private static readonly int[] UpAString = [-1, -1, 3, 5, 5, -1];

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

        /// <summary>Held, nothing written while it waits, applied as ONE undo step; undo restores, redo writes it again.</summary>
        public void HoldApplyUndo(Action<Arrangement, ChartLevel> assertApplied, params ChartOperationStep[] steps)
        {
            var before = State();
            var proposal = AssertHeld(Propose(steps));
            Assert.Equal(before, State());

            Assert.Equal(ChartProposalApplyResult.Applied, F.Host.Apply(proposal.Id, F.Project, History));
            Assert.Single(History.GetUndoSteps());
            assertApplied(F.Arrangement, F.Level);
            var applied = State();
            Assert.NotEqual(before, applied);

            History.Undo();
            Assert.Equal(before, State());
            History.Redo();
            Assert.Equal(applied, State());
        }

        /// <summary>Notes, chords with their notes, hand shapes and the templates by value.</summary>
        public string State() => string.Join("|",
            string.Join(";", F.Level.Notes.OrderBy(n => n.Position).ThenBy(n => n.StringIndex).Select(n => $"{n.Position.BeatId}:{n.StringIndex}:{n.Fret}")),
            string.Join(";", F.Level.Chords.Select(c => $"{c.Position.BeatId}:{c.TemplateId}:{string.Join(",", c.ChordNotes.Select(n => $"{n.StringIndex}/{n.Fret}"))}")),
            string.Join(";", F.Level.HandShapes.Select(h => $"{h.Position.BeatId}-{h.EndPosition.BeatId}:{h.TemplateId}")),
            string.Join(";", F.Arrangement.ChordTemplates.Select(t =>
                $"{t.Id}:{t.Name}:{t.IsArpeggio}:{string.Join(",", t.Frets.OrderBy(kv => kv.Key))}:{string.Join(",", t.Fingers.OrderBy(kv => kv.Key))}")));
    }

    [Fact]
    public void SetChordFrets_ReshapesAChord_AsOneUndoStep()
    {
        var r = new Rig();

        r.HoldApplyUndo((arrangement, level) =>
        {
            var chord = level.Chords.Single(c => c.Position == At(18));
            Assert.Equal([(2, 3), (3, 5), (4, 5)], chord.ChordNotes.OrderBy(n => n.StringIndex).Select(n => (n.StringIndex, n.Fret)));
            Assert.True(arrangement.ChordTemplates.Single(t => t.Id == chord.TemplateId).HasFrets(new Dictionary<int, int> { [2] = 3, [3] = 5, [4] = 5 }));
        }, new SetChordFretsStep(Rig.Lead, null, At(18), UpAString));
    }

    [Fact]
    public void SetChordFrets_PromotesTheNoteThere_IntoAChord_AsOneUndoStep()
    {
        var r = new Rig();
        // Room after the chord, so its new hand shape leaves the gap the rules ask for (D15).
        r.F.Level.Notes.Remove(r.F.Level.Notes.Single(n => n.Position == At(21)));

        r.HoldApplyUndo((_, level) =>
        {
            Assert.DoesNotContain(level.Notes, n => n.Position == At(20));
            Assert.Equal([3, 4], level.Chords.Single(c => c.Position == At(20)).ChordNotes.Select(n => n.StringIndex).Order());
        }, new SetChordFretsStep(Rig.Lead, null, At(20), [-1, -1, -1, 3, 5, -1]), new GenerateHandShapesStep(Rig.Lead));
    }

    [Fact]
    public void SetChordFrets_IsRefusedForABadShape_AndNothingIsHeld()
    {
        var r = new Rig();
        var before = r.State();

        AssertRejected(r.Propose(new SetChordFretsStep(Rig.Lead, null, At(18), [-1, 5, 7])), Codes.Malformed, "one entry per string");
        AssertRejected(r.Propose(new SetChordFretsStep(Rig.Lead, null, At(18), [-1, 5, -1, -1, -1, -1])), Codes.Malformed, "two strings or more");
        AssertRejected(r.Propose(new SetChordFretsStep(Rig.Lead, null, At(18), [-1, 5, 30, -1, -1, -1])), Codes.Malformed, "0 to 24");
        AssertRejected(r.Propose(new SetChordFretsStep(new ChartArrangementTarget(0, "Bass"), null, At(18), UpAString)), Codes.UnknownArrangement, "no arrangement");
        AssertRejected(r.Propose(new SetChordFretsStep(Rig.Lead, 3, At(18), UpAString)), Codes.Malformed, "no level 3");
        // The chord there already has this shape.
        AssertRejected(r.Propose(new SetChordFretsStep(Rig.Lead, null, At(18), [-1, 3, 5, 5, -1, -1])), Codes.NoChange, "already has that shape");

        Assert.Equal(before, r.State());
    }

    [Fact]
    public void RepeatPreviousChord_PlacesTheEarlierChordAtThePosition_AsOneUndoStep()
    {
        var r = new Rig();
        r.F.Level.Notes.Remove(r.F.Level.Notes.Single(n => n.Position == At(21)));

        r.HoldApplyUndo((_, level) =>
        {
            Assert.DoesNotContain(level.Notes, n => n.Position == At(20));
            var repeated = level.Chords.Single(c => c.Position == At(20));
            Assert.Equal(level.Chords.Single(c => c.Position == At(18)).TemplateId, repeated.TemplateId);
        }, new RepeatPreviousChordStep(Rig.Lead, null, At(20)), new GenerateHandShapesStep(Rig.Lead));
    }

    [Fact]
    public void RepeatPreviousChord_IsRefusedWithNoChordBefore()
    {
        var r = new Rig();

        AssertRejected(r.Propose(new RepeatPreviousChordStep(Rig.Lead, null, At(2))), Codes.StepFailed, "no chord before");
        AssertRejected(r.Propose(new RepeatPreviousChordStep(new ChartArrangementTarget(0, "Bass"), null, At(20))), Codes.UnknownArrangement, "no arrangement");
    }

    [Fact]
    public void AddChordTemplate_AddsOneTemplate_AsOneUndoStep()
    {
        var r = new Rig();

        r.HoldApplyUndo((arrangement, _) =>
        {
            var added = arrangement.ChordTemplates.Single(t => t.Name == "Hand grip");
            Assert.True(added.IsArpeggio);
            Assert.Equal([(3, 1), (4, 3)], added.Fingers.OrderBy(f => f.Key).Select(f => (f.Key, f.Value)));
            Assert.Equal([(3, 5), (4, 7)], added.Frets.OrderBy(f => f.Key).Select(f => (f.Key, f.Value)));
            Assert.Equal(arrangement.ChordTemplates.Count - 1, arrangement.ChordTemplates.Count(t => t.Id != added.Id));
        }, new AddChordTemplateStep(Rig.Lead, "Hand grip", [-1, -1, -1, 5, 7, -1], [-1, -1, -1, 1, 3, -1], AsArpeggio: true));
    }

    [Fact]
    public void AddChordTemplate_WithNoFingersOrName_TakesTheEditorsSuggestion()
    {
        var r = new Rig();

        r.HoldApplyUndo((arrangement, _) =>
        {
            var added = arrangement.ChordTemplates.Single(t => t.Frets.Count == 2 && t.Frets.GetValueOrDefault(4) == 9);
            Assert.NotEmpty(added.Fingers);
        }, new AddChordTemplateStep(Rig.Lead, null, [-1, -1, -1, 7, 9, -1], null, AsArpeggio: false));
    }

    [Fact]
    public void AddChordTemplate_IsRefusedForABadGripOrADuplicate()
    {
        var r = new Rig();
        var before = r.State();

        AssertRejected(r.Propose(new AddChordTemplateStep(Rig.Lead, "x", [-1, 3, 5], null, false)), Codes.Malformed, "one entry per string");
        AssertRejected(r.Propose(new AddChordTemplateStep(Rig.Lead, "x", [-1, -1, -1, 5, 7, -1], [1, -1, -1, 1, 3, -1], false)), Codes.Malformed, "finger but no fret");
        AssertRejected(r.Propose(new AddChordTemplateStep(Rig.Lead, "x", [-1, -1, -1, 5, 7, -1], [-1, -1, -1, 9, 3, -1], false)), Codes.Malformed, "0 to 4");
        AssertRejected(r.Propose(new AddChordTemplateStep(Rig.Lead, "x", [-1, 3, 5, 5, -1, -1], null, false)), Codes.NoChange, "already has these frets");
        AssertRejected(r.Propose(new AddChordTemplateStep(new ChartArrangementTarget(0, "Bass"), "x", UpAString, null, false)), Codes.UnknownArrangement, "no arrangement");

        Assert.Equal(before, r.State());
    }

    [Fact]
    public void EditChordTemplate_RenamesTheTemplate_ForEveryUse_AsOneUndoStep()
    {
        var r = new Rig();

        r.HoldApplyUndo((arrangement, level) => Assert.Equal("Ab5", arrangement.ChordTemplates.Single(t => t.Id == PowerC).Name),
            new EditChordTemplateStep(Rig.Lead, PowerC, "Ab5", null, null, null));
    }

    [Fact]
    public void EditChordTemplate_ChangesTheFrets_AndEveryChordOnItFollows()
    {
        var r = new Rig();

        r.HoldApplyUndo((arrangement, level) =>
        {
            Assert.Equal([2, 3, 4], arrangement.ChordTemplates.Single(t => t.Id == PowerC).Frets.Keys.Order());
            Assert.All(level.Chords.Where(c => c.TemplateId == PowerC), c => Assert.Equal([2, 3, 4], c.ChordNotes.Select(n => n.StringIndex).Order()));
            Assert.Contains(level.Chords, c => c.TemplateId == PowerC);
        }, new EditChordTemplateStep(Rig.Lead, PowerC, null, UpAString, null, null));
    }

    [Fact]
    public void EditChordTemplate_SetsTheArpeggioFlag_AndTheFingers()
    {
        var r = new Rig();
        // A template no chord uses, so the edit is judged on its own.
        r.F.Arrangement.ChordTemplates.Add(new ChordTemplate { Id = 7, Name = "Spare", Frets = new() { [3] = 5, [4] = 7 }, Fingers = new() { [3] = 1, [4] = 3 } });

        r.HoldApplyUndo((arrangement, _) =>
        {
            var template = arrangement.ChordTemplates.Single(t => t.Id == 7);
            Assert.True(template.IsArpeggio);
            Assert.Equal([(3, 2), (4, 4)], template.Fingers.OrderBy(f => f.Key).Select(f => (f.Key, f.Value)));
        }, new EditChordTemplateStep(Rig.Lead, 7, null, null, [-1, -1, -1, 2, 4, -1], true));
    }

    [Fact]
    public void EditChordTemplate_IsRefusedWhenItCannotRun()
    {
        var r = new Rig();
        var before = r.State();

        AssertRejected(r.Propose(new EditChordTemplateStep(Rig.Lead, 99, "x", null, null, null)), Codes.StepFailed, "no chord template 99");
        AssertRejected(r.Propose(new EditChordTemplateStep(Rig.Lead, PowerC, null, null, null, null)), Codes.Malformed, "changes nothing");
        AssertRejected(r.Propose(new EditChordTemplateStep(Rig.Lead, PowerC, "C5", null, null, null)), Codes.NoChange, "already is that");
        AssertRejected(r.Propose(new EditChordTemplateStep(Rig.Lead, PowerC, null, [-1, 3], null, null)), Codes.Malformed, "one entry per string");
        AssertRejected(r.Propose(new EditChordTemplateStep(Rig.Lead, PowerC, null, null, [1, -1, 3, 4, -1, -1], null)), Codes.Malformed, "finger but no fret");
        AssertRejected(r.Propose(new EditChordTemplateStep(new ChartArrangementTarget(0, "Bass"), PowerC, "x", null, null, null)), Codes.UnknownArrangement, "no arrangement");

        Assert.Equal(before, r.State());
    }

    [Fact]
    public void EveryChordContentStep_IsOnTheAllowList_AndWithoutItsPlannerIsRefused()
    {
        var steps = new ChartOperationStep[]
        {
            new SetChordFretsStep(Rig.Lead, null, At(18), UpAString), new RepeatPreviousChordStep(Rig.Lead, null, At(20)),
            new AddChordTemplateStep(Rig.Lead, "n", [-1, -1, -1, 5, 7, -1], null, false), new EditChordTemplateStep(Rig.Lead, PowerC, "n", null, null, null)
        };
        var without = new ChartOperationRegistry([]);

        Assert.All(steps, step =>
        {
            Assert.Contains(step.GetType(), ChartOperationRegistry.Default.StepTypes);
            var rejection = Assert.IsType<ChartProposalRejection>(PlanRejection(without, step));
            Assert.Equal(Codes.UnknownStep, rejection.Code);
        });
    }

    private static ChartProposalRejection? PlanRejection(ChartOperationRegistry registry, ChartOperationStep step)
    {
        var f = new ChartProposalFixture();
        registry.Plan(f.Project, [step], out var rejection);
        return rejection;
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
