using DotCharter.Tests.Services.Editing.HandShapes;

namespace DotCharter.Tests.Services.Editing.Validation;

/// <summary>
///     #1067: the D15 and D90 checks follow the minimum note distance setting alone, and their
///     Findings fixes trim to the very gap the finding was judged by, so a fix never leaves the
///     finding behind. A trim that would leave a sustain under 5 ms removes it instead, so the fix
///     never trades its finding for a D91.
/// </summary>
public sealed class SpacingSettingFixTests
{
    /// <summary>1/16 of a 4/4 measure: a quarter beat, four times the default gap.</summary>
    private static AppConfig SixteenthOfAMeasure() =>
        new() { MinNoteDistanceMode = MinNoteDistanceMode.MeasureFraction, MinNoteDistanceDivisor = 16 };

    private static List<BeatMarker> Beats(double bpm) =>
    [
        .. Enumerable.Range(0, 32).Select(i =>
            new BeatMarker { Time = i * 60000.0 / bpm, Bpm = bpm, IsMeasure = i % 4 == 0, BeatsInMeasure = 4 })
    ];

    private static FractionalPosition At(int numerator, int denominator) => new(0, new Fraction(numerator, denominator));

    private static List<ArrangementIssue> Validate(Arrangement arr, IList<BeatMarker> beats, AppConfig config) =>
    [
        .. new ArrangementValidationService(new FakeAppLogger(),
                ArrangementValidationService.DefaultRules(new FakeConfigurationService { AppConfig = config }))
            .Validate(arr, beats, null)
    ];

    private static Chord Chord(FractionalPosition position, FractionalPosition sustain, int low, int high) =>
        new()
        {
            Position = position,
            ChordNotes =
            {
                new ChordNote { StringIndex = 3, Fret = low, Sustain = sustain },
                new ChordNote { StringIndex = 4, Fret = high, Sustain = sustain }
            }
        };

    [Fact]
    public void TheHandShapeFix_TrimsToTheSettingTheFindingUsed_SoTheFindingIsGone()
    {
        var project = HandShapeGapFixTests.HeldChord();
        var arr = project.Arrangements[0];
        var level = arr.Levels[0];
        var config = SixteenthOfAMeasure();
        var issue = Assert.Single(Validate(arr, project.Beats, config), i => i.Type == ArrangementIssueType.HandShapeGap);
        Assert.Contains("at least 1/16 measure earlier (your minimum note distance setting)", issue.Message);

        ChartSpacingFix.For(level, issue, project.Beats)!.Execute();

        Assert.Equal(At(31, 4), issue.HandShape!.EndPosition);
        Assert.DoesNotContain(Validate(arr, project.Beats, config), i => i.Type == ArrangementIssueType.HandShapeGap);
    }

    [Fact]
    public void TheSustainFix_TrimsToTheSettingTheFindingUsed_SoTheFindingIsGone()
    {
        var arr = ChordHandShapePlannerTests.Arr();
        var level = arr.Levels[0];
        var beats = Beats(120);
        var held = new GuitarNote { Position = At(0, 1), StringIndex = 1, Fret = 5, Sustain = At(7, 8) };
        level.Notes.Add(held);
        level.Notes.Add(new GuitarNote { Position = At(1, 1), StringIndex = 3, Fret = 5 });
        var config = SixteenthOfAMeasure();
        var issue = Assert.Single(Validate(arr, beats, config), i => i.Type == ArrangementIssueType.SustainTooCloseToNext);
        Assert.Contains("at least 1/16 measure earlier (your minimum note distance setting)", issue.Message);

        ChartSpacingFix.For(level, issue, beats)!.Execute();

        Assert.Equal(At(3, 4), held.Sustain);
        Assert.DoesNotContain(Validate(arr, beats, config), i => i.Type == ArrangementIssueType.SustainTooCloseToNext);
    }

    /// <summary>
    ///     At 240 BPM a beat is 250 ms. A chord near the end of a shape rings into it; trimming the
    ///     shape to 1/16 beat before the next chord would leave that chord 1/64 beat (3.9 ms) of
    ///     sustain, so the fix removes it instead and no D91 appears.
    /// </summary>
    [Fact]
    public void AShapeTrimThatWouldLeaveASustainUnder5Ms_RemovesItInstead()
    {
        var arr = ChordHandShapePlannerTests.Arr();
        arr.ChordTemplates.Add(new ChordTemplate { Id = 0, Name = "A", Frets = { [3] = 9, [4] = 11 } });
        arr.ChordTemplates.Add(new ChordTemplate { Id = 1, Name = "B", Frets = { [3] = 11, [4] = 13 } });
        var level = arr.Levels[0];
        var beats = Beats(240);
        var config = new AppConfig();
        var late = Chord(At(123, 64), At(1, 32), 9, 11);
        level.Chords.Add(Chord(At(1, 1), FractionalPosition.Zero, 9, 11));
        level.Chords.Add(late);
        level.Chords.Add(Chord(At(2, 1), FractionalPosition.Zero, 11, 13));
        level.HandShapes.Add(new HandShape { Position = At(1, 1), EndPosition = At(2, 1), TemplateId = 0 });
        level.HandShapes.Add(new HandShape { Position = At(2, 1), EndPosition = At(3, 1), TemplateId = 1 });
        var issue = Assert.Single(Validate(arr, beats, config), i => i.Type == ArrangementIssueType.HandShapeGap);

        ChartSpacingFix.For(level, issue, beats)!.Execute();

        Assert.Equal(At(31, 16), issue.HandShape!.EndPosition);
        Assert.All(late.ChordNotes, n => Assert.Equal(FractionalPosition.Zero, n.Sustain));
        var after = Validate(arr, beats, config);
        Assert.DoesNotContain(after, i => i.Type is ArrangementIssueType.SustainUnderFiveMs or ArrangementIssueType.HandShapeGap);
    }
}
