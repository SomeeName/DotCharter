using DotCharter.Tone.Audio.ChartSynth;

namespace DotCharter.Tests.Services.Audio.ChartSynth;

/// <summary>
///     #1423: the preview synth plays a slide-in the way Rocksmith does, as a short start note two frets away that
///     glides into the marked note, which then sounds a 16th note later.
/// </summary>
public sealed class ChartNoteEventBuilderSlideInTests
{
    private static ChartNoteUpload Build(IList<GuitarNote> notes, IList<Chord>? chords = null)
        => ChartNoteEventBuilder.Build(new Arrangement(), notes, chords ?? [], ChartNoteEventBuilderTests.Beats(), null, 120);

    [Fact]
    public void ASlideInFromBelow_SoundsAStartNoteGlidingIntoTheNote()
    {
        var note = ChartNoteEventBuilderTests.Note(4, 0, 5, sustainBeats: 2);
        note.SlideIn = SlideInDirection.FromBelow;

        var built = Build([note]).Notes;

        Assert.Equal(2, built.Length);
        var (start, target) = (built[0], built[1]);
        Assert.Equal(2.0, start.StartSeconds, 6);
        Assert.Equal(3, start.Fret);
        Assert.Equal(5f, start.SlideToFret);
        Assert.Equal(2.125, target.StartSeconds, 6);   // a 16th note later at 120 bpm
        Assert.Equal(5, target.Fret);
        Assert.Equal(SlideInDirection.FromBelow, note.SlideIn);   // the chart itself is untouched
        Assert.Equal(new FractionalPosition(4), note.Position);
    }

    [Fact]
    public void AChordSlidingInFromAbove_StartsEachMarkedStringHigher()
    {
        var chord = new Chord { Position = new FractionalPosition(2) };
        chord.ChordNotes.Add(new ChordNote { StringIndex = 0, Fret = 5, Sustain = new FractionalPosition(1), SlideIn = SlideInDirection.FromAbove });
        chord.ChordNotes.Add(new ChordNote { StringIndex = 1, Fret = 7, Sustain = new FractionalPosition(1), SlideIn = SlideInDirection.FromAbove });

        var built = Build([], [chord]).Notes;

        Assert.Equal(4, built.Length);
        Assert.Contains(built, n => n.StringIndex == 0 && n.Fret == 7 && n.SlideToFret == 5f && Math.Abs(n.StartSeconds - 1.0) < 1e-6);
        Assert.Contains(built, n => n.StringIndex == 1 && n.Fret == 9 && n.SlideToFret == 7f && Math.Abs(n.StartSeconds - 1.0) < 1e-6);
        Assert.Equal(2, built.Count(n => Math.Abs(n.StartSeconds - 1.125) < 1e-6));
    }

    [Fact]
    public void ToggleSlideIn_ChangesTheFingerprint_SoThePreviewReuploads()
    {
        var note = ChartNoteEventBuilderTests.Note(2, 0, 3);
        var beats = ChartNoteEventBuilderTests.Beats();
        long Fp() => ChartNoteEventBuilder.Fingerprint(new Arrangement(), [note], [], beats, null, 120);

        var before = Fp();
        note.SlideIn = SlideInDirection.FromAbove;

        Assert.NotEqual(before, Fp());
    }
}
