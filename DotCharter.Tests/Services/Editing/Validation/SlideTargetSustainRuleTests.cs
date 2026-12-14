namespace DotCharter.Tests.Services.Editing.Validation;

/// <summary>#1529: a pitched slide that links into a note with no sustain shows no tail in game.</summary>
public sealed class SlideTargetSustainRuleTests
{
    private static List<BeatMarker> Beats() =>
        [.. Enumerable.Range(0, 8).Select(i => new BeatMarker { Time = i * 500.0, Bpm = 120 })];

    private static IReadOnlyList<ArrangementIssue> Run(Arrangement arr) =>
        new ArrangementValidationService(new FakeAppLogger()).Validate(arr, Beats());

    private static Arrangement NewArr()
    {
        var arr = new Arrangement { ArrangementType = ArrangementType.Lead };
        arr.Levels.Add(new ChartLevel());
        return arr;
    }

    private static FractionalPosition Beat(int beat) => new(beat);

    private static ChordNote ChordNoteOf(int fret, int sustainBeats, bool linkNext = false, int? slideTo = null) => new()
    {
        StringIndex = 0, Fret = fret, Sustain = sustainBeats == 0 ? FractionalPosition.Zero : Beat(sustainBeats),
        LinkNext = linkNext, SlideTo = slideTo
    };

    private static GuitarNote NoteOf(int beat, int fret, int sustainBeats, bool linkNext = false, int? slideTo = null) => new()
    {
        Position = Beat(beat), StringIndex = 0, Fret = fret,
        Sustain = sustainBeats == 0 ? FractionalPosition.Zero : Beat(sustainBeats), LinkNext = linkNext, SlideTo = slideTo
    };

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public void SingleNoteTargetOfALinkedSlide(int targetSustainBeats, bool flagged)
    {
        var arr = NewArr();
        arr.Levels[0].Notes.Add(NoteOf(1, 5, 1, true, 9));
        var target = NoteOf(2, 9, targetSustainBeats);
        arr.Levels[0].Notes.Add(target);

        var issues = Run(arr);

        var found = issues.Where(i => i.Type == ArrangementIssueType.SlideTargetWithoutSustain).ToList();
        Assert.Equal(flagged, found.Count == 1);
        if (flagged) Assert.Same(target, found[0].Note);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public void ChordNoteTargetOfALinkedSlide(int targetSustainBeats, bool flagged)
    {
        var arr = NewArr();
        arr.Levels[0].Notes.Add(NoteOf(1, 5, 1, true, 9));
        var chord = new Chord { Position = Beat(2) };
        chord.ChordNotes.Add(ChordNoteOf(9, targetSustainBeats));
        arr.Levels[0].Chords.Add(chord);

        var found = Run(arr).Where(i => i.Type == ArrangementIssueType.SlideTargetWithoutSustain).ToList();

        Assert.Equal(flagged, found.Count == 1);
        if (flagged) Assert.Same(chord, found[0].Chord);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public void ChordNoteSlideIntoASingleNote(int targetSustainBeats, bool flagged)
    {
        var arr = NewArr();
        var chord = new Chord { Position = Beat(1) };
        chord.ChordNotes.Add(ChordNoteOf(5, 1, true, 9));
        arr.Levels[0].Chords.Add(chord);
        arr.Levels[0].Notes.Add(NoteOf(2, 9, targetSustainBeats));

        var found = Run(arr).Where(i => i.Type == ArrangementIssueType.SlideTargetWithoutSustain).ToList();

        Assert.Equal(flagged, found.Count == 1);
    }

    [Fact]
    public void ALinkWithoutASlideIsNotFlagged()
    {
        var arr = NewArr();
        arr.Levels[0].Notes.Add(NoteOf(1, 5, 1, true));
        arr.Levels[0].Notes.Add(NoteOf(2, 5, 0));

        Assert.DoesNotContain(Run(arr), i => i.Type == ArrangementIssueType.SlideTargetWithoutSustain);
    }
}
