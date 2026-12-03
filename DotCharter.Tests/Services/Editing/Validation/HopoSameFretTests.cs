namespace DotCharter.Tests.Services.Editing.Validation;

/// <summary>
///     #1059: I31, a hammer-on or pull-off onto the fret its string is already on. DLC Builder reports it
///     after a slide that ends on that fret, and after a chord; DotCharter used to compare only the
///     previous note's own fret.
/// </summary>
public sealed class HopoSameFretTests
{
    [Fact]
    public void AHammerOnOntoTheSameFret_Warns()
    {
        var hopo = Note(2, 5, HopoType.HammerOn);

        Assert.Equal([hopo], Flagged(Note(1, 5), hopo));
    }

    [Fact]
    public void ALinkedSlideIntoAHammerOnOnTheSlideTarget_Warns()
    {
        var slide = Note(1, 5);
        slide.SlideTo = 7;
        slide.Sustain = new FractionalPosition(1);
        slide.LinkNext = true;
        var hopo = Note(2, 7, HopoType.HammerOn);

        Assert.Equal([hopo], Flagged(slide, hopo));
    }

    [Fact]
    public void AnUnpitchedSlideEndingOnTheFret_Warns()
    {
        var slide = Note(1, 9);
        slide.SlideTo = 7;
        slide.UnpitchedSlide = true;
        var hopo = Note(2, 7, HopoType.PullOff);

        Assert.Equal([hopo], Flagged(slide, hopo));
    }

    [Fact]
    public void APullOffOntoTheSameFret_Warns()
    {
        var hopo = Note(2, 3, HopoType.PullOff);

        Assert.Equal([hopo], Flagged(Note(1, 3), hopo));
    }

    [Fact]
    public void AHammerOnOntoTheFretAChordLeftTheStringOn_Warns()
    {
        var chord = new Chord { Position = new FractionalPosition(1) };
        chord.ChordNotes.Add(new ChordNote { StringIndex = 0, Fret = 5 });
        chord.ChordNotes.Add(new ChordNote { StringIndex = 1, Fret = 5 });
        var hopo = Note(2, 5, HopoType.HammerOn);

        Assert.Equal([hopo], Flagged(chord, Note(0, 2), hopo));
    }

    [Fact]
    public void AHammerOnToAnotherFret_IsFine()
    {
        var slide = Note(1, 5);
        slide.SlideTo = 7;
        slide.Sustain = new FractionalPosition(1);

        Assert.Empty(Flagged(Note(0, 7), Note(0.5, 5), Note(0.75, 7, HopoType.HammerOn), slide,
            Note(2, 9, HopoType.HammerOn)));
    }

    [Fact]
    public void TheFix_RemovesTheHammerOn_AsOneUndoStep()
    {
        var hopo = Note(2, 5, HopoType.HammerOn);
        var arr = Arr(Note(1, 5), hopo);
        var level = arr.Levels[0];
        var issue = Assert.Single(Issues(arr));
        var history = new HistoryService(new FakeAppLogger());

        history.Do(Assert.IsAssignableFrom<IChartAction>(HopoSameFretFix.For(issue, level)));

        Assert.Equal(HopoType.None, hopo.Hopo);
        Assert.Empty(Issues(arr));
        Assert.Null(HopoSameFretFix.For(issue, level));
        history.Undo();
        Assert.Equal(HopoType.HammerOn, hopo.Hopo);
    }

    private static GuitarNote Note(double beat, int fret, HopoType hopo = HopoType.None) => new()
    {
        Position = beat == Math.Floor(beat)
            ? new FractionalPosition((int)beat)
            : new FractionalPosition((int)beat, new Fraction((int)Math.Round((beat - Math.Floor(beat)) * 4), 4)),
        Fret = fret,
        Hopo = hopo
    };

    private static Arrangement Arr(params object[] sounds)
    {
        var arr = new Arrangement();
        var level = new ChartLevel();
        arr.Levels.Add(level);
        foreach (var sound in sounds)
        {
            if (sound is Chord chord) level.Chords.Add(chord);
            else level.Notes.Add((GuitarNote)sound);
        }

        return arr;
    }

    private static List<ArrangementIssue> Issues(Arrangement arr)
    {
        var beats = Enumerable.Range(0, 8).Select(i => new BeatMarker { Time = i * 500.0, Bpm = 120 }).ToList();
        return new ArrangementValidationService(new FakeAppLogger()).Validate(arr, beats)
            .Where(i => i.Type == ArrangementIssueType.HopoIntoSameNote).ToList();
    }

    private static List<GuitarNote?> Flagged(params object[] sounds) => Issues(Arr(sounds)).Select(i => i.Note).ToList();
}
