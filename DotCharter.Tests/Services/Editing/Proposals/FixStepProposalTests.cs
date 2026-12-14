using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Maintenance;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Export.Validation;
using DotCharter.Tests.Services.State.Linking;
using static DotCharter.Tests.Services.Editing.Proposals.ChartProposalFixture;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Tests.Services.Editing.Proposals;

/// <summary>
///     #1179: the editor's fixes and generators as chart steps: Fix chart, an export finding's Fix, Generate hand shapes,
///     Generate FHP and Generate levels. Each is held, changes nothing until Apply, applies as one undo step that one undo
///     takes back, and is refused when it cannot run or the project moved. The fixture's Lead is first made clean
///     (<see cref="CopyEditsStepProposalTests.MakeLeadClean" />) so a step is judged on what it adds.
/// </summary>
public sealed class FixStepProposalTests
{
    private sealed class Rig
    {
        public Rig()
        {
            CopyEditsStepProposalTests.MakeLeadClean(F);
            F.Project.Arrangements.Add(new Arrangement { Name = "Vocals", ArrangementType = ArrangementType.Vocal });
            var state = new ProjectState { ActiveProject = F.Project, ActiveArrangement = F.Arrangement, ActiveLevel = F.Level };
            History = new HistoryService(new FakeAppLogger(), new EditingScope(state));
        }

        public ChartProposalFixture F { get; } = new();
        public HistoryService History { get; }
        public static ChartArrangementTarget Lead => new(0, "Lead");
        public static ChartArrangementTarget Vocals => new(1, "Vocals");

        public ChartProposalVerdict Propose(params ChartOperationStep[] steps) =>
            F.Host.Propose(F.Project, new ChartProposalRequest(Client, ChartProposalKind.Operations, -1, "", F.Project.GetRevision()) { Operations = steps });

        /// <summary>Held, nothing written while it waits, applied as ONE undo step; undo restores, redo writes it again.</summary>
        public void HoldApplyUndo(Action<Arrangement> assertApplied, params ChartOperationStep[] steps)
        {
            var before = State();
            var proposal = AssertHeld(Propose(steps));
            Assert.Equal(before, State());

            Assert.Equal(ChartProposalApplyResult.Applied, F.Host.Apply(proposal.Id, F.Project, History));
            Assert.Single(History.GetUndoSteps());
            assertApplied(F.Project.Arrangements[0]);
            var applied = State();
            Assert.NotEqual(before, applied);

            History.Undo();
            Assert.Equal(before, State());
            History.Redo();
            Assert.Equal(applied, State());
        }

        /// <summary>Every level of Lead by value: notes, chords, anchors, hand shapes, templates, markers.</summary>
        public string State() => string.Join("#", F.Project.Arrangements[0].Levels.Select(l => string.Join("|",
            string.Join(";", l.Notes.Select(n => $"{n.Position.BeatId}:{n.StringIndex}:{n.Fret}")),
            string.Join(";", l.Chords.Select(c => $"{c.Position.BeatId}:{c.TemplateId}")),
            string.Join(";", l.Anchors.OrderBy(a => a.Position).Select(a => $"{a.Position.BeatId}:{a.Fret}:{a.Width}")),
            string.Join(";", l.HandShapes.Select(h => $"{h.Position.BeatId}-{h.EndPosition.BeatId}:{h.TemplateId}"))))) + "#" + F.Snapshot();
    }

    [Fact]
    public void GenerateHandShapes_CoversEveryChord_AsOneUndoStep()
    {
        var r = new Rig();
        r.F.Level.HandShapes.Clear();

        r.HoldApplyUndo(lead =>
            Assert.All(lead.Levels[0].Chords, c => Assert.Contains(lead.Levels[0].HandShapes, h => h.Position <= c.Position && c.Position < h.EndPosition)),
            new GenerateHandShapesStep(Rig.Lead));

        // Applied, every chord is covered: the same step again changes nothing.
        r.History.Redo();
        AssertRejected(r.Propose(new GenerateHandShapesStep(Rig.Lead)), Codes.NoChange, "already in a hand shape");
    }

    [Fact]
    public void GenerateFhp_ReplacesTheAnchors_AsOneUndoStep()
    {
        var r = new Rig();
        r.F.Level.Anchors.Clear();
        r.F.Level.Anchors.Add(new FretAnchor(At(0), 3, 4));

        r.HoldApplyUndo(lead => Assert.True(lead.Levels[0].Anchors.Count > 1), new GenerateFhpStep(Rig.Lead));
    }

    [Fact]
    public void GenerateLevels_MakesTheLevels_AndOneUndoPutsTheOneLevelBack()
    {
        var r = new Rig();
        var notes = r.F.Level.Notes.Count;

        // Hand shapes first in the same proposal: every chord then has one, so the easier levels add no D11.
        r.HoldApplyUndo(lead =>
        {
            Assert.Equal(3, lead.Levels.Count);
            Assert.Equal(notes, ChartLevels.Hardest(lead)!.Notes.Count);
        }, new GenerateHandShapesStep(Rig.Lead), new GenerateLevelsStep(Rig.Lead, 3));
        r.History.Undo();
        Assert.Single(r.F.Project.Arrangements[0].Levels);

        AssertRejected(r.Propose(new GenerateLevelsStep(Rig.Lead, 1)), Codes.Malformed, "2 to 20");
        AssertRejected(r.Propose(new GenerateLevelsStep(Rig.Lead, 21)), Codes.Malformed, "2 to 20");
    }

    [Fact]
    public void ExportFix_FillFhp_AddsAnchorsBeforeTheFirst_AndMovesNone()
    {
        var r = new Rig();
        r.F.Level.Anchors.RemoveAt(0);

        r.HoldApplyUndo(lead =>
        {
            Assert.Contains(lead.Levels[0].Anchors, a => a.Position == At(0));
            Assert.Contains(lead.Levels[0].Anchors, a => a.Position == At(16) && a.Fret == 3);
        }, new ExportFixStep(Rig.Lead, ExportFixKind.FillFhp));

        AssertRejected(r.Propose(new ExportFixStep(Rig.Lead, ExportFixKind.OpenToneDesigner)), Codes.Malformed, "autoFix");
    }

    [Fact]
    public void FixChart_Errors_RemovesADuplicateNote_AsOneUndoStep()
    {
        var r = new Rig();
        var note = r.F.Level.Notes[1];
        r.F.Level.Notes.Insert(2, new GuitarNote { Position = note.Position, StringIndex = note.StringIndex, Fret = note.Fret });
        var count = r.F.Level.Notes.Count;

        r.HoldApplyUndo(lead => Assert.Equal(count - 1, lead.Levels[0].Notes.Count), new FixChartStep(FixChartGroups.Errors, new AppConfig(), 0));

        AssertRejected(r.Propose(new FixChartStep(FixChartGroups.None, new AppConfig(), 0)), Codes.Malformed, "errors, polish or both");
    }

    [Fact]
    public void WrongTargets_AreRefused_AndNothingIsHeldOrWritten()
    {
        var r = new Rig();
        var before = r.State();

        AssertRejected(r.Propose(new GenerateFhpStep(new ChartArrangementTarget(0, "Bass"))), Codes.UnknownArrangement, "no arrangement 0");
        AssertRejected(r.Propose(new GenerateHandShapesStep(new ChartArrangementTarget(5, "Lead"))), Codes.UnknownArrangement, "no arrangement 5");
        AssertRejected(r.Propose(new GenerateLevelsStep(Rig.Vocals, 3)), Codes.StepFailed, "no notes");
        AssertRejected(r.Propose(new ExportFixStep(Rig.Vocals, ExportFixKind.AutoFix)), Codes.StepFailed, "no notes");

        Assert.Equal(before, r.State());
        Assert.DoesNotContain(r.F.Host.List(Client), p => p.Status == ChartProposalStatus.Held);
    }

    [Fact]
    public void AStaleProjectRevision_IsRefused_AndAHeldStepGoesStaleAtApply()
    {
        var r = new Rig();
        r.F.Level.HandShapes.Clear();
        r.F.Level.Anchors.RemoveAt(0);
        var step = new ExportFixStep(Rig.Lead, ExportFixKind.FillFhp);
        var stale = new ChartProposalRequest(Client, ChartProposalKind.Operations, -1, "", r.F.Project.GetRevision() + 1) { Operations = [step] };
        AssertRejected(r.F.Host.Propose(r.F.Project, stale), Codes.StaleRevision, "");
        var held = AssertHeld(r.Propose(step));
        var other = AssertHeld(r.Propose(new GenerateHandShapesStep(Rig.Lead)));
        var anchors = r.State();

        Assert.Equal(ChartProposalApplyResult.Applied, r.F.Host.Apply(other.Id, r.F.Project, r.History));
        var afterShapes = r.State();
        Assert.NotEqual(anchors, afterShapes);

        Assert.Equal(ChartProposalApplyResult.Stale, r.F.Host.Apply(held.Id, r.F.Project, r.History));
        Assert.Equal(afterShapes, r.State());
        Assert.Single(r.History.GetUndoSteps());
    }

    [Fact]
    public void Planning_IsDeterministic_TwoClonesPlanAndWriteTheSame()
    {
        var r = new Rig();
        r.F.Level.HandShapes.Clear();
        ChartOperationStep[] steps = [new GenerateHandShapesStep(Rig.Lead), new GenerateFhpStep(Rig.Lead), new GenerateLevelsStep(Rig.Lead, 3)];

        var results = Enumerable.Range(0, 2).Select(_ =>
        {
            var clone = ChartProjectCloner.Clone(r.F.Project);
            var plan = ChartOperationRegistry.Default.Plan(clone, steps, out var rejection);
            Assert.True(plan is not null, rejection?.Reason);
            plan!.Action.Execute();
            return (plan.Changes, string.Join("#", clone.Arrangements[0].Levels.Select(l =>
                $"{l.Notes.Count}:{l.Chords.Count}:{l.HandShapes.Count}:{string.Join(",", l.Anchors.Select(a => $"{a.Position.BeatId}@{a.Fret}"))}")));
        }).ToList();

        Assert.Equal(results[0], results[1]);
    }

    /// <summary>
    ///     A generator step keeps the menu's link policy (<see cref="LinkPolicy.ShareFirstChanged" />): Lead bars 1 and 4 and
    ///     Rhythm bars 4 and 7 are linked, the hand shapes are generated on Lead only, and every link survives with Rhythm's
    ///     placements given Lead's shapes, in the same undo step.
    /// </summary>
    [Fact]
    public void GeneratorSteps_KeepEveryLink_AndShareTheFirstChangedCopy()
    {
        var h = LinkHarness.WithRhythm();
        foreach (var arrangement in new[] { h.Lead, h.Rhythm }) LinkHarness.Hardest(arrangement).HandShapes.Clear();
        var group = h.Link((h.Lead, 1), (h.Lead, 4), (h.Rhythm, 4), (h.Rhythm, 7));
        var before = h.Snapshot();

        var plan = ChartOperationRegistry.Default.Plan(h.Project, [new GenerateHandShapesStep(new ChartArrangementTarget(0, h.Lead.Name))], out var rejection);
        Assert.True(plan is not null, rejection?.Reason);
        Assert.True(h.History.Do(plan!.Action));

        LinkHarness.AssertLinkedAndEqual(h, group, 4);
        Assert.Contains(LinkHarness.Hardest(h.Rhythm).HandShapes, s => s.Position == Core.Linking.LinkFixture.At(7, 2));
        Assert.DoesNotContain(LinkHarness.Hardest(h.Rhythm).HandShapes, s => s.Position == Core.Linking.LinkFixture.At(1, 2));

        h.History.Undo();
        Assert.Equal(before, h.Snapshot());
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
