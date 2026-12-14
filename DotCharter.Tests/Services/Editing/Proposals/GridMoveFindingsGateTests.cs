using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Editing.Quality;
using static DotCharter.Tests.Services.Editing.Proposals.ChartProposalFixture;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Tests.Services.Editing.Proposals;

/// <summary>
///     The chart-steps rule gate on steps that move the chart with the beat grid (#1306). A finding the chart already had
///     moves with its note when a tempo step moves the note, and that is not a new finding; a finding the step really adds
///     still refuses it. The fixture's grid (beats of 500 ms, 4/4) runs on to beat 44, so measures 9 to 11 are empty, and
///     a note with fret 25 on beat 22 gives the chart a finding (fret above 24) that later steps move.
/// </summary>
public sealed class GridMoveFindingsGateTests
{
    private static readonly string FretCode = ArrangementIssueType.FretNumberMoreThan24.GetCode();
    private static readonly string ShortSustainCode = ArrangementIssueType.SustainUnderFiveMs.GetCode();

    private sealed class Rig
    {
        public Rig()
        {
            for (var beat = 33; beat <= 44; beat++)
                F.Project.Beats.Add(new BeatMarker { Time = beat * 500.0, IsMeasure = beat % 4 == 0, BeatsInMeasure = 4 });
            F.Level.Notes.Add(new GuitarNote { Position = At(22), StringIndex = 0, Fret = 25 });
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

        public void Apply(params ChartOperationStep[] steps)
        {
            var verdict = Propose(steps);
            Assert.True(verdict.IsHeld, string.Join("; ", verdict.Rejections.Select(x => $"{x.Code}: {x.Reason}")));
            Assert.Equal(ChartProposalApplyResult.Applied, F.Host.Apply(verdict.Proposal!.Id, F.Project, History));
        }

        /// <summary>The times, in whole ms, of the chart's findings with <paramref name="code" />.</summary>
        public List<long> FindingTimes(string code) =>
        [
            .. new ChartQualityReporter(new ArrangementValidationService(new FakeAppLogger())).Build(F.Project).Findings
                .Where(f => f.Code == code && f.TimeMs is not null).Select(f => (long)Math.Round(f.TimeMs!.Value)).Order()
        ];
    }

    [Fact]
    public void SetTempo_BeforeAnExistingFinding_IsAccepted_AndTheFindingMovesWithItsNote()
    {
        var r = new Rig();
        Assert.Equal([11000L], r.FindingTimes(FretCode));

        // Measure 1 at 60 BPM lasts 4 s instead of 2 s: everything after it, the finding's note too, moves 2 s later.
        r.Apply(new SetMeasureTempoStep(1, 1, 60));

        Assert.Equal([13000L], r.FindingTimes(FretCode));
    }

    [Fact]
    public void InsertMeasures_BeforeAnExistingFinding_IsAccepted_AndTheFindingMovesWithItsNote()
    {
        var r = new Rig();

        r.Apply(new InsertMeasuresStep(2, 1));

        Assert.Equal([13000L], r.FindingTimes(FretCode));
    }

    [Fact]
    public void RemoveMeasures_BeforeAnExistingFinding_IsAccepted_AndTheFindingMovesWithItsNote()
    {
        var r = new Rig();

        r.Apply(new RemoveMeasuresStep(4, 4));

        Assert.Equal([9000L], r.FindingTimes(FretCode));
    }

    [Fact]
    public void ATempoStep_ThatReallyAddsAFinding_IsStillRefused()
    {
        var r = new Rig();
        // A sustain of 1/64 beat lasts 7.8 ms at 120 BPM, and 2.3 ms at 400 BPM: under 5 ms, a new D91.
        r.F.Level.Notes.Add(new GuitarNote { Position = At(36), StringIndex = 0, Fret = 3, Sustain = new FractionalPosition(0, new Fraction(1, 64)) });
        Assert.Empty(r.FindingTimes(ShortSustainCode));

        var verdict = r.Propose(new SetMeasureTempoStep(1, 1, 60), new SetMeasureTempoStep(10, 10, 400));

        Assert.False(verdict.IsHeld, "the proposal was held");
        // One row per finding it adds, each at the note the finding is about, where the steps put it.
        Assert.All(verdict.Rejections, row =>
        {
            Assert.Equal(Codes.Rules, row.Code);
            Assert.Equal(At(36), row.At);
            Assert.DoesNotContain(FretCode, row.Reason, StringComparison.Ordinal);
        });
        Assert.Contains(verdict.Rejections, row => row.Reason.Contains(ShortSustainCode, StringComparison.Ordinal));
    }

    [Fact]
    public void MovingTheGrid_StillKeepsFindingsAtTheirTimes()
    {
        var r = new Rig();

        // The notes keep their times when the grid moves under them, so the gate keeps comparing by time.
        r.Apply(new MoveBeatGridStep(500, null));

        Assert.Equal([11000L], r.FindingTimes(FretCode));
    }
}
