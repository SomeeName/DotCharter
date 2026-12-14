namespace DotCharter.Tests.Services.Editing.Validation;

/// <summary>
///     I47 matches DLC Builder's check: it looks at the exported level, where every phrase starts with an
///     anchor, compares whole milliseconds, and counts an unpitched slide without sustain too.
/// </summary>
public sealed class AnchorUnpitchedSlideParityTests
{
    private static readonly List<BeatMarker> Beats =
        [.. Enumerable.Range(0, 16).Select(i => new BeatMarker { Time = i * 500.0, Bpm = 120, IsMeasure = i % 4 == 0, BeatsInMeasure = 4 })];

    private static ChartLevel Chart(Arrangement arrangement, string secondPhrase = "verse")
    {
        arrangement.EventPoints.Add(new EventPoint { Position = new FractionalPosition(0), Phrase = "intro" });
        arrangement.EventPoints.Add(new EventPoint { Position = new FractionalPosition(4), Phrase = secondPhrase });
        var level = new ChartLevel();
        arrangement.Levels.Add(level);
        return level;
    }

    private static GuitarNote Slide(int beat, FractionalPosition sustain) => new()
    {
        Position = new FractionalPosition(beat),
        Sustain = sustain,
        Fret = 16,
        StringIndex = 3,
        SlideTo = 11,
        UnpitchedSlide = true
    };

    private static FractionalPosition Beat(int whole, int num = 0, int den = 1) =>
        num == 0 ? new FractionalPosition(whole) : new FractionalPosition(whole, new Fraction(num, den));

    private static bool Flagged(Arrangement arrangement) =>
        new ArrangementValidationService(new FakeAppLogger()).Validate(arrangement, Beats)
            .Any(i => i.Type == ArrangementIssueType.AnchorCloseToUnpitchedSlide);

    private static Arrangement WithSlide(FractionalPosition start, FractionalPosition sustain, bool anchorOnPhrase,
        string secondPhrase = "verse")
    {
        var arrangement = new Arrangement { Name = "Lead", Tuning = ["E", "A", "D", "G", "B", "e"] };
        var level = Chart(arrangement, secondPhrase);
        level.Anchors.Add(new FretAnchor(Beat(0), 14));
        if (anchorOnPhrase) level.Anchors.Add(new FretAnchor(Beat(4), 14));
        level.Anchors.Add(new FretAnchor(Beat(5), 7));
        var slide = Slide(0, sustain);
        slide.Position = start;
        level.Notes.Add(slide);
        return arrangement;
    }

    [Fact]
    public void SlideEndingOnPhraseStart_WithoutChartAnchorThere_IsFlagged_BecauseTheExportAddsOne() =>
        Assert.True(Flagged(WithSlide(Beat(3), Beat(1), anchorOnPhrase: false)));

    [Fact]
    public void SlideEndingOnPhraseStart_WithChartAnchorThere_IsFlagged() =>
        Assert.True(Flagged(WithSlide(Beat(3), Beat(1), anchorOnPhrase: true)));

    [Fact]
    public void SlideEndingFarFromPhraseStart_IsNotFlagged() =>
        Assert.False(Flagged(WithSlide(Beat(3), Beat(0, 1, 2), anchorOnPhrase: false)));

    [Fact]
    public void SlideEndingOnMoverPhraseStart_IsNotFlagged() =>
        Assert.False(Flagged(WithSlide(Beat(3), Beat(1), anchorOnPhrase: false, secondPhrase: "mover2")));

    [Fact]
    public void UnpitchedSlideWithoutSustain_AtAnchorTime_IsFlagged() =>
        Assert.True(Flagged(WithSlide(Beat(4), FractionalPosition.Zero, anchorOnPhrase: true)));

    [Theory]
    [InlineData(497, true)] // ends 3 ms before the anchor
    [InlineData(496, false)] // ends 4 ms before: not "very close"
    [InlineData(503, true)] // ends 3 ms after
    [InlineData(504, false)] // ends 4 ms after
    public void Threshold_IsFewerThanFourWholeMilliseconds(int sustainMs, bool expected)
    {
        // The slide starts on beat 3 (1500 ms); the anchor sits on beat 4 (2000 ms).
        var sustain = sustainMs < 500 ? Beat(0, sustainMs, 500) : Beat(1, sustainMs - 500, 500);
        Assert.Equal(expected, Flagged(WithSlide(Beat(3), sustain, anchorOnPhrase: true)));
    }
}
