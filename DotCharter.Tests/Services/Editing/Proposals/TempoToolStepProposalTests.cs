using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Editing.Quality;
using DotCharter.Services.Editing.Tempo.Estimate;
using DotCharter.Services.Editing.Tempo.RecordingAlignment;
using static DotCharter.Tests.Services.Editing.Proposals.ChartProposalFixture;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Tests.Services.Editing.Proposals;

/// <summary>
///     The tempo map tools as chart steps (#1290): align beat grid to notes, apply a BPM estimate, fit to the recording,
///     the beat-map lock and the default start silence. Each is compared with the editor's own halves on a twin chart,
///     refused where the editor refuses, and undone in one step. The fixture's grid (beats of 500 ms, 4/4) starts at
///     4.000 s and runs on to beat 44 (from 22.000 s), so measures 9 to 11 are empty.
/// </summary>
public sealed class TempoToolStepProposalTests
{
    private sealed class Rig
    {
        public Rig()
        {
            Prepare(F);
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
            var proposal = AssertHeld(Propose(steps));
            Assert.Equal(ChartProposalApplyResult.Applied, F.Host.Apply(proposal.Id, F.Project, History));
            Assert.Single(History.GetUndoSteps());
        }

        /// <summary>Every sound a sixteenth late, so Align beat grid has a move to suggest.</summary>
        public void PlayLate()
        {
            foreach (var note in F.Level.Notes) note.Position = new FractionalPosition(note.Position.BeatId, new Fraction(1, 16));
            foreach (var chord in F.Level.Chords) chord.Position = new FractionalPosition(chord.Position.BeatId, new Fraction(1, 16));
        }

        public List<double> NoteTimes() =>
        [
            .. F.Level.Notes.Select(n => n.Position).Concat(F.Level.Chords.Select(c => c.Position))
                .Select(p => Math.Round(p.GetPositionMs(F.Project.Beats), 3))
        ];

        public List<double> BeatTimes() => [.. F.Project.Beats.Select(b => Math.Round(b.Time, 3))];

        public List<double> Tempi() => [.. F.Project.Beats.Select(b => Math.Round(b.Bpm, 6))];

        /// <summary>A note with fret 25 on beat <paramref name="beat" />: the chart has a finding (fret above 24) there.</summary>
        public GuitarNote AddFinding(int beat)
        {
            var note = new GuitarNote { Position = At(beat), StringIndex = 0, Fret = 25 };
            F.Level.Notes.Add(note);
            return note;
        }

        /// <summary>The times, in whole ms, of the chart's fret-above-24 findings.</summary>
        public List<long> FindingTimes() =>
        [
            .. new ChartQualityReporter(new ArrangementValidationService(new FakeAppLogger())).Build(F.Project).Findings
                .Where(f => f.Code == FretCode && f.TimeMs is not null).Select(f => (long)Math.Round(f.TimeMs!.Value)).Order()
        ];

        public long TimeOf(GuitarNote note) => (long)Math.Round(note.Position.GetPositionMs(F.Project.Beats));
    }

    private static readonly string FretCode = ArrangementIssueType.FretNumberMoreThan24.GetCode();

    [Fact]
    public void AlignBeatGrid_TakesTheDialogsSuggestion_AsTheMenuMovesIt_AndOneUndoPutsItBack()
    {
        var r = new Rig();
        r.PlayLate();
        var twin = new Rig();
        twin.PlayLate();
        var suggestion = BeatGridOffsetEstimator.Estimate(twin.F.Project);
        Assert.NotNull(suggestion);
        // What the dialog's Apply does: the shown (0.1 ms) suggestion, through BeatGridShift on the project.
        Assert.True(BeatGridShift.Apply(twin.F.Project, Math.Round(suggestion.OffsetMs, 1)).Applied);
        var beats = r.BeatTimes();

        r.Apply(new AlignBeatGridStep(null));

        Assert.NotEqual(beats, r.BeatTimes());
        Assert.Equal(twin.BeatTimes(), r.BeatTimes());
        Assert.Equal(twin.NoteTimes(), r.NoteTimes());
        r.History.Undo();
        Assert.Equal(beats, r.BeatTimes());
    }

    [Fact]
    public void AlignBeatGrid_IsRefused_OnALockedMap_WithNoEstimate_AndWhenOnTheBeat()
    {
        var r = new Rig();
        AssertRejected(r.Propose(new AlignBeatGridStep(null)), Codes.NoChange);
        r.F.Level.Notes.Clear();
        r.F.Level.Chords.Clear();
        AssertRejected(r.Propose(new AlignBeatGridStep(null)), Codes.NoEstimate);
        AssertRejected(r.Propose(new AlignBeatGridStep(-5000)), Codes.BeforeZero);
        r.F.Project.IsBeatMapLocked = true;
        AssertRejected(r.Propose(new AlignBeatGridStep(25)), Codes.BeatMapLocked);
        Assert.Empty(r.F.Host.List());
    }

    [Fact]
    public void ApplyBpmEstimate_SetsTheTempoAsTheDialogsApply_AndOneUndoPutsItBack()
    {
        var r = new Rig();
        var twin = new Rig();
        var config = new AppConfig();
        // The dialog's two halves: the planned grid, then the settle its MutateBeatsAction runs.
        var plan = TempoEstimateApplier.Plan(new TempoService(), [.. twin.F.Project.Beats], 100, 22000);
        new MutateBeatsAction(twin.F.Project.Beats, twin.F.Project.Beats.ToList(), plan!,
            () => TempoEstimateApplier.Settle(twin.F.Project, config)).Execute();
        var beats = r.BeatTimes();
        var tempi = r.Tempi();

        r.Apply(new ApplyBpmEstimateStep(100, 22000, config));

        Assert.NotEqual(beats, r.BeatTimes());
        Assert.Equal(twin.BeatTimes(), r.BeatTimes());
        Assert.Equal(twin.Tempi(), r.Tempi());
        Assert.Equal(twin.F.Project.Bpm, r.F.Project.Bpm);
        r.History.Undo();
        Assert.Equal(beats, r.BeatTimes());
        Assert.Equal(tempi, r.Tempi());
    }

    [Fact]
    public void ApplyBpmEstimate_UnderANoteWithAFinding_IsAccepted_AndTheFindingMovesWithItsNote()
    {
        var r = new Rig();
        var note = r.AddFinding(40);
        Assert.Equal([24000L], r.FindingTimes());

        // 100 BPM from beat 36 (22.000 s): beat 40 comes 2.4 s after it instead of 2 s, so the finding moves with its note.
        r.Apply(new ApplyBpmEstimateStep(100, 22000));

        Assert.Equal([24400L], r.FindingTimes());
        Assert.Equal(24400L, r.TimeOf(note));
    }

    [Fact]
    public void ApplyBpmEstimate_IsRefused_OutOfRange_BeforeZero_OnALockedMap_AndAtTheSameTempo()
    {
        var r = new Rig();
        AssertRejected(r.Propose(new ApplyBpmEstimateStep(10, 0)), Codes.TempoRange);
        AssertRejected(r.Propose(new ApplyBpmEstimateStep(double.NaN, 0)), Codes.TempoRange);
        AssertRejected(r.Propose(new ApplyBpmEstimateStep(120, -1)), Codes.Malformed);
        AssertRejected(r.Propose(new ApplyBpmEstimateStep(120, 22000)), Codes.NoChange);
        r.F.Project.IsBeatMapLocked = true;
        AssertRejected(r.Propose(new ApplyBpmEstimateStep(100, 0)), Codes.BeatMapLocked);
        Assert.Empty(r.F.Host.List());
    }

    [Fact]
    public void AlignToRecording_WritesTheComposedGrid_OfTheSuggestedSections_AndOneUndoPutsItBack()
    {
        var r = new Rig();
        var proposal = Analysis(r.F.Project, 12);
        var expected = RecordingAlignmentComposer.Compose(r.F.Project.Beats, proposal.Plan, proposal.AlignedTimes,
            proposal.Sections.Where(s => s.SuggestApply).Select(s => s.Index).ToHashSet())!;
        var beats = r.BeatTimes();

        r.Apply(new AlignToRecordingStep(proposal, null, new AppConfig()));

        Assert.Equal(expected.Select(b => Math.Round(b.Time, 3)), r.BeatTimes());
        Assert.NotEqual(beats, r.BeatTimes());
        r.History.Undo();
        Assert.Equal(beats, r.BeatTimes());
    }

    [Fact]
    public void AlignToRecording_UnderANoteWithAFinding_IsAccepted_AndTheFindingMovesWithItsNote()
    {
        var r = new Rig();
        var note = r.AddFinding(40);
        Assert.Equal([24000L], r.FindingTimes());
        // The analysis hears the beats from 28 on 12 ms late; the note on beat 40 makes its section one the dialog ticks.
        var proposal = Analysis(r.F.Project, 12);

        r.Apply(new AlignToRecordingStep(proposal, null, new AppConfig()));

        Assert.Equal([24012L], r.FindingTimes());
        Assert.Equal(24012L, r.TimeOf(note));
    }

    [Fact]
    public void AlignToRecording_IsRefused_WhenTheGridMoved_OnALockedMap_AndForAnUnknownSection()
    {
        var r = new Rig();
        var proposal = Analysis(r.F.Project, 12);
        AssertRejected(r.Propose(new AlignToRecordingStep(proposal, [99])), Codes.Malformed);
        AssertRejected(r.Propose(new MoveBeatGridStep(100, null), new AlignToRecordingStep(proposal, null)), Codes.AlignmentStale);
        r.F.Project.IsBeatMapLocked = true;
        AssertRejected(r.Propose(new AlignToRecordingStep(proposal, null)), Codes.BeatMapLocked);
        Assert.Empty(r.F.Host.List());
    }

    [Fact]
    public void LockBeatMap_LocksAndUnlocks_RefusesLaterGridSteps_AndOneUndoPutsItBack()
    {
        var r = new Rig();
        AssertRejected(r.Propose(new LockBeatMapStep(false)), Codes.NoChange);
        AssertRejected(r.Propose(new LockBeatMapStep(true), new MoveBeatGridStep(100, null)), Codes.BeatMapLocked);

        r.Apply(new LockBeatMapStep(true));

        Assert.True(r.F.Project.IsBeatMapLocked);
        r.History.Undo();
        Assert.False(r.F.Project.IsBeatMapLocked);
        r.History.Redo();
        Assert.True(r.F.Project.IsBeatMapLocked);
        AssertRejected(r.Propose(new LockBeatMapStep(true)), Codes.NoChange);
    }

    [Fact]
    public void SetDefaultStartSilence_WritesTheMenusSetting_AndOneUndoPutsTheOldOneBack()
    {
        var r = new Rig();
        var settings = new FakeConfigurationService();
        settings.AppConfig.PadSilenceOnNewProject = false;
        settings.AppConfig.LeadingSilenceSeconds = 10;
        var beats = r.BeatTimes();

        r.Apply(new SetDefaultStartSilenceStep(2.5, settings));

        Assert.True(settings.AppConfig.PadSilenceOnNewProject);
        Assert.Equal(2.5, settings.AppConfig.LeadingSilenceSeconds);
        Assert.Equal(beats, r.BeatTimes());
        r.History.Undo();
        Assert.False(settings.AppConfig.PadSilenceOnNewProject);
        Assert.Equal(10, settings.AppConfig.LeadingSilenceSeconds);
    }

    [Fact]
    public void SetDefaultStartSilence_IsRefused_OutsideTheDialogsRange_WithoutSettings_AndAtTheSameValue()
    {
        var r = new Rig();
        var settings = new FakeConfigurationService();
        settings.AppConfig.PadSilenceOnNewProject = true;
        settings.AppConfig.LeadingSilenceSeconds = 10;
        AssertRejected(r.Propose(new SetDefaultStartSilenceStep(-1, settings)), Codes.SilenceRange);
        AssertRejected(r.Propose(new SetDefaultStartSilenceStep(600.5, settings)), Codes.SilenceRange);
        AssertRejected(r.Propose(new SetDefaultStartSilenceStep(5)), Codes.StepFailed);
        AssertRejected(r.Propose(new SetDefaultStartSilenceStep(10, settings)), Codes.NoChange);
        Assert.Equal(10, settings.AppConfig.LeadingSilenceSeconds);
        Assert.Empty(r.F.Host.List());
    }

    /// <summary>The grid moved to start at 4.000 s and run on to beat 44, so measures 9 to 11 are empty (a tempo change there adds no finding).</summary>
    internal static void Prepare(ChartProposalFixture fixture)
    {
        foreach (var beat in fixture.Project.Beats) beat.Time += 4000;
        for (var beat = 33; beat <= 44; beat++)
            fixture.Project.Beats.Add(new BeatMarker { Time = 4000 + beat * 500.0, IsMeasure = beat % 4 == 0, BeatsInMeasure = 4 });
    }

    /// <summary>
    ///     An analysis as the dialog gets one, every section with notes sure (the fallback 8-bar blocks: the first holds
    ///     every note): the beats from 28 on, after the last note, heard <paramref name="lateMs" /> late.
    /// </summary>
    internal static RecordingAlignmentProposal Analysis(ChartProject project, double lateMs)
    {
        var plan = RecordingAlignmentPlan.Build(project, RecordingAlignmentRange.WholeSong, keepAnchors: true);
        var aligned = plan.OldTimes.Select((t, i) => plan.Beats[i].IsFixed || i < 28 ? t : t + lateMs).ToList();
        var sections = plan.Sections.Select((span, i) =>
        {
            var notes = plan.Events.Count(e => e.BeatPosition >= span.StartBeat && e.BeatPosition < span.EndBeat);
            var free = Enumerable.Range(span.StartBeat, span.EndBeat - span.StartBeat).Count(b => !plan.Beats[b].IsFixed);
            return new RecordingAlignmentSectionResult(i, span, notes > 0 ? 0.9 : double.NaN, notes, lateMs, free);
        }).ToList();
        return new RecordingAlignmentProposal(plan, aligned, sections, RecordingAlignmentSource.Mix);
    }

    private static ChartProposal AssertHeld(ChartProposalVerdict verdict)
    {
        Assert.True(verdict.IsHeld, string.Join("; ", verdict.Rejections.Select(x => $"{x.Code}: {x.Reason}")));
        return verdict.Proposal!;
    }

    private static void AssertRejected(ChartProposalVerdict verdict, string code)
    {
        Assert.False(verdict.IsHeld, "the proposal was held");
        // The failed step's row comes first; the findings of the steps that could still run follow it.
        Assert.Equal(code, verdict.Rejections[0].Code);
    }
}
