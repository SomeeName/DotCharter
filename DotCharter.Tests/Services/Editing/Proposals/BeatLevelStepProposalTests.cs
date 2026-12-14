using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Proposals;
using static DotCharter.Tests.Services.Editing.Proposals.ChartProposalFixture;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Tests.Services.Editing.Proposals;

/// <summary>
///     #1259: the beat and level steps through the operation registry, each against the editor's own entry point. The
///     fixture's grid (beats of 500 ms, 4/4) starts at 4.000 s, as in TempoMapStepProposalTests, and runs on to beat 44, so measures 9 to 11 are empty; the history is scoped to
///     the project so one Apply is one undo step.
/// </summary>
public sealed class BeatLevelStepProposalTests
{
    private sealed class Rig
    {
        public Rig()
        {
            // A chart with no findings, so a step that moves notes in time adds none the gate would count as new.
            CopyEditsStepProposalTests.MakeLeadClean(F);
            foreach (var chord in F.Level.Chords.Where(c => c.Position > At(13)))
                F.Level.HandShapes.Add(new HandShape { Position = chord.Position, EndPosition = At(chord.Position.BeatId + 1), TemplateId = chord.TemplateId });
            foreach (var beat in F.Project.Beats) beat.Time += 4000;
            for (var beat = 33; beat <= 44; beat++)
                F.Project.Beats.Add(new BeatMarker { Time = 4000 + beat * 500.0, IsMeasure = beat % 4 == 0, BeatsInMeasure = 4 });
            var state = new ProjectState { ActiveProject = F.Project, ActiveArrangement = F.Arrangement, ActiveLevel = F.Level };
            History = new HistoryService(new FakeAppLogger(), new EditingScope(state));
        }

        public ChartProposalFixture F { get; } = new();
        public HistoryService History { get; }
        public ChartArrangementTarget Lead => new(0, F.Arrangement.Name);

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

        /// <summary>The grid and the chart, as one comparable text.</summary>
        public string State() => string.Join("|",
            string.Join(";", F.Project.Beats.Select(b => $"{b.Time:0.###}:{b.Bpm:0.###}:{b.IsAnchor}:{b.IsMeasure}:{b.BeatsInMeasure}/{b.NoteDenominator}")),
            string.Join(";", F.Arrangement.Levels.Select(l => $"{l.DifficultyIndex}:{l.Notes.Count}:{l.Chords.Count}")),
            F.Snapshot());

        /// <summary>A copy of the project with <paramref name="edit" /> run on it, as the editor's entry point does it.</summary>
        public ChartProject Expected(Action<ChartProject> edit)
        {
            var copy = ChartProjectCloner.Clone(F.Project);
            edit(copy);
            return copy;
        }
    }

    private static readonly AppConfig Config = new();

    private static string Grid(ChartProject project) =>
        string.Join(";", project.Beats.Select(b => $"{b.Time:0.###}:{b.Bpm:0.###}:{b.IsAnchor}:{b.IsMeasure}:{b.BeatsInMeasure}/{b.NoteDenominator}"));

    private static string Positions(ChartProject project) =>
        string.Join(";", project.Arrangements[0].Levels[0].Notes.Select(n => n.Position.ToString())
            .Concat(project.Arrangements[0].Levels[0].Chords.Select(c => c.Position.ToString())));

    [Fact]
    public void MoveBeat_DragsOneBeat_AsTheBeatDragDoes_AndOneUndoPutsItBack()
    {
        var r = new Rig();
        var before = r.State();
        var expected = r.Expected(p =>
        {
            var original = TempoMapRecalculator.Snapshot([.. p.Beats]);
            TempoMapRecalculator.Recalculate(p.Beats, original, 38, 4000 + 38 * 500.0 + 120);
        });

        r.Apply(new MoveBeatStep(38, 4000 + 38 * 500.0 + 120, Config));

        Assert.Equal(Grid(expected), Grid(r.F.Project));
        Assert.True(r.F.Project.Beats[38].IsAnchor);
        r.History.Undo();
        Assert.Equal(before, r.State());
    }

    [Fact]
    public void MoveBeat_IsRefused_PastTheDragLimits_OffTheGrid_OnALockedMap_AndWhereItIs()
    {
        var r = new Rig();
        var before = r.State();

        AssertRejected(r.Propose(new MoveBeatStep(38, 4000 + 50 * 500.0, Config)), Codes.OffGrid);
        AssertRejected(r.Propose(new MoveBeatStep(99, 1000, Config)), Codes.OffGrid);
        AssertRejected(r.Propose(new MoveBeatStep(38, double.NaN, Config)), Codes.Malformed);
        AssertRejected(r.Propose(new MoveBeatStep(38, 4000 + 38 * 500.0, Config)), Codes.NoChange);
        r.F.Project.IsBeatMapLocked = true;
        AssertRejected(r.Propose(new MoveBeatStep(38, 4000 + 38 * 500.0 + 100, Config)), Codes.BeatMapLocked);

        Assert.Empty(r.F.Host.List());
        Assert.Equal(before, r.State());
    }

    [Fact]
    public void SetBeat_IsTheBeatDialog_TempoAndSignatureFromTheBeatOn_AndOneUndoPutsItBack()
    {
        var r = new Rig();
        var before = r.State();
        var expected = r.Expected(p =>
        {
            var old = TempoMapRecalculator.Snapshot([.. p.Beats]);
            BeatPropertiesEdit.Apply(old, p.Beats, 36, new BeatProperties(90, 3, 4, false), new TempoService());
        });

        r.Apply(new SetBeatStep(36, 90, 3, null, null, Config));

        Assert.Equal(Grid(expected), Grid(r.F.Project));
        Assert.Equal(90, r.F.Project.Beats[40].Bpm);
        Assert.True(r.F.Project.Beats[39].IsMeasure);
        r.History.Undo();
        Assert.Equal(before, r.State());
    }

    [Fact]
    public void SetBeat_TempoPointFields_AreTheTempoLanesEdit_AndOneUndoStep()
    {
        var r = new Rig();
        var before = r.State();
        var expected = r.Expected(p => TempoLaneEdit.SetTempo(p.Beats, 36, 100, TempoTransition.Progressive, keepLaterBeats: true));

        r.Apply(new SetBeatStep(36, 100, null, null, null, Config, Progressive: true, KeepLaterBeats: true));

        Assert.Equal(Grid(expected), Grid(r.F.Project));
        r.History.Undo();
        Assert.Equal(before, r.State());
        AssertRejected(r.Propose(new SetBeatStep(36, 100, null, null, null, Config, DeleteTempoPoint: true)), Codes.Malformed);
    }

    [Fact]
    public void TempoRamp_IsTheDialogsRamp_AndOneUndoStep()
    {
        var r = new Rig();
        var before = r.State();
        var expected = r.Expected(p => TempoRampEdit.Apply(p.Beats, 36, 40, 140, new TempoService()));

        r.Apply(new TempoRampStep(36, 40, 140, Config));

        Assert.Equal(Grid(expected), Grid(r.F.Project));
        Assert.Equal(140, r.F.Project.Beats[40].Bpm);
        r.History.Undo();
        Assert.Equal(before, r.State());
    }

    /// <summary>#1513: the MCP step takes the dialog's start tempo too, as one undo step.</summary>
    [Fact]
    public void TempoRamp_WithAStartTempo_IsTheDialogsRamp_AndOneUndoStep()
    {
        var r = new Rig();
        var before = r.State();
        var expected = r.Expected(p => TempoRampEdit.Apply(p.Beats, 36, 40, 140, new TempoService(), startBpm: 90));

        r.Apply(new TempoRampStep(36, 40, 140, Config, StartBpm: 90));

        Assert.Equal(Grid(expected), Grid(r.F.Project));
        Assert.Equal(90, r.F.Project.Beats[36].Bpm);
        Assert.Equal(140, r.F.Project.Beats[40].Bpm);
        r.History.Undo();
        Assert.Equal(before, r.State());
        AssertRejected(r.Propose(new TempoRampStep(36, 40, 140, Config, StartBpm: 0.5)), Codes.TempoRange);
    }

    [Fact]
    public void TempoRamp_IsRefused_OutsideTheTempoRange_OffTheGrid_AndBackwards()
    {
        var r = new Rig();
        var before = r.State();

        AssertRejected(r.Propose(new TempoRampStep(36, 40, 500, Config)), Codes.TempoRange);
        AssertRejected(r.Propose(new TempoRampStep(36, 400, 140, Config)), Codes.OffGrid);
        AssertRejected(r.Propose(new TempoRampStep(40, 36, 140, Config)), Codes.Malformed);
        AssertRejected(r.Propose(new TempoRampStep(36, 40, r.F.Project.Beats[36].Bpm, Config)), Codes.NoChange);

        Assert.Equal(before, r.State());
    }

    /// <summary>The MCP fermata is the Beat dialog's fermata hold, one undo step.</summary>
    [Fact]
    public void Fermata_IsTheDialogsHold_AndOneUndoStep()
    {
        var r = new Rig();
        var before = r.State();
        var expected = r.Expected(p => FermataEdit.Apply(p.Beats, 36, FermataEdit.ExtraMsForFactor(p.Beats, 36, 2), false));

        r.Apply(new FermataStep(36, null, 2, false, Config));

        Assert.Equal(Grid(expected), Grid(r.F.Project));
        Assert.True(r.F.Project.Beats[36].HasFermata);
        r.History.Undo();
        Assert.Equal(before, r.State());
        Assert.False(r.F.Project.Beats[36].HasFermata);
    }

    [Fact]
    public void Fermata_IsRefused_OffTheGrid_WithBothOrNoLength_AndForNothingLonger()
    {
        var r = new Rig();
        var before = r.State();

        AssertRejected(r.Propose(new FermataStep(400, 100, null, false, Config)), Codes.OffGrid);
        AssertRejected(r.Propose(new FermataStep(36, 100, 2, false, Config)), Codes.Malformed);
        AssertRejected(r.Propose(new FermataStep(36, null, null, false, Config)), Codes.Malformed);
        AssertRejected(r.Propose(new FermataStep(36, -5, null, false, Config)), Codes.Malformed);

        Assert.Equal(before, r.State());
    }

    [Fact]
    public void SetBeat_IsRefused_OutsideTheTempoRange_WithNothingOrABadSignature_AndWhenNothingChanges()
    {
        var r = new Rig();
        var before = r.State();

        AssertRejected(r.Propose(new SetBeatStep(36, 500, null, null, null, Config)), Codes.TempoRange);
        AssertRejected(r.Propose(new SetBeatStep(36, null, null, null, null, Config)), Codes.Malformed);
        AssertRejected(r.Propose(new SetBeatStep(36, null, 4, 3, null, Config)), Codes.Malformed);
        AssertRejected(r.Propose(new SetBeatStep(-1, 100, null, null, null, Config)), Codes.OffGrid);
        AssertRejected(r.Propose(new SetBeatStep(36, null, 4, null, null, Config)), Codes.NoChange);

        Assert.Equal(before, r.State());
    }

    [Fact]
    public void InsertAndRemoveBeat_AreTheTempoMapMenus_TheChartFollows_AndUndoPutsItBack()
    {
        var r = new Rig();
        var before = r.State();
        var inserted = r.Expected(p => TempoMapBeats.InsertBeat(p, 20));

        r.Apply(new InsertBeatStep(20));

        Assert.Equal(Grid(inserted), Grid(r.F.Project));
        Assert.Equal(Positions(inserted), Positions(r.F.Project));
        Assert.Equal(5, r.F.Project.Beats[20].BeatsInMeasure);
        r.History.Undo();
        Assert.Equal(before, r.State());

        var removed = r.Expected(p => TempoMapBeats.RemoveBeat(p, 41));
        r.History.Clear();
        r.Apply(new RemoveBeatStep(41));
        Assert.Equal(Grid(removed), Grid(r.F.Project));
        Assert.Equal(3, r.F.Project.Beats[40].BeatsInMeasure);
        r.History.Undo();
        Assert.Equal(before, r.State());
    }

    [Fact]
    public void InsertAndRemoveBeat_AreRefused_OffTheGrid_AndOnALockedMap()
    {
        var r = new Rig();
        AssertRejected(r.Propose(new InsertBeatStep(45)), Codes.OffGrid);
        AssertRejected(r.Propose(new RemoveBeatStep(-1)), Codes.OffGrid);
        r.F.Project.IsBeatMapLocked = true;
        AssertRejected(r.Propose(new InsertBeatStep(20)), Codes.BeatMapLocked);
        AssertRejected(r.Propose(new RemoveBeatStep(41)), Codes.BeatMapLocked);
    }

    [Fact]
    public void InsertMeasures_GoBeforeTheBar_AtItsSpacing_TheChartMovesWithIt_AndUndoPutsItBack()
    {
        var r = new Rig();
        var before = r.State();
        var beats = r.F.Project.Beats.Count;
        var expected = r.Expected(p =>
            ChartProjectPositions.ShiftFromBeat(p, 8, TempoMapBeats.InsertMeasuresBefore(p, 8, 2, TempoMapBeats.BarTempo(p, 8))));

        r.Apply(new InsertMeasuresStep(3, 2));

        Assert.Equal(beats + 8, r.F.Project.Beats.Count);
        Assert.Equal(Grid(expected), Grid(r.F.Project));
        Assert.Equal(Positions(expected), Positions(r.F.Project));
        r.History.Undo();
        Assert.Equal(before, r.State());
    }

    [Fact]
    public void RemoveMeasures_RemovesTheirBeats_TheBarsAroundKeepTheirLength_AndUndoPutsItBack()
    {
        var r = new Rig();
        var before = r.State();
        var beats = r.F.Project.Beats.Count;

        r.Apply(new RemoveMeasuresStep(10, 11));

        Assert.Equal(beats - 8, r.F.Project.Beats.Count);
        Assert.All(r.F.Project.Beats.Take(r.F.Project.Beats.Count - 1), b => Assert.Equal(4, b.BeatsInMeasure));
        Assert.Equal(10, r.F.Project.Beats.Count(b => b.IsMeasure));
        r.History.Undo();
        Assert.Equal(before, r.State());

        AssertRejected(r.Propose(new RemoveMeasuresStep(1, 12)), Codes.StepFailed);
        AssertRejected(r.Propose(new RemoveMeasuresStep(5, 4)), Codes.StepFailed);
        AssertRejected(r.Propose(new InsertMeasuresStep(3, 0)), Codes.Malformed);
        AssertRejected(r.Propose(new InsertMeasuresStep(99, 1)), Codes.StepFailed);
    }

    [Fact]
    public void SquashLevels_FoldsEveryLevelIntoOne_AndUndoBringsThemBack()
    {
        var r = new Rig();
        AddEasierLevel(r.F);
        var before = r.State();

        r.Apply(new SquashLevelsStep(r.Lead));

        Assert.Single(r.F.Arrangement.Levels);
        r.History.Undo();
        Assert.Equal(before, r.State());

        r.History.Clear();
        r.Apply(new SquashLevelsStep(r.Lead));
        AssertRejected(r.Propose(new SquashLevelsStep(r.Lead)), Codes.NoChange);
        AssertRejected(r.Propose(new SquashLevelsStep(new ChartArrangementTarget(0, "Bass"))), Codes.UnknownArrangement);
    }

    [Fact]
    public void CopyLevel_ReplacesTheTargetWithACopy_ItKeepsItsDifficulty_AndUndoPutsItBack()
    {
        var r = new Rig();
        AddEasierLevel(r.F);
        var before = r.State();
        var hardest = r.F.Arrangement.Levels[1];

        r.Apply(new CopyLevelStep(r.Lead, 1, 0));

        var copy = r.F.Arrangement.Levels[0];
        Assert.Equal(0, copy.DifficultyIndex);
        Assert.Equal(hardest.Notes.Select(n => (n.Position, n.Fret)), copy.Notes.Select(n => (n.Position, n.Fret)));
        Assert.Equal(hardest.Chords.Select(c => (c.Position, c.TemplateId)), copy.Chords.Select(c => (c.Position, c.TemplateId)));
        Assert.DoesNotContain(copy.Notes, n => hardest.Notes.Contains(n));
        r.History.Undo();
        Assert.Equal(before, r.State());

        AssertRejected(r.Propose(new CopyLevelStep(r.Lead, 1, 1)), Codes.NoChange);
        AssertRejected(r.Propose(new CopyLevelStep(r.Lead, 1, 2)), Codes.StepFailed);
    }

    /// <summary>#1519: Anchor every measure as a step, over the whole song or a range; only the anchor flags change.</summary>
    [Theory]
    [InlineData(null, null, new[] { 0, 4, 8, 12, 16, 20, 22, 24, 28, 32, 36, 40, 44 })]
    [InlineData(3, 5, new[] { 8, 12, 16, 22 })]
    public void AnchorMeasures_AnchorsTheBarLines_KeepsOtherAnchors_AndIsOneUndoStep(int? from, int? to, int[] anchors)
    {
        var r = new Rig();
        r.F.Project.Beats[22].IsAnchor = true;
        var before = r.State();
        var times = r.F.Project.Beats.Select(b => (b.Time, b.Bpm)).ToList();

        r.Apply(new AnchorMeasuresStep(from, to));

        Assert.Equal(anchors, Anchors(r.F.Project));
        Assert.Equal(times, r.F.Project.Beats.Select(b => (b.Time, b.Bpm)));
        r.History.Undo();
        Assert.Equal(before, r.State());
    }

    /// <summary>#1519: Remove all anchors as a step, over the whole song or a range; only the anchor flags change.</summary>
    [Theory]
    [InlineData(null, null, new int[0])]
    [InlineData(5, 6, new[] { 6, 8, 29 })]
    public void ClearAnchors_ClearsTheFlags_AndIsOneUndoStep(int? from, int? to, int[] anchors)
    {
        var r = new Rig();
        foreach (var beat in new[] { 6, 8, 16, 22, 29 }) r.F.Project.Beats[beat].IsAnchor = true;
        var before = r.State();
        var times = r.F.Project.Beats.Select(b => (b.Time, b.Bpm)).ToList();

        r.Apply(new ClearAnchorsStep(from, to));

        Assert.Equal(anchors, Anchors(r.F.Project));
        Assert.Equal(times, r.F.Project.Beats.Select(b => (b.Time, b.Bpm)));
        r.History.Undo();
        Assert.Equal(before, r.State());
    }

    [Fact]
    public void AnchorSteps_RefuseABadRange_NoChange_AndALockedBeatMap()
    {
        var r = new Rig();

        AssertRejected(r.Propose(new ClearAnchorsStep()), Codes.NoChange);
        AssertRejected(r.Propose(new AnchorMeasuresStep(4, 2)), Codes.StepFailed);
        AssertRejected(r.Propose(new ClearAnchorsStep(1, 99)), Codes.StepFailed);
        r.F.Project.IsBeatMapLocked = true;
        AssertRejected(r.Propose(new AnchorMeasuresStep()), Codes.BeatMapLocked);
    }

    private static int[] Anchors(ChartProject project) =>
        [.. project.Beats.Select((b, i) => (b, i)).Where(x => x.b.IsAnchor).Select(x => x.i)];

    [Fact]
    public void EveryBeatAndLevelStep_IsOnTheDefaultList()
    {
        Type[] steps =
        [
            typeof(MoveBeatStep), typeof(SetBeatStep), typeof(TempoRampStep), typeof(InsertBeatStep), typeof(RemoveBeatStep), typeof(InsertMeasuresStep),
            typeof(RemoveMeasuresStep), typeof(AnchorMeasuresStep), typeof(ClearAnchorsStep), typeof(SquashLevelsStep), typeof(CopyLevelStep)
        ];
        Assert.All(steps, s => Assert.Contains(s, ChartOperationRegistry.Default.StepTypes));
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

    // An easier level under the fixture's: the first four notes and its anchors; the fixture's level becomes difficulty 1.
    private static void AddEasierLevel(ChartProposalFixture f)
    {
        f.Level.DifficultyIndex = 1;
        var easier = new ChartLevel { DifficultyIndex = 0 };
        foreach (var note in f.Level.Notes.Take(4)) easier.Notes.Add(new GuitarNote { Position = note.Position, StringIndex = note.StringIndex, Fret = note.Fret });
        foreach (var anchor in f.Level.Anchors) easier.Anchors.Add(new FretAnchor(anchor.Position, anchor.Fret, anchor.Width));
        f.Arrangement.Levels.Insert(0, easier);
    }
}
