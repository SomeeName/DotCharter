using DotCharter.Tone.Audio.ChartSynth;
using JuceSharp;

namespace DotCharter.Tests.Services.Audio.ChartSynth;

/// <summary>
///     #1422: a staccato note sounds short in the preview synth. It is cut like an
///     accented note but is not played louder, and inside a hand shape it does not
///     ring on to the shape's end.
/// </summary>
public sealed class ChartNoteEventBuilderStaccatoTests
{
    private static ChartNoteUpload Build(IList<GuitarNote> notes, IList<Chord>? chords = null,
        IList<HandShape>? hand = null)
        => ChartNoteEventBuilder.Build(new Arrangement(), notes, chords ?? [], ChartNoteEventBuilderTests.Beats(),
            hand, 120);

    [Fact]
    public void AStaccatoNote_IsCutShort_AtNormalLoudness()
    {
        var plain = ChartNoteEventBuilderTests.Note(10, 0, 3);
        var staccato = ChartNoteEventBuilderTests.Note(10, 0, 3);
        staccato.Staccato = true;

        var p = Assert.Single(Build([plain]).Notes);
        var s = Assert.Single(Build([staccato]).Notes);

        Assert.Equal(5.0 + 0.25, p.ReleaseSeconds, 6);   // an eighth at 120 bpm
        Assert.Equal(5.0 + 0.09, s.ReleaseSeconds, 6);   // the 90 ms short strike
        Assert.Equal(p.Velocity, s.Velocity);
        Assert.False(s.Flags.HasFlag(JuceChartNoteFlags.Accent));
    }

    [Fact]
    public void AStaccatoChordInAHandShape_DoesNotRingToTheShapeEnd()
    {
        static Chord ChordAt(int beat, bool staccato)
        {
            var c = new Chord { Position = new FractionalPosition(beat), Staccato = staccato };
            c.ChordNotes.Add(new ChordNote { StringIndex = 0, Fret = 3 });
            c.ChordNotes.Add(new ChordNote { StringIndex = 1, Fret = 2 });
            return c;
        }

        var shape = new HandShape { Position = new FractionalPosition(2), EndPosition = new FractionalPosition(8) };
        var plain = Build([], [ChordAt(2, false)], [shape]);
        var staccato = Build([], [ChordAt(2, true)], [shape]);

        Assert.All(plain.Notes, n => Assert.Equal(4.0, n.ReleaseSeconds, 6));
        Assert.All(staccato.Notes, n =>
        {
            Assert.Equal(1.0 + 0.09, n.ReleaseSeconds, 6);
            Assert.False(n.Flags.HasFlag(JuceChartNoteFlags.LetRing), $"string {n.StringIndex}: {n.Flags}");
        });
    }

    [Fact]
    public void ToggleStaccato_ChangesTheFingerprint_SoThePreviewReuploads()
    {
        var note = ChartNoteEventBuilderTests.Note(2, 0, 3);
        var chord = new Chord { Position = new FractionalPosition(4) };
        chord.ChordNotes.Add(new ChordNote { StringIndex = 1, Fret = 2 });
        var beats = ChartNoteEventBuilderTests.Beats();
        long Fp() => ChartNoteEventBuilder.Fingerprint(new Arrangement(), [note], [chord], beats, null, 120);

        var before = Fp();
        note.Staccato = true;
        var noteMarked = Fp();
        chord.Staccato = true;
        var chordMarked = Fp();

        Assert.NotEqual(before, noteMarked);
        Assert.NotEqual(noteMarked, chordMarked);
    }
}
