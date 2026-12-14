namespace DotCharter.Services.Editing.Validation.Harmony;

/// <summary>
///     A level's pitched single notes in time order with what each sounds, built once per level so the harmony checks
///     can ask about a note's neighbors without scanning.
/// </summary>
public sealed class MelodicLine
{
    /// <summary>Neighbours further apart than this (in beats) do not make a passing note.</summary>
    private const double MaxGapBeats = 1;

    private const double MaxNeighborGapBeats = 0.5;

    /// <summary>Notes this close (in beats) that together spell a triad count as that chord.</summary>
    private const double ArpeggioBeats = 2;

    private static readonly int[] TriadThirds = [3, 4];

    private readonly List<(GuitarNote Note, int Midi)> _notes;

    public MelodicLine(Arrangement arrangement, ChartLevel level)
    {
        _notes = [];
        foreach (var note in level.Notes)
        {
            if (note.Mute == MuteType.Full || note.Harmonic != HarmonicType.None || note.PickScrape) continue;
            if (SoundingPitch.MidiFor(arrangement, note.StringIndex, note.Fret) is { } midi) _notes.Add((note, midi));
        }

        _notes.Sort((a, b) => a.Note.Position.CompareTo(b.Note.Position));
    }

    public int Count => _notes.Count;

    public GuitarNote NoteAt(int index) => _notes[index].Note;

    public int MidiAt(int index) => _notes[index].Midi;

    /// <summary>
    ///     Whether the note at <paramref name="index" /> reads as a passing or neighbor note: on a weak beat, reached
    ///     by a step (one or two semitones) from the note before and left by a step to the note after, each within a
    ///     beat. After a bend or a slide the note before sounds at the pitch it ends on, and its beat is counted from
    ///     where it ends. Such notes are outside the chord on purpose, so the harmony checks leave them alone.
    /// </summary>
    public bool IsPassing(int index, SongHarmony harmony)
    {
        if (index <= 0 || index >= _notes.Count - 1) return false;
        var (note, midi) = _notes[index];
        if (!harmony.IsWeak(note.Position)) return false;
        var (before, beforeMidi) = _notes[index - 1];
        var (after, afterMidi) = _notes[index + 1];
        var moving = HasMovingPitch(before);
        var beforeFrom = moving ? before.EndPosition.DoubleValue : before.Position.DoubleValue;
        return IsStep(moving ? LandingMidi(before, beforeMidi) : beforeMidi, midi) && IsStep(midi, afterMidi)
               && note.Position.DoubleValue - beforeFrom <= MaxGapBeats
               && after.Position.DoubleValue - note.Position.DoubleValue <= MaxGapBeats;
    }

    /// <summary>
    ///     Whether the note at <paramref name="index" /> is a neighbor tone of a trill or ornament: a step away from the
    ///     note before, back to that same pitch on the note after, each within half a beat, on any beat.
    /// </summary>
    public bool IsNeighbor(int index)
    {
        if (index <= 0 || index >= _notes.Count - 1) return false;
        var (note, midi) = _notes[index];
        var (before, beforeMidi) = _notes[index - 1];
        var (after, afterMidi) = _notes[index + 1];
        return beforeMidi == afterMidi && IsStep(beforeMidi, midi)
               && note.Position.DoubleValue - before.Position.DoubleValue <= MaxNeighborGapBeats
               && after.Position.DoubleValue - note.Position.DoubleValue <= MaxNeighborGapBeats;
    }

    /// <summary>
    ///     Whether the note at <paramref name="index" /> belongs to a major or minor triad whose three notes are all
    ///     played within two beats of it, an arpeggio spelling a chord one note at a time.
    /// </summary>
    public bool SpellsChord(int index)
    {
        var at = _notes[index].Note.Position.DoubleValue;
        var played = 0;
        for (var i = index; i >= 0 && at - _notes[i].Note.Position.DoubleValue <= ArpeggioBeats; i--) played |= 1 << (_notes[i].Midi % 12);
        for (var i = index + 1; i < _notes.Count && _notes[i].Note.Position.DoubleValue - at <= ArpeggioBeats; i++)
            played |= 1 << (_notes[i].Midi % 12);
        var pitchClass = _notes[index].Midi % 12;
        for (var root = 0; root < 12; root++)
        {
            foreach (var third in TriadThirds)
            {
                int[] triad = [root, (root + third) % 12, (root + 7) % 12];
                if (Array.IndexOf(triad, pitchClass) >= 0 && triad.All(t => (played & (1 << t)) != 0)) return true;
            }
        }

        return false;
    }

    /// <summary>A note whose pitch moves (a bend or a slide) is judged by none of the harmony checks.</summary>
    public static bool HasMovingPitch(GuitarNote note) =>
        note.BendValues.Count > 0 || note.SlideTo is not null || note.UnpitchedSlide || note.SlideIn != SlideInDirection.None;

    /// <summary>
    ///     The pitch a bend or slide ends on, which is what sounds right before the next note: the last bend value
    ///     above the fretted pitch, or the slide's target fret. Any other note ends where it started.
    /// </summary>
    private static int LandingMidi(GuitarNote note, int midi)
    {
        if (note.SlideTo is { } target) return midi + target - note.Fret;
        return note.BendValues.Count > 0 ? midi + (int)Math.Round(note.BendValues.OrderBy(b => b.Position).Last().Step) : midi;
    }

    private static bool IsStep(int from, int to) => Math.Abs(to - from) is 1 or 2;
}
