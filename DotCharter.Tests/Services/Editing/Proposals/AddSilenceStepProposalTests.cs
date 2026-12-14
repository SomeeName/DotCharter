using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Maintenance;
using DotCharter.Services.Editing.Proposals;
using static DotCharter.Tests.Services.Editing.Proposals.ChartProposalFixture;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Tests.Services.Editing.Proposals;

/// <summary>
///     The add-silence chart step (#1174): checked like the other steps and holding without writing anything; on Apply
///     the menu's Add silence runs first (here a fake behind <see cref="IProjectSilencePadding" /> that does what the real
///     one does to the chart: one undo step that moves it with the music), the steps after it run on the padded chart,
///     and a failed padding stops them. The fixture's grid is moved to start at 4.000 s (beats of 500 ms, 4/4).
/// </summary>
public sealed class AddSilenceStepProposalTests
{
    private sealed class Rig
    {
        public Rig()
        {
            foreach (var beat in F.Project.Beats) beat.Time += 4000;
            var state = new ProjectState { ActiveProject = F.Project, ActiveArrangement = F.Arrangement, ActiveLevel = F.Level };
            History = new HistoryService(new FakeAppLogger(), new EditingScope(state));
            Padding = new FakePadding(this);
        }

        public ChartProposalFixture F { get; } = new();
        public HistoryService History { get; }
        public FakePadding Padding { get; }

        public ChartProposalVerdict Propose(params ChartOperationStep[] steps) =>
            F.Host.Propose(F.Project, new ChartProposalRequest(Client, ChartProposalKind.Operations, -1, "", F.Project.GetRevision())
            {
                Operations = steps
            });

        public Task<ChartProposalApplyResult> ApplyAsync(ChartProposal proposal) =>
            F.Host.ApplyAsync(proposal.Id, F.Project, History, Padding);

        public List<double> NoteTimes() =>
        [
            .. F.Level.Notes.Select(n => n.Position).Concat(F.Level.Chords.Select(c => c.Position))
                .Select(p => Math.Round(p.GetPositionMs(F.Project.Beats), 3))
        ];

        public List<double> BeatTimes() => [.. F.Project.Beats.Select(b => Math.Round(b.Time, 3))];
    }

    /// <summary>
    ///     The menu's Add silence as the chart sees it: one undo step that moves the chart with the music (the real one also
    ///     points the project at padded audio). It records each call and how many undo steps existed when it ran.
    /// </summary>
    private sealed class FakePadding(Rig rig) : IProjectSilencePadding
    {
        public bool Succeeds { get; set; } = true;
        public List<(double Seconds, bool AtStart, int UndoStepsBefore)> Calls { get; } = [];

        public async Task<CommandResult> AddSilenceAsync(double seconds, bool atStart)
        {
            Calls.Add((seconds, atStart, rig.History.GetUndoSteps().Count));
            await Task.Yield();
            if (!Succeeds) return CommandResult.Failed("Status_AddSilenceFailed_NoFfmpeg");
            var plan = ChartOperationRegistry.Default.Plan(rig.F.Project, [new AddSilenceStep(seconds, atStart)], out _);
            return rig.History.Do(plan!.Action) ? CommandResult.Done("Status_SilenceAddedAtStart", seconds) : CommandResult.NothingToDo("Status_TempoMapOperationNoChange");
        }
    }

    [Fact]
    public void AddSilence_IsRefused_OutsideTheMenusRange_AndAnywhereButFirst_AndNothingIsPadded()
    {
        var r = new Rig();
        var beats = r.BeatTimes();

        AssertRejected(r.Propose(new AddSilenceStep(0, AtStart: true)), Codes.SilenceRange);
        AssertRejected(r.Propose(new AddSilenceStep(-1, AtStart: true)), Codes.SilenceRange);
        AssertRejected(r.Propose(new AddSilenceStep(600.001, AtStart: false)), Codes.SilenceRange);
        AssertRejected(r.Propose(new AddSilenceStep(double.NaN, AtStart: true)), Codes.SilenceRange);
        AssertRejected(r.Propose(new MoveBeatGridStep(500, null), new AddSilenceStep(1, AtStart: true)), Codes.StepFailed);
        AssertRejected(r.Propose(new AddSilenceStep(1, AtStart: true), new AddSilenceStep(1, AtStart: true)), Codes.StepFailed);

        Assert.Empty(r.F.Host.List());
        Assert.Empty(r.Padding.Calls);
        Assert.Equal(beats, r.BeatTimes());
    }

    [Fact]
    public void AWaitingProposal_WritesNothing_AndItsGridStepIsCheckedOnTheMovedChart()
    {
        var r = new Rig();
        var beats = r.BeatTimes();

        AssertHeld(r.Propose(new AddSilenceStep(600, AtStart: false)));
        // Planned on the chart as it will be (measure 1 at 15 s), so measure 1 at 10 s is a move of -5 s, within 0:00.
        var held = AssertHeld(r.Propose(new AddSilenceStep(11, AtStart: true), new MoveBeatGridStep(null, 10000)));
        // On the chart as it is now (measure 1 at 4 s) the same proposal without the silence puts a beat before 0:00.
        AssertRejected(r.Propose(new MoveBeatGridStep(-11000, null)), Codes.BeforeZero);

        Assert.Empty(r.Padding.Calls);
        Assert.Empty(r.History.GetUndoSteps());
        Assert.Equal(beats, r.BeatTimes());
        Assert.Throws<InvalidOperationException>(() => r.F.Host.Apply(held.Id, r.F.Project, r.History));
    }

    [Fact]
    public async Task OwnersCase_Add11Seconds_ThenMeasureOneAt10Seconds_PadsFirst_AndNotesMoveWithTheAudio()
    {
        var r = new Rig();
        var notes = r.NoteTimes();
        var proposal = AssertHeld(r.Propose(new AddSilenceStep(11, AtStart: true), new MoveBeatGridStep(null, 10000)));

        Assert.Equal(ChartProposalApplyResult.Applied, await r.ApplyAsync(proposal));

        // The padding ran once, with the proposed seconds, before any grid step was pushed.
        Assert.Equal((11.0, true, 0), Assert.Single(r.Padding.Calls));
        Assert.Equal(10000, r.F.Project.Beats.First(b => b.IsMeasure).Time, 3);
        Assert.Equal(notes.Select(t => Math.Round(t + 11000, 3)), r.NoteTimes());
        // The menu's own undo step for the padding, then the grid steps as one more.
        Assert.Equal(2, r.History.GetUndoSteps().Count);
        Assert.Equal(ChartProposalStatus.Applied, r.F.Host.List().Single().Status);
    }

    [Fact]
    public async Task WhenPaddingFails_NoLaterStepRuns_NothingChanges_AndTheProposalStillWaits()
    {
        var r = new Rig();
        var beats = r.BeatTimes();
        var proposal = AssertHeld(r.Propose(new AddSilenceStep(11, AtStart: true), new MoveBeatGridStep(null, 10000)));
        r.Padding.Succeeds = false;

        Assert.Equal(ChartProposalApplyResult.SilenceFailed, await r.ApplyAsync(proposal));

        Assert.Single(r.Padding.Calls);
        Assert.Empty(r.History.GetUndoSteps());
        Assert.Equal(beats, r.BeatTimes());
        Assert.Equal(ChartProposalStatus.Held, r.F.Host.List().Single().Status);

        r.Padding.Succeeds = true;
        Assert.Equal(ChartProposalApplyResult.Applied, await r.ApplyAsync(proposal));
        Assert.Equal(10000, r.F.Project.Beats.First(b => b.IsMeasure).Time, 3);
    }

    [Fact]
    public async Task AProposalTheProjectMovedPast_TurnsStale_WithoutPadding()
    {
        var r = new Rig();
        var proposal = AssertHeld(r.Propose(new AddSilenceStep(2, AtStart: true)));
        r.History.Do(ChartOperationRegistry.Default.Plan(r.F.Project, [new MoveBeatGridStep(500, null)], out _)!.Action);

        Assert.Equal(ChartProposalApplyResult.Stale, await r.ApplyAsync(proposal));

        Assert.Empty(r.Padding.Calls);
        Assert.Equal(ChartProposalHost.StaleProjectChanged, r.F.Host.List().Single().StaleReason);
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
