using DotCharter.UI.ViewModels.Editor.Inspector;
using DotCharter.Services.Editing.ChordShapes;

namespace DotCharter.Tests.Services.Editing.Validation;

/// <summary>
///     The Issues-tab fixes that edit the hand shape instead of the anchor: I20 with the anchor a rounding step before the
///     shape's end (the shape ends on the anchor, or splits there when a chord starts on it) and E06 with a hand shape
///     across the phrase start (the shape splits there and the anchor is stated again). Each chart has the finding; the fix clears it, adds no other finding, and one undo
///     puts the chart back.
/// </summary>
public sealed class HandShapeAnchorFixesTests
{
    private static readonly List<BeatMarker> Beats =
        [.. Enumerable.Range(0, 32).Select(i => new BeatMarker { Time = i * 500.0, Bpm = 120, IsMeasure = i % 4 == 0, BeatsInMeasure = 4 })];

    private static FractionalPosition At(int beat, int num = 0, int den = 1) =>
        num == 0 ? new FractionalPosition(beat) : new FractionalPosition(beat, new Fraction(num, den));

    private static (Arrangement Arrangement, ChartLevel Level) Chart()
    {
        var arrangement = new Arrangement { Name = "Lead", Tuning = ["E", "A", "D", "G", "B", "e"] };
        arrangement.EventPoints.Add(new EventPoint { Position = At(0), Phrase = "riff" });
        var level = new ChartLevel();
        arrangement.Levels.Add(level);
        return (arrangement, level);
    }

    private static Chord Dyad(int beat, int id, int lowFret)
    {
        var chord = new Chord { Position = At(beat), TemplateId = id };
        chord.ChordNotes.Add(new ChordNote { StringIndex = 2, Fret = lowFret });
        chord.ChordNotes.Add(new ChordNote { StringIndex = 3, Fret = lowFret + 2 });
        return chord;
    }

    private static ChordTemplate Grip(int id, int lowFret) => new()
    {
        Id = id, Name = "", Frets = new() { [2] = lowFret, [3] = lowFret + 2 }, Fingers = new() { [2] = 1, [3] = 3 }
    };

    private static List<ArrangementIssue> Validate(Arrangement arrangement) =>
        [.. new ArrangementValidationService(new FakeAppLogger()).Validate(arrangement, Beats)];

    private static string Bars(ChartLevel level) =>
        string.Join(";", level.HandShapes.OrderBy(h => h.Position).Select(h => $"{h.Position}-{h.EndPosition}:{h.TemplateId}"))
        + "|" + string.Join(";", level.Anchors.OrderBy(a => a.Position).Select(a => $"{a.Position}:{a.Fret}"));

    private static void FixClears(Arrangement arrangement, ChartLevel level, string code, Action<ChartLevel> after)
    {
        var before = Validate(arrangement);
        var finding = Assert.Single(before, i => i.Code == code);
        Assert.True(IssueFixPlanner.CanOffer(FixedChordNamingPolicy.Default, finding, arrangement, level, Beats));
        Assert.NotNull(IssueFixPreview.Of(FixedChordNamingPolicy.Default, finding, arrangement, level, Beats));
        var fix = IssueFixPlanner.Default(FixedChordNamingPolicy.Default, finding, arrangement, level, Beats);
        Assert.NotNull(fix);
        var chartBefore = Bars(level);
        var templatesBefore = arrangement.ChordTemplates.Count;

        fix.Execute();
        var fixedIssues = Validate(arrangement);
        Assert.DoesNotContain(fixedIssues, i => i.Code == code);
        foreach (var issue in fixedIssues) Assert.Contains(before, i => i.Code == issue.Code);
        after(level);

        fix.Undo();
        Assert.Equal(chartBefore, Bars(level));
        Assert.Equal(templatesBefore, arrangement.ChordTemplates.Count);
        Assert.Single(Validate(arrangement), i => i.Code == code);
    }

    // The hand shape 2-4 plays the 7th-fret dyad; the anchor for the 10th-fret note sits 1 ms before the shape's end.
    private static (Arrangement Arrangement, ChartLevel Level) AnchorJustBeforeShapeEnd()
    {
        var (arrangement, level) = Chart();
        arrangement.ChordTemplates.Add(Grip(0, 7));
        level.Anchors.Add(new FretAnchor(At(0), 7, 4));
        level.Anchors.Add(new FretAnchor(At(3, 499, 500), 10, 4));
        level.Chords.Add(Dyad(2, 0, 7));
        level.Chords.Add(Dyad(3, 0, 7));
        level.Notes.Add(new GuitarNote { Position = At(3, 499, 500), StringIndex = 2, Fret = 10 });
        level.Notes.Add(new GuitarNote { Position = At(5), StringIndex = 2, Fret = 11 });
        level.HandShapes.Add(new HandShape { TemplateId = 0, Position = At(2), EndPosition = At(4) });
        return (arrangement, level);
    }

    [Fact]
    public void I20_NearTheShapeEnd_TheShapeEndsOnTheAnchor()
    {
        var (arrangement, level) = AnchorJustBeforeShapeEnd();

        FixClears(arrangement, level, "I20", l =>
        {
            var shape = Assert.Single(l.HandShapes);
            Assert.True(shape.EndPosition > At(3) && shape.EndPosition < At(3, 499, 500), $"the shape ends at {shape.EndPosition}");
            Assert.Equal(0, shape.TemplateId);
            Assert.Contains(l.Anchors, a => a.Position == At(3, 499, 500) && a.Fret == 10);
        });
    }

    [Fact]
    public void I20_AChordOnTheAnchor_TheShapeSplitsThereAndTheChordKeepsItsOwnGrip()
    {
        var (arrangement, level) = Chart();
        arrangement.ChordTemplates.Add(Grip(0, 7));
        arrangement.ChordTemplates.Add(Grip(1, 10));
        level.Anchors.Add(new FretAnchor(At(0), 7, 4));
        level.Anchors.Add(new FretAnchor(At(3, 499, 500), 10, 4));
        level.Chords.Add(Dyad(2, 0, 7));
        level.Chords.Add(Dyad(3, 0, 7));
        var last = Dyad(3, 1, 10);
        last.Position = At(3, 499, 500);
        level.Chords.Add(last);
        level.HandShapes.Add(new HandShape { TemplateId = 0, Position = At(2), EndPosition = At(4) });

        FixClears(arrangement, level, "I20", l =>
        {
            Assert.Equal(2, l.HandShapes.Count);
            var head = l.HandShapes.Single(h => h.Position == At(2));
            Assert.True(head.EndPosition > At(3) && head.EndPosition < At(3, 499, 500), $"the head ends at {head.EndPosition}");
            Assert.Equal(0, head.TemplateId);
            var tail = l.HandShapes.Single(h => h.Position == At(3, 499, 500));
            Assert.Equal(At(4), tail.EndPosition);
            Assert.Equal(1, tail.TemplateId);
        });
    }

    [Fact]
    public void I20_TheTrimIsTheDefault_TheAnchorMoveStaysOnOfferAsTheAlternative()
    {
        var (arrangement, level) = Chart();
        arrangement.ChordTemplates.Add(Grip(0, 7));
        level.Anchors.Add(new FretAnchor(At(0), 5, 4));
        level.Anchors.Add(new FretAnchor(At(3), 7, 4));
        level.Notes.Add(new GuitarNote { Position = At(0), StringIndex = 2, Fret = 5 });
        level.Chords.Add(Dyad(2, 0, 7));
        level.HandShapes.Add(new HandShape { TemplateId = 0, Position = At(2), EndPosition = At(4) });

        var finding = Assert.Single(Validate(arrangement), i => i.Code == "I20");
        var preview = IssueFixPreview.Of(FixedChordNamingPolicy.Default, finding, arrangement, level, Beats);
        Assert.Equal("Inspector_IssueFix_TrimShapeToAnchor", preview?.Fix.Key);
        Assert.Equal("Inspector_IssueFix_AnchorToHandShape", preview?.Alternative?.Key);
        var move = IssueFixPlanner.Alternative(FixedChordNamingPolicy.Default, finding, arrangement, level, Beats);
        Assert.NotNull(move);
        move.Execute();
        Assert.Contains(level.Anchors, a => a.Position == At(2) && a.Fret == 7);
        Assert.Equal(At(4), Assert.Single(level.HandShapes).EndPosition);
        move.Undo();

        // The Issues tab offers the same pair: Fix trims, the second button moves the anchor (one undo step).
        var history = new HistoryService(new FakeAppLogger());
        var vm = new IssueFixViewModel(history, FakeLocalization.English(), FixedChordNamingPolicy.Default);
        vm.Offer(finding, arrangement, level, Beats);
        Assert.True(vm.HasAlternative);
        Assert.Equal("End the hand shape on the anchor", vm.DefaultLabel);
        Assert.Equal("Move the anchor out of the hand shape", vm.AlternativeLabel);
        vm.ApplyAlternativeCommand.Execute(null);
        Assert.Contains(level.Anchors, a => a.Position == At(2) && a.Fret == 7);
        history.Undo();
        Assert.DoesNotContain(level.Anchors, a => a.Position == At(2));
    }

    [Fact]
    public void E06_AShapeAcrossThePhraseStart_SplitsThereAndTheAnchorIsStatedAgain()
    {
        var (arrangement, level) = Chart();
        arrangement.EventPoints.Add(new EventPoint { Position = At(8), Phrase = "riff2" });
        arrangement.ChordTemplates.Add(Grip(0, 5));
        level.Anchors.Add(new FretAnchor(At(0), 5, 4));
        level.Chords.Add(Dyad(1, 0, 5));
        level.Chords.Add(Dyad(6, 0, 5));
        level.Chords.Add(Dyad(9, 0, 5));
        level.HandShapes.Add(new HandShape { TemplateId = 0, Position = At(1), EndPosition = At(2) });
        level.HandShapes.Add(new HandShape { TemplateId = 0, Position = At(6), EndPosition = At(10) });

        FixClears(arrangement, level, "E06", l =>
        {
            Assert.Contains(l.HandShapes, h => h.Position == At(6) && h.EndPosition == At(8) && h.TemplateId == 0);
            Assert.Contains(l.HandShapes, h => h.Position == At(8) && h.EndPosition == At(10) && h.TemplateId == 0);
            Assert.Contains(l.Anchors, a => a.Position == At(8) && a.Fret == 5);
        });
    }

    [Fact]
    public void E06_NoSplit_WhenThePartBeforeThePhraseStartPlaysNothing()
    {
        var (arrangement, level) = Chart();
        arrangement.EventPoints.Add(new EventPoint { Position = At(8), Phrase = "riff2" });
        arrangement.ChordTemplates.Add(Grip(0, 5));
        level.Anchors.Add(new FretAnchor(At(0), 5, 4));
        level.Chords.Add(Dyad(1, 0, 5));
        level.Chords.Add(Dyad(9, 0, 5));
        level.HandShapes.Add(new HandShape { TemplateId = 0, Position = At(7), EndPosition = At(10) });

        var finding = Assert.Single(Validate(arrangement), i => i.Code == "E06");
        Assert.Null(IssueFixPlanner.Placement(FixedChordNamingPolicy.Default, finding, arrangement, level, Beats));
    }

    // A user's own minimum note distance (300 ms, far above the app default) reaches the fix through the finding.
    private static FakeConfigurationService WideGap() => new()
    {
        AppConfig = new AppConfig { MinNoteDistanceMode = MinNoteDistanceMode.Milliseconds, MinNoteDistanceMs = 300 }
    };

    private static List<ArrangementIssue> ValidateWith(Arrangement arrangement, FakeConfigurationService config) =>
        [.. new ArrangementValidationService(new FakeAppLogger(), ArrangementValidationService.DefaultRules(config)).Validate(arrangement, Beats)];

    private static void FixLeavesNoD15(Arrangement arrangement, ChartLevel level, string code)
    {
        var config = WideGap();
        var finding = Assert.Single(ValidateWith(arrangement, config), i => i.Code == code);
        var fix = IssueFixPlanner.Default(FixedChordNamingPolicy.Default, finding, arrangement, level, Beats);
        Assert.NotNull(fix);
        fix.Execute();
        Assert.DoesNotContain(ValidateWith(arrangement, config), i => i.Code == "D15");
    }

    [Fact]
    public void I20_TheUsersMinimumNoteDistance_IsTheGapTheShapeLeaves()
    {
        var (arrangement, level) = AnchorJustBeforeShapeEnd();
        level.HandShapes.Add(new HandShape { TemplateId = 0, Position = At(3, 499, 500), EndPosition = At(5) });

        FixLeavesNoD15(arrangement, level, "I20");
    }

    [Fact]
    public void E06_TheUsersMinimumNoteDistance_IsTheGapTheHeadLeaves()
    {
        var (arrangement, level) = Chart();
        arrangement.EventPoints.Add(new EventPoint { Position = At(8), Phrase = "riff2" });
        arrangement.ChordTemplates.Add(Grip(0, 5));
        level.Anchors.Add(new FretAnchor(At(0), 5, 4));
        level.Chords.Add(Dyad(1, 0, 5));
        level.Chords.Add(Dyad(6, 0, 5));
        level.Chords.Add(Dyad(8, 0, 5));
        level.Chords.Add(Dyad(9, 0, 5));
        level.HandShapes.Add(new HandShape { TemplateId = 0, Position = At(1), EndPosition = At(2) });
        level.HandShapes.Add(new HandShape { TemplateId = 0, Position = At(6), EndPosition = At(10) });

        FixLeavesNoD15(arrangement, level, "E06");
    }
}
