using DotCharter.Services.Editing.ChordShapes;
using DotCharter.Services.Editing.Maintenance;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Editing.Quality;
using DotCharter.Tests.Services.Editing.HandShapes;
using DotCharter.Tests.Services.Editing.Proposals;

namespace DotCharter.Tests.Services.Editing.Validation;

/// <summary>
///     #1874: the nine findings PR #1873 left without a fix (D20, D128, I21, I33, L06, D11, I26, D84, D119) each get one
///     (<see cref="MechanicalFixes" />, <see cref="ChordGripFixes" />, <see cref="StructureFixes" />). For each: the finding
///     is raised, the Issues tab's default fix clears it as one undo step, no finding appears that was not there before,
///     the edit is the one named, and undo brings the finding back. MCP's <c>fixChart</c> step runs them too.
/// </summary>
public sealed class GripAndStructureFixesTests
{
    private static readonly (int, int)[] G5 = [(0, 3), (1, 5), (2, 5)];
    private readonly List<BeatMarker> _beats = [.. Enumerable.Range(0, 16).Select(i => new BeatMarker { Time = i * 500.0, Bpm = 120 })];

    [Fact]
    public void D20_MakesTheToneTheStartingTone_AndRemovesTheChange()
    {
        var arrangement = WithNotes();
        arrangement.StartingTone = "Clean";
        var later = new ToneChange { Position = new FractionalPosition(4), ToneName = "Clean" };
        arrangement.ToneChanges.Add(new ToneChange { Position = new FractionalPosition(1), ToneName = "Lead" });
        arrangement.ToneChanges.Add(later);
        var last = new ToneChange { Position = new FractionalPosition(6), ToneName = "Lead" };
        arrangement.ToneChanges.Add(last);

        FixClears(arrangement, ArrangementIssueType.ToneChangeBeforeFirstNote);

        Assert.Equal("Lead", arrangement.StartingTone);
        Assert.Equal([later, last], arrangement.ToneChanges);
    }

    [Fact]
    public void D20_AChangeAnotherOneOverridesBeforeTheFirstNote_IsOnlyRemoved()
    {
        var arrangement = WithNotes();
        arrangement.StartingTone = "Clean";
        var early = new ToneChange { Position = new FractionalPosition(0, new Fraction(1, 2)), ToneName = "Lead" };
        arrangement.ToneChanges.Add(early);
        arrangement.ToneChanges.Add(new ToneChange { Position = new FractionalPosition(1), ToneName = "Crunch" });
        var issue = Assert.Single(Of(arrangement, ArrangementIssueType.ToneChangeBeforeFirstNote), i => i.TimeMs < 500);

        Fix(arrangement, issue).Execute();

        Assert.Equal("Clean", arrangement.StartingTone);
        Assert.DoesNotContain(early, arrangement.ToneChanges);
        Assert.Single(arrangement.ToneChanges);
    }

    [Fact]
    public void D128_MovesTheLateShiftOntoTheFirstNoteThatNeedsIt()
    {
        var arrangement = Arrangement();
        var level = arrangement.Levels[0];
        foreach (var (beat, fret) in new[] { (1, 1), (2, 2), (3, 8), (4, 8) })
            level.Notes.Add(new GuitarNote { Position = new FractionalPosition(beat), Fret = fret });
        level.Anchors.Add(new FretAnchor(new FractionalPosition(0), 1));
        var late = new FretAnchor(new FractionalPosition(4), 7);
        level.Anchors.Add(late);

        FixClears(arrangement, ArrangementIssueType.FhpShiftLate);

        Assert.Equal(new FractionalPosition(3), late.Position);
        Assert.Equal(7, late.Fret);
        Assert.Equal(2, level.Anchors.Count);
    }

    [Fact]
    public void I21_SplitsTheHandShapeAtThePhraseStart()
    {
        var arrangement = Arrangement();
        arrangement.ChordTemplates.Add(G5Template());
        var level = arrangement.Levels[0];
        level.Chords.Add(Chord(1));
        level.Chords.Add(Chord(2));
        level.HandShapes.Add(new HandShape { Position = new FractionalPosition(1), EndPosition = new FractionalPosition(3), TemplateId = 0 });
        level.Anchors.Add(new FretAnchor(new FractionalPosition(1), 3));
        level.Anchors.Add(new FretAnchor(new FractionalPosition(2), 3));
        arrangement.EventPoints.Add(new EventPoint { Position = new FractionalPosition(0), Phrase = "intro" });
        arrangement.EventPoints.Add(new EventPoint { Position = new FractionalPosition(2), Phrase = "verse" });

        FixClears(arrangement, ArrangementIssueType.AnchorInsideHandShapeAtPhraseBoundary);

        var shapes = level.HandShapes.OrderBy(h => h.Position).ToList();
        Assert.Equal(2, shapes.Count);
        Assert.True(shapes[0].EndPosition <= new FractionalPosition(2));
        Assert.Equal(new FractionalPosition(2), shapes[1].Position);
        Assert.Equal(new FractionalPosition(3), shapes[1].EndPosition);
        Assert.Equal(2, level.Anchors.Count);
    }

    [Fact]
    public void I33_ShowsTheChordNotes_AndKeepsTheLink()
    {
        var arrangement = Arrangement();
        arrangement.ChordTemplates.Add(G5Template());
        var level = arrangement.Levels[0];
        var chord = Chord(1, sustain: 1);
        chord.ForceNoNotes = true;
        chord.ChordNotes[0].LinkNext = true;
        level.Chords.Add(chord);
        level.Notes.Add(new GuitarNote { Position = new FractionalPosition(2), StringIndex = 0, Fret = 3 });
        level.HandShapes.Add(new HandShape { Position = new FractionalPosition(1), EndPosition = new FractionalPosition(2), TemplateId = 0 });

        FixClears(arrangement, ArrangementIssueType.MissingLinkNextChordNotes);

        Assert.False(chord.ForceNoNotes);
        Assert.True(chord.ChordNotes[0].LinkNext);
    }

    [Fact]
    public void L06_TakesTheFingerOffTheOpenString_Only()
    {
        var arrangement = Arrangement();
        var template = new ChordTemplate { Id = 0, Name = "E5", Frets = { [0] = 0, [1] = 2, [2] = 2 }, Fingers = { [0] = 1, [1] = 2, [2] = 3 } };
        arrangement.ChordTemplates.Add(template);
        var level = arrangement.Levels[0];
        var chord = ChordHandShapePlannerTests.Chord(1, 0, (0, 0), (1, 2), (2, 2));
        chord.TemplateId = 0;
        level.Chords.Add(chord);
        level.HandShapes.Add(new HandShape { Position = new FractionalPosition(1), EndPosition = new FractionalPosition(2), TemplateId = 0 });

        FixClears(arrangement, ArrangementIssueType.FingerSetForOpenString);

        Assert.Equal(-1, template.GetFinger(0));
        Assert.Equal(2, template.GetFinger(1));
        Assert.Equal(3, template.GetFinger(2));
        Assert.Equal(0, template.Frets[0]);
    }

    [Fact]
    public void D11_AddsTheHandShapeGenerateWouldAdd_ForThatChordOnly()
    {
        var arrangement = Arrangement();
        var level = arrangement.Levels[0];
        var covered = new HandShape { Position = new FractionalPosition(0), EndPosition = new FractionalPosition(2) };
        level.HandShapes.Add(covered);
        level.Chords.Add(ChordHandShapePlannerTests.Chord(2, 0, G5));

        FixClears(arrangement, ArrangementIssueType.ChordOutsideHandShape);

        Assert.Equal(2, level.HandShapes.Count);
        Assert.Equal(new FractionalPosition(0), covered.Position);
        Assert.True(covered.EndPosition < new FractionalPosition(2));
        Assert.True(covered.EndPosition > new FractionalPosition(1));
        Assert.Contains(level.HandShapes, h => h.Position == new FractionalPosition(2));
    }

    [Fact]
    public void I26_AddsTheEndPhraseWhereTheExportPutsIt()
    {
        var arrangement = WithNotes();
        arrangement.EventPoints.Add(new EventPoint { Position = new FractionalPosition(0), Phrase = "intro" });
        arrangement.EventPoints.Add(new EventPoint { Position = new FractionalPosition(1), Phrase = "verse" });

        FixClears(arrangement, ArrangementIssueType.NoEndPhrase);

        var end = Assert.Single(arrangement.EventPoints, p => p.Phrase == "END");
        Assert.Equal(new FractionalPosition(6), end.Position);
        Assert.Equal(3, arrangement.EventPoints.Count);
    }

    [Fact]
    public void D84_ClearsTheSecondNoguitarSection_AndKeepsItsPhrase()
    {
        var arrangement = WithNotes();
        arrangement.EventPoints.Add(new EventPoint { Position = new FractionalPosition(0), Phrase = "noguitar", Section = "noguitar" });
        var second = new EventPoint { Position = new FractionalPosition(1), Phrase = "noguitar", Section = "noguitar" };
        arrangement.EventPoints.Add(second);
        arrangement.EventPoints.Add(new EventPoint { Position = new FractionalPosition(2), Phrase = "verse", Section = "verse" });

        FixClears(arrangement, ArrangementIssueType.NoGuitarSectionSplit);

        Assert.Equal("", second.Section);
        Assert.Equal("noguitar", second.Phrase);
        Assert.Equal(3, arrangement.EventPoints.Count);
    }

    [Fact]
    public void D119_RenamesTheSilentSectionNoguitar()
    {
        var arrangement = WithNotes();
        arrangement.EventPoints.Add(new EventPoint { Position = new FractionalPosition(0), Phrase = "verse", Section = "verse" });
        var outro = new EventPoint { Position = new FractionalPosition(6), Phrase = "outro", Section = "outro" };
        arrangement.EventPoints.Add(outro);
        var config = new FakeConfigurationService();
        config.AppConfig.ChartingRules = new() { EmptySectionIsNoguitar = true };

        FixClears(arrangement, ArrangementIssueType.RuleEmptySectionNotNoguitar, new ArrangementValidationService(new FakeAppLogger(), ArrangementValidationService.DefaultRules(config), config));

        Assert.Equal("noguitar", outro.Section);
        Assert.Equal("outro", outro.Phrase);
    }

    [Fact]
    public void McpFixChart_RunsTheIssuesTabsFixes()
    {
        var (project, arrangement) = TwoFindingProject();
        var step = new FixChartStep(FixChartGroups.Errors, new AppConfig(), 0, new ChartQualityReporter(Rules()));

        var plan = new FixChartStepPlanner(FixedChordNamingPolicy.Default).Plan(project, step);
        Assert.NotNull(plan.Action);
        plan.Action.Execute();

        Assert.Empty(Of(arrangement, ArrangementIssueType.ToneChangeBeforeFirstNote));
        Assert.Empty(Of(arrangement, ArrangementIssueType.NoGuitarSectionSplit));
        Assert.Equal("Lead", arrangement.StartingTone);
    }

    [Fact]
    public void McpFixChartBoth_AddsTheEndPhrase_AndImproveChartGrowsNoShapeAcrossIt()
    {
        var project = new ChartProposalFixture().Project;
        var rules = Rules();
        var step = new FixChartStep(FixChartGroups.Both, new AppConfig(), 0, new ChartQualityReporter(rules));

        new FixChartStepPlanner(FixedChordNamingPolicy.Default).Plan(project, step).Action!.Execute();

        var arrangement = project.Arrangements[0];
        var end = Assert.Single(PhraseMarkers.All(arrangement), p => p.Name == "END");
        Assert.All(arrangement.Levels.SelectMany(l => l.HandShapes), h => Assert.True(h.EndPosition <= end.Position || h.Position >= end.Position));
        Assert.DoesNotContain(rules.Validate(arrangement, project.Beats, null, project),
            i => i.Type is ArrangementIssueType.HandShapeCrossesBoundary or ArrangementIssueType.NoEndPhrase);
    }

    [Fact]
    public void McpFixChart_WithoutTheChecks_LeavesTheFindings()
    {
        var (project, arrangement) = TwoFindingProject();

        var plan = new FixChartStepPlanner(FixedChordNamingPolicy.Default).Plan(project, new FixChartStep(FixChartGroups.Errors, new AppConfig(), 0));
        plan.Action?.Execute();

        Assert.NotEmpty(Of(arrangement, ArrangementIssueType.ToneChangeBeforeFirstNote));
    }

    [Fact]
    public void FixChartsFindingPass_LeavesAFixThatRaisesANewFinding()
    {
        // Fixing this D20 leaves one tone change, which raises "changes tone only once": the pass undoes it.
        var arrangement = WithNotes();
        arrangement.StartingTone = "Clean";
        arrangement.ToneChanges.Add(new ToneChange { Position = new FractionalPosition(1), ToneName = "Lead" });
        arrangement.ToneChanges.Add(new ToneChange { Position = new FractionalPosition(4), ToneName = "Clean" });
        var project = new ChartProject();
        foreach (var beat in _beats) project.Beats.Add(beat);
        project.Arrangements.Add(arrangement);
        Assert.Empty(Of(arrangement, ArrangementIssueType.SingleToneChange));

        new FindingFixPass(Rules(), FixedChordNamingPolicy.Default).Run(project, 0);

        Assert.Single(Of(arrangement, ArrangementIssueType.ToneChangeBeforeFirstNote));
        Assert.Empty(Of(arrangement, ArrangementIssueType.SingleToneChange));
        Assert.Equal("Clean", arrangement.StartingTone);
        Assert.Equal(2, arrangement.ToneChanges.Count);
    }

    private (ChartProject Project, Arrangement Arrangement) TwoFindingProject()
    {
        var arrangement = WithNotes();
        arrangement.StartingTone = "Clean";
        arrangement.ToneChanges.Add(new ToneChange { Position = new FractionalPosition(1), ToneName = "Lead" });
        arrangement.EventPoints.Add(new EventPoint { Position = new FractionalPosition(0), Phrase = "noguitar", Section = "noguitar" });
        arrangement.EventPoints.Add(new EventPoint { Position = new FractionalPosition(1), Phrase = "noguitar", Section = "noguitar" });
        arrangement.EventPoints.Add(new EventPoint { Position = new FractionalPosition(2), Phrase = "verse", Section = "verse" });
        var project = new ChartProject();
        foreach (var beat in _beats) project.Beats.Add(beat);
        project.Arrangements.Add(arrangement);
        Assert.NotEmpty(Of(arrangement, ArrangementIssueType.ToneChangeBeforeFirstNote));
        Assert.NotEmpty(Of(arrangement, ArrangementIssueType.NoGuitarSectionSplit));
        return (project, arrangement);
    }

    // Raised -> fixed as one undo step -> gone, with no finding that was not there before; undo brings it back.
    private void FixClears(Arrangement arrangement, ArrangementIssueType type, ArrangementValidationService? rules = null)
    {
        rules ??= Rules();
        var before = rules.Validate(arrangement, _beats).ToList();
        var issue = Assert.Single(before, i => i.Type == type);
        var level = arrangement.Levels.FirstOrDefault(l => issue.Anchor is { } a && l.Anchors.Contains(a)) ?? arrangement.Levels[0];
        var history = new HistoryService(new FakeAppLogger());

        Assert.True(IssueFixPlanner.CanOffer(FixedChordNamingPolicy.Default, issue, arrangement, level, _beats));
        Assert.True(history.Do(Assert.IsAssignableFrom<IChartAction>(
            IssueFixPlanner.Default(FixedChordNamingPolicy.Default, issue, arrangement, level, _beats))));

        var after = rules.Validate(arrangement, _beats).ToList();
        Assert.DoesNotContain(after, i => i.Type == type);
        var known = before.Select(i => (i.Type, i.MessageKey)).ToHashSet();
        Assert.All(after, i => Assert.Contains((i.Type, i.MessageKey), known));
        history.Undo();
        Assert.Contains(rules.Validate(arrangement, _beats), i => i.Type == type);
        history.Redo();
    }

    private IChartAction Fix(Arrangement arrangement, ArrangementIssue issue) =>
        Assert.IsAssignableFrom<IChartAction>(IssueFixPlanner.Default(FixedChordNamingPolicy.Default, issue, arrangement, arrangement.Levels[0], _beats));

    private List<ArrangementIssue> Of(Arrangement arrangement, ArrangementIssueType type) =>
        [.. Rules().Validate(arrangement, _beats).Where(i => i.Type == type)];

    private static ArrangementValidationService Rules() => new(new FakeAppLogger());

    private static Arrangement Arrangement() => ChordHandShapePlannerTests.Arr();

    private static Arrangement WithNotes()
    {
        var arrangement = Arrangement();
        arrangement.Levels[0].Notes.Add(new GuitarNote { Position = new FractionalPosition(2), Fret = 5 });
        arrangement.Levels[0].Notes.Add(new GuitarNote { Position = new FractionalPosition(5), Fret = 5 });
        return arrangement;
    }

    private static ChordTemplate G5Template() =>
        new() { Id = 0, Name = "G5", Frets = { [0] = 3, [1] = 5, [2] = 5 }, Fingers = { [0] = 1, [1] = 3, [2] = 4 } };

    private static Chord Chord(int beat, int sustain = 0)
    {
        var chord = ChordHandShapePlannerTests.Chord(beat, sustain, G5);
        chord.TemplateId = 0;
        return chord;
    }
}
