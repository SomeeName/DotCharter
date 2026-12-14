using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Proposals;
using static DotCharter.Tests.Services.Editing.Proposals.ChartProposalFixture;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Tests.Services.Editing.Proposals;

/// <summary>
///     The tempo-map chart steps (move the grid, add measures, set a range's tempo) through the operation
///     registry. The fixture's grid (beats of 500 ms, 4/4) is moved to start at 4.000 s, so two whole measures fit
///     before it, and runs on to beat 44, so measures 9 to 11 are empty (a tempo change there adds no chart finding);
///     the history is scoped to the project so every committed edit moves the project's revision.
/// </summary>
public sealed class TempoMapStepProposalTests
{
    private sealed class Rig
    {
        public Rig()
        {
            foreach (var beat in F.Project.Beats) beat.Time += 4000;
            for (var beat = 33; beat <= 44; beat++)
                F.Project.Beats.Add(new BeatMarker { Time = 4000 + beat * 500.0, IsMeasure = beat % 4 == 0, BeatsInMeasure = 4 });
            var state = new ProjectState { ActiveProject = F.Project, ActiveArrangement = F.Arrangement, ActiveLevel = F.Level };
            History = new HistoryService(new FakeAppLogger(), new EditingScope(state));
        }

        public ChartProposalFixture F { get; } = new();
        public HistoryService History { get; }

        public ChartProposalVerdict Propose(params ChartOperationStep[] steps) =>
            F.Host.Propose(F.Project, new ChartProposalRequest(Client, ChartProposalKind.Operations, -1, "", F.Project.GetRevision())
            {
                Operations = steps
            });

        public ChartProposal Apply(params ChartOperationStep[] steps)
        {
            var proposal = AssertHeld(Propose(steps));
            Assert.Equal(ChartProposalApplyResult.Applied, F.Host.Apply(proposal.Id, F.Project, History));
            Assert.Single(History.GetUndoSteps());
            return proposal;
        }

        /// <summary>Every note's and chord's time in milliseconds, rounded to a microsecond.</summary>
        public List<double> NoteTimes() =>
        [
            .. F.Level.Notes.Select(n => n.Position).Concat(F.Level.Chords.Select(c => c.Position))
                .Select(p => Math.Round(p.GetPositionMs(F.Project.Beats), 3))
        ];

        public List<double> BeatTimes() => [.. F.Project.Beats.Select(b => Math.Round(b.Time, 3))];

        public List<double> Tempi() => [.. F.Project.Beats.Select(b => b.Bpm)];
    }

    [Fact]
    public void MoveGrid_StartsMeasureOneWhereAsked_NotesKeepTheirTimes_AndOneUndoPutsItBack()
    {
        var r = new Rig();
        var beats = r.BeatTimes();
        var notes = r.NoteTimes();

        r.Apply(new MoveBeatGridStep(null, 4500));

        // The old measure 1 now starts at 4.5 s; a bar is added in front of it where the first notes need a grid.
        Assert.Contains(r.F.Project.Beats, b => b.IsMeasure && Math.Abs(b.Time - 4500) < 1e-6);
        Assert.NotEqual(beats, r.BeatTimes());
        Assert.Equal(notes, r.NoteTimes());
        r.History.Undo();
        Assert.Equal(beats, r.BeatTimes());
        Assert.Equal(notes, r.NoteTimes());
    }

    [Fact]
    public void MoveGrid_IsRefused_BeforeZero_OnALockedMap_AndWithBothOrNeitherTime()
    {
        var r = new Rig();
        var beats = r.BeatTimes();

        AssertRejected(r.Propose(new MoveBeatGridStep(-4500, null)), Codes.BeforeZero);
        AssertRejected(r.Propose(new MoveBeatGridStep(null, -1)), Codes.BeforeZero);
        AssertRejected(r.Propose(new MoveBeatGridStep(500, 4500)), Codes.Malformed);
        AssertRejected(r.Propose(new MoveBeatGridStep(null, null)), Codes.Malformed);
        AssertRejected(r.Propose(new MoveBeatGridStep(null, 4000)), Codes.NoChange);
        r.F.Project.IsBeatMapLocked = true;
        AssertRejected(r.Propose(new MoveBeatGridStep(500, null)), Codes.BeatMapLocked);

        Assert.Empty(r.F.Host.List());
        Assert.Equal(beats, r.BeatTimes());
    }

    [Fact]
    public void AddMeasures_AtStartKeepsTheChartsTimes_AtEndAppends_AndOneUndoPutsItBack()
    {
        var r = new Rig();
        var beats = r.BeatTimes();
        var notes = r.NoteTimes();

        r.Apply(new AddMeasuresStep(2, AtStart: true));

        Assert.Equal(beats.Count + 8, r.F.Project.Beats.Count);
        Assert.Equal(0, r.F.Project.Beats[0].Time, 3);
        Assert.Equal(notes, r.NoteTimes());
        r.History.Undo();
        Assert.Equal(beats, r.BeatTimes());
        Assert.Equal(notes, r.NoteTimes());

        r.History.Clear();
        r.Apply(new AddMeasuresStep(1, AtStart: false));
        Assert.True(r.F.Project.Beats.Count >= beats.Count + 4);
        Assert.Equal(beats, r.BeatTimes().Take(beats.Count));
        Assert.Equal(notes, r.NoteTimes());
    }

    [Fact]
    public void AddMeasures_IsRefused_WhenTheyDoNotFitBeforeTheFirstBeat_OrTheCountIsWrong()
    {
        var r = new Rig();

        AssertRejected(r.Propose(new AddMeasuresStep(3, AtStart: true)), Codes.BeforeZero);
        AssertRejected(r.Propose(new AddMeasuresStep(0, AtStart: false)), Codes.Malformed);
        r.F.Project.IsBeatMapLocked = true;
        AssertRejected(r.Propose(new AddMeasuresStep(1, AtStart: false)), Codes.BeatMapLocked);
        Assert.Empty(r.F.Host.List());
    }

    [Fact]
    public void SetTempo_SpacesTheRange_TheBeatsAfterKeepTheirSpacing_AndOneUndoPutsItBack()
    {
        var r = new Rig();
        var beats = r.BeatTimes();
        var tempi = r.Tempi();

        r.Apply(new SetMeasureTempoStep(9, 10, 60));

        var after = r.F.Project.Beats;
        Assert.Equal(beats.Take(33), r.BeatTimes().Take(33));
        Assert.Equal(1000, after[33].Time - after[32].Time, 3);
        Assert.Equal(beats[32] + 8000, after[40].Time, 3); // two 4-beat measures at 60 BPM
        Assert.Equal(500, after[41].Time - after[40].Time, 3);
        Assert.All(after.Skip(32).Take(8), b => Assert.Equal(60, b.Bpm));
        Assert.Equal(tempi[40], after[40].Bpm);
        r.History.Undo();
        Assert.Equal(beats, r.BeatTimes());
        Assert.Equal(tempi, r.Tempi());
    }

    [Fact]
    public void SetTempo_IsRefused_OutsideTheTempoLimits_AndOutsideTheMeasures()
    {
        var r = new Rig();

        AssertRejected(r.Propose(new SetMeasureTempoStep(1, 1, 401)), Codes.TempoRange);
        AssertRejected(r.Propose(new SetMeasureTempoStep(1, 1, 19.9)), Codes.TempoRange);
        AssertRejected(r.Propose(new SetMeasureTempoStep(3, 2, 100)), Codes.StepFailed);
        AssertRejected(r.Propose(new SetMeasureTempoStep(1, 99, 100)), Codes.StepFailed);
        AssertRejected(r.Propose(new SetMeasureTempoStep(1, 11, 120)), Codes.NoChange);
        Assert.Empty(r.F.Host.List());
    }

    [Fact]
    public void CombinedSteps_ApplyAsOneUndoStep_AndAStepThatFailsPartWayRejectsThemAll()
    {
        var r = new Rig();
        var beats = r.BeatTimes();
        var notes = r.NoteTimes();

        var failing = r.Propose(new AddMeasuresStep(2, AtStart: true), new MoveBeatGridStep(-1000, null));
        AssertRejected(failing, Codes.BeforeZero);
        Assert.StartsWith("step 2 (move-grid):", failing.Rejections[0].Reason, StringComparison.Ordinal);
        Assert.Equal(beats, r.BeatTimes());

        // Measure 1 at exactly 2.000 s, and one measure in front of it.
        r.Apply(new MoveBeatGridStep(null, 2000), new AddMeasuresStep(1, AtStart: true));
        Assert.Equal(0, r.F.Project.Beats[0].Time, 3);
        Assert.Equal(notes, r.NoteTimes());
        r.History.Undo();
        Assert.Equal(beats, r.BeatTimes());
        Assert.Equal(notes, r.NoteTimes());
    }

    [Fact]
    public void AHeldTempoStep_IsRefusedOnAStaleRevision_AndGoesStaleAtApply()
    {
        var r = new Rig();
        var step = new SetMeasureTempoStep(10, 10, 90);
        var quoted = r.F.Project.GetRevision() + 1;
        var stale = new ChartProposalRequest(Client, ChartProposalKind.Operations, -1, "", quoted) { Operations = [step] };
        AssertRejected(r.F.Host.Propose(r.F.Project, stale), Codes.StaleRevision);
        var held = AssertHeld(r.Propose(step));

        r.Apply(new MoveBeatGridStep(500, null));
        var beats = r.BeatTimes();

        Assert.Equal(ChartProposalHost.StaleProjectChanged, r.F.Host.OutOfDateReason(held.Id, r.F.Project));
        Assert.Equal(ChartProposalApplyResult.Stale, r.F.Host.Apply(held.Id, r.F.Project, r.History));
        Assert.Equal(beats, r.BeatTimes());
    }

    [Fact]
    public void Planning_IsDeterministic_TwoClonesWriteTheSameGrid()
    {
        var r = new Rig();
        ChartOperationStep[] steps = [new AddMeasuresStep(1, AtStart: true), new SetMeasureTempoStep(3, 4, 150), new MoveBeatGridStep(250, null)];

        string Written()
        {
            var clone = ChartProjectCloner.Clone(r.F.Project);
            var plan = ChartOperationRegistry.Default.Plan(clone, steps, out var rejection);
            Assert.Null(rejection);
            plan!.Action.Execute();
            return string.Join(";", clone.Beats.Select(b => $"{b.Time:0.###}/{b.Bpm:0.###}/{b.IsMeasure}"));
        }

        Assert.Equal(Written(), Written());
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
