using DotCharter.Services.Editing.ChordShapes;
namespace DotCharter.Tests.Services.Editing.Validation;

/// <summary>#1548: a slide-in mark left on a note is flagged (I49) and converts into a real slide as one undo step.</summary>
public sealed class SlideInConversionTests
{
    private static List<BeatMarker> Beats() =>
        [.. Enumerable.Range(0, 16).Select(i => new BeatMarker { Time = i * 500.0, Bpm = 120, IsMeasure = i % 4 == 0, BeatsInMeasure = 4 })];

    private static FractionalPosition Beat(int beat) => new(beat);

    private static (Arrangement Arrangement, ChartLevel Level, GuitarNote Target) Chart(int fret, SlideInDirection direction = SlideInDirection.FromBelow,
        int beat = 4, int anchorFret = 5)
    {
        var arrangement = new Arrangement { ArrangementType = ArrangementType.Lead };
        var level = new ChartLevel();
        arrangement.Levels.Add(level);
        level.Anchors.Add(new FretAnchor(Beat(0), anchorFret, 4));
        var target = new GuitarNote
        {
            Position = Beat(beat), StringIndex = 2, Fret = fret, Sustain = Beat(1), SlideIn = direction, LeftHandFinger = 3
        };
        level.Notes.Add(target);
        return (arrangement, level, target);
    }

    private static List<ArrangementIssue> Findings(Arrangement arrangement) =>
        [.. new ArrangementValidationService(new FakeAppLogger()).Validate(arrangement, Beats())
            .Where(i => i.Type == ArrangementIssueType.LeftoverSlideIn)];

    private static ArrangementIssue Issue(GuitarNote target) =>
        new(ArrangementIssueType.LeftoverSlideIn, "k", null, target);

    [Fact]
    public void EveryNoteWithAMarkGetsOneFinding_AndAnUnmarkedNoteNone()
    {
        var (arrangement, level, first) = Chart(7);
        var second = new GuitarNote { Position = Beat(8), StringIndex = 2, Fret = 6, SlideIn = SlideInDirection.FromAbove };
        level.Notes.Add(second);
        level.Notes.Add(new GuitarNote { Position = Beat(10), StringIndex = 2, Fret = 6 });

        var found = Findings(arrangement);

        Assert.Equal(2, found.Count);
        Assert.Same(first, found[0].Note);
        Assert.Same(second, found[1].Note);
        Assert.Equal("I49", ArrangementIssueType.LeftoverSlideIn.GetCode());
        Assert.Equal(ArrangementIssueSeverity.Warning, ArrangementIssueType.LeftoverSlideIn.GetSeverity());
    }

    [Fact]
    public void TheFix_AddsALinkedStartNoteAndClearsTheMark_AsOneUndoStepThatRestoresEverything()
    {
        var (arrangement, level, target) = Chart(9);
        target.SlideInFret = 8;
        var history = new HistoryService(new FakeAppLogger());
        var before = Describe(level);

        var action = IssueFixPlanner.Default(FixedChordNamingPolicy.Default, Issue(target), arrangement, level, Beats());

        Assert.NotNull(action);
        Assert.True(IssueFixPlanner.CanOffer(FixedChordNamingPolicy.Default, Issue(target), arrangement, level, Beats()));
        history.Do(action);
        var start = Assert.Single(level.Notes, n => n != target && n.Position < target.Position);
        Assert.Equal(Beat(4) - new FractionalPosition(0, new Fraction(1, 4)), start.Position);
        Assert.Equal(new FractionalPosition(0, new Fraction(1, 4)), start.Sustain);
        Assert.Equal((2, 8, 9, true, 3), (start.StringIndex, start.Fret, start.SlideTo ?? -1, start.LinkNext, start.LeftHandFinger));
        Assert.Equal(SlideInDirection.None, target.SlideIn);
        Assert.Null(target.SlideInFret);
        Assert.Empty(Findings(arrangement));
        Assert.Single(history.GetUndoSteps());

        history.Undo();

        Assert.Equal(before, Describe(level));
        Assert.Equal(SlideInDirection.FromBelow, target.SlideIn);
        Assert.Equal(8, target.SlideInFret);
        history.Redo();
        Assert.Equal(2, level.Notes.Count);
    }

    [Theory]
    [InlineData(9, SlideInDirection.FromBelow, 7)]
    [InlineData(9, SlideInDirection.FromAbove, 11)]
    [InlineData(2, SlideInDirection.FromBelow, 1)]
    [InlineData(1, SlideInDirection.FromAbove, 3)]
    public void TheStartFret_IsTwoFretsAway_OrOneWhenTwoWouldLeaveTheNeck(int fret, SlideInDirection direction, int expectedStart)
    {
        var (arrangement, level, target) = Chart(fret, direction, anchorFret: fret);
        // The hand rule would start on the landing fret itself here (no shift), which is no slide: two frets away stands.
        var (action, converted, _) = SlideInConversion.Plan(arrangement, level, [target]);

        Assert.NotNull(action);
        Assert.Equal(1, converted);
        action.Execute();
        Assert.Equal(expectedStart, level.Notes.Single(n => n != target).Fret);
    }

    [Fact]
    public void FretOne_FromBelow_HasNoRoomForAStartNote_AndStaysMarked()
    {
        var (arrangement, level, target) = Chart(1, anchorFret: 1);

        var (action, converted, skipped) = SlideInConversion.Plan(arrangement, level, [target]);

        Assert.Null(action);
        Assert.Equal((0, 1), (converted, skipped));
        Assert.Null(IssueFixPlanner.Default(FixedChordNamingPolicy.Default, Issue(target), arrangement, level, Beats()));
    }

    [Fact]
    public void ASoundOnTheStringAThirdOfABeatEarlier_LeavesNoRoom()
    {
        var (arrangement, level, target) = Chart(7);
        // Sustains up to the target's beat: the start note would sit on top of it.
        level.Notes.Add(new GuitarNote { Position = Beat(3), StringIndex = 2, Fret = 5, Sustain = Beat(1) });

        Assert.Null(SlideInConversion.Plan(arrangement, level, [target]).Action);
        Assert.Equal(SlideInDirection.FromBelow, target.SlideIn);
    }

    [Fact]
    public void ASoundOnAnotherString_OrEndingBeforeTheStart_LeavesRoom()
    {
        var (arrangement, level, target) = Chart(7);
        level.Notes.Add(new GuitarNote { Position = Beat(3), StringIndex = 3, Fret = 5, Sustain = Beat(1) });
        level.Notes.Add(new GuitarNote { Position = Beat(3), StringIndex = 2, Fret = 5 });

        Assert.NotNull(SlideInConversion.Plan(arrangement, level, [target]).Action);
    }

    [Fact]
    public void ANoteAtTheStartOfTheSong_HasNoRoomEarlier()
    {
        var (arrangement, level, target) = Chart(7, beat: 0);
        target.Position = FractionalPosition.Zero;

        Assert.Null(SlideInConversion.Plan(arrangement, level, [target]).Action);
    }

    private static string Describe(ChartLevel level) => string.Join(";", level.Notes.OrderBy(n => n.Position).Select(n =>
        $"{n.Position}:{n.StringIndex}:{n.Fret}:{n.SlideTo}:{n.LinkNext}:{n.SlideIn}:{n.SlideInFret}:{n.LeftHandFinger}"));
}
