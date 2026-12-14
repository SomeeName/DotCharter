namespace DotCharter.Tests.Services.Editing.Validation;

/// <summary>
///     DLC Builder checks the exported level, where every phrase starts with an anchor the chart may not
///     have. The validation rules look anchors up through the same list the export makes
///     (<c>EffectiveAnchors</c>), so they flag and clear what DLC Builder flags and clears.
/// </summary>
public sealed class EffectiveAnchorsTests
{
    private static readonly List<BeatMarker> Beats =
        [.. Enumerable.Range(0, 16).Select(i => new BeatMarker { Time = i * 500.0, Bpm = 120, IsMeasure = i % 4 == 0, BeatsInMeasure = 4 })];

    private static FractionalPosition Beat(int whole) => new(whole);

    private static (Arrangement Arrangement, ChartLevel Level) Chart()
    {
        var arrangement = new Arrangement { Name = "Lead", Tuning = ["E", "A", "D", "G", "B", "e"] };
        arrangement.EventPoints.Add(new EventPoint { Position = Beat(0), Phrase = "intro" });
        arrangement.EventPoints.Add(new EventPoint { Position = Beat(4), Phrase = "verse" });
        var level = new ChartLevel();
        arrangement.Levels.Add(level);
        return (arrangement, level);
    }

    private static bool Has(Arrangement arrangement, ArrangementIssueType type) =>
        new ArrangementValidationService(new FakeAppLogger()).Validate(arrangement, Beats).Any(i => i.Type == type);

    private static GuitarNote Slide(int startBeat, int endBeat, int fret, int slideTo) => new()
    {
        Position = Beat(startBeat),
        Sustain = Beat(endBeat - startBeat),
        Fret = fret,
        SlideTo = slideTo,
        StringIndex = 3
    };

    [Fact]
    public void ImpliedAnchor_IsACopyOfTheAnchorInForce_AtThePhraseStart()
    {
        var (arrangement, level) = Chart();
        level.Anchors.Add(new FretAnchor(Beat(0), 7, 5));
        var context = ArrangementValidationContext.Build(arrangement, Beats, null);

        var implied = context.AnchorAt(level, Beat(4));

        Assert.NotNull(implied);
        Assert.Equal((7, 5), (implied.Fret, implied.Width));
        Assert.DoesNotContain(level.Anchors, a => a.Position == Beat(4));
    }

    [Fact]
    public void FirstPhraseWithoutAnchor_TakesTheNextAnchorOverToThePhraseStart()
    {
        var (arrangement, level) = Chart();
        level.Anchors.Add(new FretAnchor(Beat(2), 9));
        var context = ArrangementValidationContext.Build(arrangement, Beats, null);

        Assert.Equal(9, context.ActiveAnchor(level, Beat(0))?.Fret);
    }

    [Fact]
    public void FingerChangeDuringSlide_IsFlagged_WhenTheSlideEndsOnAPhraseStartWithoutChartAnchor()
    {
        var (arrangement, level) = Chart();
        level.Anchors.Add(new FretAnchor(Beat(0), 2));
        level.Notes.Add(Slide(2, 4, 3, 5));

        Assert.True(Has(arrangement, ArrangementIssueType.FingerChangeDuringSlide));
    }

    [Fact]
    public void FingerChangeDuringSlide_IsNotFlagged_WhenTheSlideEndsOffAnyAnchor()
    {
        var (arrangement, level) = Chart();
        level.Anchors.Add(new FretAnchor(Beat(0), 2));
        level.Notes.Add(Slide(1, 3, 3, 5));

        Assert.False(Has(arrangement, ArrangementIssueType.FingerChangeDuringSlide));
    }

    [Fact]
    public void FingerChangeDuringSlide_KeepsTheSameFinger_WhenTheImpliedAnchorMatches()
    {
        var (arrangement, level) = Chart();
        level.Anchors.Add(new FretAnchor(Beat(0), 2));
        level.Notes.Add(Slide(2, 4, 3, 3));

        Assert.False(Has(arrangement, ArrangementIssueType.FingerChangeDuringSlide));
    }

    [Fact]
    public void FingerChangeDuringSlide_IsSkipped_WhenTheFingerCannotBeDetermined()
    {
        var (arrangement, level) = Chart();
        level.Anchors.Add(new FretAnchor(Beat(0), 2));
        level.Anchors.Add(new FretAnchor(Beat(3), 2, 6));
        level.Notes.Add(Slide(2, 4, 3, 6));

        Assert.False(Has(arrangement, ArrangementIssueType.FingerChangeDuringSlide));
    }

    [Fact]
    public void PullOffAtAPhraseStart_IsNotAPositionShift_WhenTheImpliedAnchorIsACopy()
    {
        var (arrangement, level) = Chart();
        level.Anchors.Add(new FretAnchor(Beat(0), 5));
        level.Notes.Add(new GuitarNote
        {
            Position = Beat(4), Fret = 5, StringIndex = 3, Hopo = HopoType.PullOff
        });

        Assert.False(Has(arrangement, ArrangementIssueType.PositionShiftIntoPullOff));
    }

    [Fact]
    public void PullOffOnAChartAnchor_AfterAShift_IsStillFlagged()
    {
        var (arrangement, level) = Chart();
        level.Anchors.Add(new FretAnchor(Beat(0), 5));
        level.Anchors.Add(new FretAnchor(Beat(2), 7));
        level.Notes.Add(new GuitarNote
        {
            Position = Beat(2), Fret = 7, StringIndex = 3, Hopo = HopoType.PullOff
        });

        Assert.True(Has(arrangement, ArrangementIssueType.PositionShiftIntoPullOff));
    }

    [Fact]
    public void AFindingNeverCarriesAnImpliedAnchor_SoTwoPassesAgreeAndFixesFindIt()
    {
        var (arrangement, level) = Chart();
        level.Anchors.Add(new FretAnchor(Beat(0), 5));
        level.Notes.Add(new GuitarNote { Position = Beat(5), Fret = 5, StringIndex = 3 });
        var service = new ArrangementValidationService(new FakeAppLogger());

        var first = service.Validate(arrangement, Beats);
        var second = service.Validate(arrangement, Beats);

        var finding = Assert.Single(first, x => x.Type == ArrangementIssueType.AnchorMissingAtPhraseStart);
        Assert.Contains(finding.Anchor, level.Anchors);
        Assert.Equal(first, second);
    }
}
