using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Maintenance;
using DotCharter.Services.Editing.Proposals;
using static DotCharter.Tests.Services.Editing.Proposals.ChartProposalFixture;

namespace DotCharter.Tests.Services.Editing.Proposals;

/// <summary>
///     #1363: a held chart-steps proposal goes stale only when what it read or touches changed. A step over a range of
///     measures keeps fitting after an edit somewhere else; an edit inside its measures turns it stale; a step that moves
///     the whole grid still goes stale after any edit. "Apply all" applies the held proposals in order and stops at the
///     first that no longer fits.
/// </summary>
public sealed class ChartProposalSpanStalenessTests
{
    private static ChartArrangementTarget Lead => new(0, "Lead");

    // Measure m (1-based) starts on beat 4 (m - 1) in the fixture's 4/4 grid.
    private static int MeasureStart(int measure) => 4 * (measure - 1);

    private static ChordStepSpan Measures(int from, int to) => new(Lead, null, At(MeasureStart(from)), At(MeasureStart(to + 1) - 1));

    private sealed class Rig
    {
        public Rig()
        {
            CopyEditsStepProposalTests.MakeLeadClean(F);
            for (var beat = F.Project.Beats.Count; beat <= 200; beat++)
                F.Project.Beats.Add(new BeatMarker { Time = beat * 500.0, IsMeasure = beat % 4 == 0, BeatsInMeasure = 4 });
            // One note at the start of measures 10, 11 and 12 and one in measure 40, all inside the fret-3 anchor.
            foreach (var measure in new[] { 10, 11, 12, 40 })
                F.Level.Notes.Add(new GuitarNote { Position = At(MeasureStart(measure)), StringIndex = 2, Fret = 5 });
            var state = new ProjectState { ActiveProject = F.Project, ActiveArrangement = F.Arrangement, ActiveLevel = F.Level };
            History = new HistoryService(new FakeAppLogger(), new EditingScope(state));
        }

        public ChartProposalFixture F { get; } = new();
        public HistoryService History { get; }

        public ChartProposal Hold(params ChartOperationStep[] steps)
        {
            var verdict = F.Host.Propose(F.Project,
                new ChartProposalRequest(Client, ChartProposalKind.Operations, -1, "", F.Project.GetRevision()) { Operations = steps });
            Assert.True(verdict.IsHeld, string.Join("; ", verdict.Rejections.Select(x => $"{x.Code}: {x.Reason}")));
            return verdict.Proposal!;
        }

        public ChartProposalApplyResult Apply(ChartProposal proposal) => F.Host.Apply(proposal.Id, F.Project, History);

        public int FretIn(int measure) => F.Level.Notes.Single(n => n.Position == At(MeasureStart(measure))).Fret;

        public string? StaleReason(ChartProposal proposal) => F.Host.List().Single(p => p.Id == proposal.Id).StaleReason;
    }

    private sealed class NoPadding : IProjectSilencePadding
    {
        public Task<CommandResult> AddSilenceAsync(double seconds, bool atStart) => Task.FromResult(CommandResult.Failed("Status_AddSilenceFailed_NoFfmpeg"));
    }

    [Fact]
    public void ARangeProposal_StillApplies_AfterAnEditInAnotherMeasure()
    {
        var r = new Rig();
        var range = r.Hold(new ShiftNotesStep(Measures(10, 12), NoteShift.FretDown));
        var elsewhere = r.Hold(new ShiftNotesStep(Measures(40, 40), NoteShift.FretDown));

        Assert.Equal(ChartProposalApplyResult.Applied, r.Apply(elsewhere));
        Assert.Null(r.F.Host.OutOfDateReason(range.Id, r.F.Project));
        Assert.Equal(ChartProposalApplyResult.Applied, r.Apply(range));

        Assert.Equal([4, 4, 4, 4], [r.FretIn(10), r.FretIn(11), r.FretIn(12), r.FretIn(40)]);
        Assert.Equal(2, r.History.GetUndoSteps().Count);
    }

    [Fact]
    public void ARangeProposal_GoesStale_AfterAnEditInsideItsMeasures()
    {
        var r = new Rig();
        var range = r.Hold(new ShiftNotesStep(Measures(10, 12), NoteShift.FretDown));
        var inside = r.Hold(new ShiftNotesStep(Measures(11, 11), NoteShift.FretDown));

        Assert.Equal(ChartProposalApplyResult.Applied, r.Apply(inside));
        Assert.Equal(ChartProposalHost.StaleChartChanged, r.F.Host.OutOfDateReason(range.Id, r.F.Project));
        Assert.Equal(ChartProposalApplyResult.Stale, r.Apply(range));
        Assert.Equal(ChartProposalHost.StaleChartChanged, r.StaleReason(range));

        Assert.Equal([5, 4, 5], [r.FretIn(10), r.FretIn(11), r.FretIn(12)]);
        Assert.Single(r.History.GetUndoSteps());
    }

    [Fact]
    public void ARangeProposal_FitsAgain_WhenTheEditInsideItIsUndone()
    {
        var r = new Rig();
        var range = r.Hold(new ShiftNotesStep(Measures(10, 12), NoteShift.FretDown));
        Assert.Equal(ChartProposalApplyResult.Applied, r.Apply(r.Hold(new ShiftNotesStep(Measures(11, 11), NoteShift.FretDown))));
        Assert.NotNull(r.F.Host.OutOfDateReason(range.Id, r.F.Project));

        r.History.Undo();
        Assert.Null(r.F.Host.OutOfDateReason(range.Id, r.F.Project));
        Assert.Equal(ChartProposalApplyResult.Applied, r.Apply(range));
    }

    [Fact]
    public void AGridStep_StillGoesStale_AfterAnyEdit()
    {
        var r = new Rig();
        var grid = r.Hold(new MoveBeatGridStep(250, null));
        Assert.Equal(ChartProposalApplyResult.Applied, r.Apply(r.Hold(new ShiftNotesStep(Measures(40, 40), NoteShift.FretDown))));

        Assert.Equal(ChartProposalHost.StaleProjectChanged, r.F.Host.OutOfDateReason(grid.Id, r.F.Project));
        Assert.Equal(ChartProposalApplyResult.Stale, r.Apply(grid));
        Assert.Equal(ChartProposalHost.StaleProjectChanged, r.StaleReason(grid));
    }

    [Fact]
    public void AGridEdit_TurnsARangeProposalStale()
    {
        var r = new Rig();
        var range = r.Hold(new ShiftNotesStep(Measures(10, 12), NoteShift.FretDown));
        Assert.Equal(ChartProposalApplyResult.Applied, r.Apply(r.Hold(new MoveBeatGridStep(250, null))));

        Assert.Equal(ChartProposalApplyResult.Stale, r.Apply(range));
    }

    [Fact]
    public async Task ApplyAll_AppliesTheHeldProposalsInOrder_AndStopsAtTheFirstThatNoLongerFits()
    {
        var r = new Rig();
        var first = r.Hold(new ShiftNotesStep(Measures(10, 12), NoteShift.FretDown));
        var second = r.Hold(new ShiftNotesStep(Measures(40, 40), NoteShift.FretDown));
        var conflicting = r.Hold(new ShiftNotesStep(Measures(11, 11), NoteShift.FretDown));
        var after = r.Hold(new ShiftNotesStep(Measures(40, 40), NoteShift.FretDown));

        var result = await r.F.Host.ApplyAllAsync(r.F.Project, r.History, new NoPadding());

        Assert.Equal([first.Id, second.Id], result.Applied);
        Assert.Equal(conflicting.Id, result.StoppedAt);
        Assert.Equal(ChartProposalApplyResult.Stale, result.StopResult);
        Assert.Equal(ChartProposalStatus.Stale, r.F.Host.List().Single(p => p.Id == conflicting.Id).Status);
        Assert.Equal(ChartProposalStatus.Held, r.F.Host.List().Single(p => p.Id == after.Id).Status);
        Assert.Equal([4, 4, 4, 4], [r.FretIn(10), r.FretIn(11), r.FretIn(12), r.FretIn(40)]);
        Assert.Equal(2, r.History.GetUndoSteps().Count);
    }

    [Fact]
    public async Task ApplyAll_WithEverythingFitting_AppliesEachAndStopsNowhere()
    {
        var r = new Rig();
        var first = r.Hold(new ShiftNotesStep(Measures(10, 12), NoteShift.FretDown));
        var second = r.Hold(new ShiftNotesStep(Measures(40, 40), NoteShift.FretDown));

        var result = await r.F.Host.ApplyAllAsync(r.F.Project, r.History, new NoPadding());

        Assert.Equal([first.Id, second.Id], result.Applied);
        Assert.Null(result.StoppedAt);
        Assert.Equal(ChartProposalApplyResult.Applied, result.StopResult);
    }
}
