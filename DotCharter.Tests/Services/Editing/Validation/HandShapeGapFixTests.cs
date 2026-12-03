using DotCharter.Core.Linking;
using DotCharter.Tests.Services.Editing.HandShapes;

namespace DotCharter.Tests.Services.Editing.Validation;

/// <summary>
///     The D15 fix (#1067): a hand shape that runs right up to the next shape is trimmed by the gap
///     alone, on the level it edits, and never cut back past a note or chord it covered. The Findings
///     panel's fix (<c>ChartSpacingFix</c>) also trims the sustains that would ring past the new end,
///     in the same undo step; Tools ▸ Improve Chart does the same and settles after one run.
///     The grid is 120 BPM in 4/4.
/// </summary>
public sealed class HandShapeGapFixTests
{
    /// <summary>
    ///     The owner's layout: a run of one repeated double stop under one shape over beats 4-8, the next
    ///     shape right after, on three levels (halves, quarters and eighths). Every chord's sustain runs
    ///     up to the next chord.
    /// </summary>
    internal static ChartProject RepeatedChords()
    {
        var project = Project();
        var arr = ChordHandShapePlannerTests.Arr(3);
        AddTemplates(arr);
        double[] steps = [2, 1, 0.5];
        for (var l = 0; l < 3; l++)
        {
            var level = arr.Levels[l];
            for (var b = 4.0; b < 8; b += steps[l]) level.Chords.Add(Chord(b, steps[l], 0, 9, 11));
            for (var b = 8.0; b < 12; b += steps[l]) level.Chords.Add(Chord(b, steps[l], 1, 11, 13));
            level.HandShapes.Add(new HandShape { Position = Pos(4), EndPosition = Pos(8), TemplateId = 0 });
            level.HandShapes.Add(new HandShape { Position = Pos(8), EndPosition = Pos(12), TemplateId = 1 });
        }

        project.Arrangements.Add(arr);
        return project;
    }

    /// <summary>The issue's own case: one chord held up to the next chord, which opens the next shape.</summary>
    internal static ChartProject HeldChord()
    {
        var project = Project();
        var arr = ChordHandShapePlannerTests.Arr();
        AddTemplates(arr);
        var level = arr.Levels[0];
        level.Chords.Add(Chord(4, 4, 0, 9, 11));
        level.Chords.Add(Chord(8, 2, 1, 11, 13));
        level.HandShapes.Add(new HandShape { Position = Pos(4), EndPosition = Pos(8), TemplateId = 0 });
        level.HandShapes.Add(new HandShape { Position = Pos(8), EndPosition = Pos(10), TemplateId = 1 });
        project.Arrangements.Add(arr);
        return project;
    }

    private static ChartProject Project()
    {
        var project = new ChartProject();
        for (var i = 0; i < 32; i++)
            project.Beats.Add(new BeatMarker { Time = i * 500.0, Bpm = 120, IsMeasure = i % 4 == 0, BeatsInMeasure = 4 });
        return project;
    }

    private static void AddTemplates(Arrangement arr)
    {
        arr.ChordTemplates.Add(new ChordTemplate { Id = 0, Name = "A", Frets = { [3] = 9, [4] = 11 } });
        arr.ChordTemplates.Add(new ChordTemplate { Id = 1, Name = "B", Frets = { [3] = 11, [4] = 13 } });
    }

    private static Chord Chord(double beat, double sustain, int template, int low, int high)
    {
        var chord = ChordHandShapePlannerTests.Chord(beat, sustain, (3, low), (4, high));
        chord.TemplateId = template;
        return chord;
    }

    private static FractionalPosition Pos(double beats) => ChordHandShapePlannerTests.Pos(beats);

    internal static IReadOnlyList<ArrangementIssue> Validate(ChartProject project) =>
        new ArrangementValidationService(new FakeAppLogger(), ArrangementValidationService.DefaultRules(new FakeConfigurationService()))
            .Validate(project.Arrangements[0], project.Beats, null, project);

    /// <summary>Every note and chord that sits inside a hand shape of its level.</summary>
    internal static HashSet<object> Covered(ChartProject project)
    {
        var covered = new HashSet<object>(ReferenceEqualityComparer.Instance);
        foreach (var level in project.Arrangements[0].Levels)
        {
            foreach (var note in level.Notes.Where(n => level.HandShapes.Any(h => h.Covers(n.Position)))) covered.Add(note);
            foreach (var chord in level.Chords.Where(c => level.HandShapes.Any(h => h.Covers(c.Position)))) covered.Add(chord);
        }

        return covered;
    }

    /// <summary>The level whose shapes hold <paramref name="shape" />.</summary>
    private static ChartLevel LevelOf(ChartProject project, HandShape shape) =>
        project.Arrangements[0].Levels.Single(l => l.HandShapes.Contains(shape));

    [Fact]
    public void TheFindingsFix_OnRepeatedChords_KeepsEveryChordInside_AndAddsNoFinding()
    {
        var project = RepeatedChords();
        var covered = Covered(project);
        var before = Validate(project);
        var issue = Assert.Single(before, i => i.Type == ArrangementIssueType.HandShapeGap);
        var level = LevelOf(project, issue.HandShape!);

        var fix = ChartSpacingFix.For(level, issue, project.Beats);
        Assert.NotNull(fix);
        fix.Execute();

        Assert.Equal(Pos(8) - SpacingGap.AppDefault.At(Pos(4), project.Beats), issue.HandShape!.EndPosition);
        Assert.Subset(Covered(project), covered);
        Assert.True(Validate(project).Count <= before.Count, "the fix raised new findings");
    }

    [Fact]
    public void TheFindingsFix_TrimsTheHeldSustain_InTheSameUndoStep()
    {
        var project = HeldChord();
        var level = project.Arrangements[0].Levels[0];
        var held = level.Chords[0];
        var before = Validate(project);
        var issue = Assert.Single(before, i => i.Type == ArrangementIssueType.HandShapeGap);

        var fix = ChartSpacingFix.For(level, issue, project.Beats)!;
        fix.Execute();

        Assert.Equal(issue.HandShape!.EndPosition, held.EndPosition);
        Assert.True(Validate(project).Count < before.Count, "the fix must leave fewer findings");
        fix.Undo();
        Assert.Equal(Pos(8), held.EndPosition);
        Assert.Equal(Pos(8), issue.HandShape.EndPosition);
    }

    [Fact]
    public void ImproveChart_OnRepeatedChords_KeepsEveryChordInside_AndSettlesInOneRun()
    {
        var project = RepeatedChords();
        var covered = Covered(project);
        var before = Validate(project).Count;
        var service = new ChartImprovementService(new FakeAppLogger());

        service.ImproveProject(project, new AppConfig(), 0);

        Assert.Subset(Covered(project), covered);
        Assert.DoesNotContain(Validate(project), i => i.Type is ArrangementIssueType.HandShapeGap or ArrangementIssueType.ChordOutsideHandShape);
        Assert.True(Validate(project).Count <= before, "Improve Chart raised new findings");
        var second = service.ImproveProject(project, new AppConfig(), 0);
        Assert.True(second.TotalChanges == 0, $"the second run still changed: {second.ToLogDetails()}");
    }

    [Fact]
    public void ImproveChart_OnAHeldChord_SettlesInOneRun()
    {
        var project = HeldChord();
        var service = new ChartImprovementService(new FakeAppLogger());

        service.ImproveProject(project, new AppConfig(), 0);
        var second = service.ImproveProject(project, new AppConfig(), 0);

        Assert.True(second.TotalChanges == 0, $"the second run still changed: {second.ToLogDetails()}");
        Assert.DoesNotContain(Validate(project), i => i.Type == ArrangementIssueType.HandShapeGap);
    }
}
