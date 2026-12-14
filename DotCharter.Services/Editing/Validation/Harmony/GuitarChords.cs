namespace DotCharter.Services.Editing.Validation.Harmony;

/// <summary>
///     The chord the guitar plays over a stretch of the song, in beats (<see cref="FractionalPosition.DoubleValue" />):
///     its pitch classes, its root and the label a finding shows (the template's name, else the notes).
/// </summary>
public readonly record struct GuitarChord(double Start, double End, int Tones, int Root, string Label)
{
    /// <summary>
    ///     What a bass may play under it: the chord's tones and its root, the bass of a slash name, and both thirds over a
    ///     chord that has none (a power chord leaves the third to the bass).
    /// </summary>
    public int BassTones
    {
        get
        {
            var tones = Tones | PitchClasses.Bit(Root);
            if (!PitchClasses.Has(Tones, Root + 3) && !PitchClasses.Has(Tones, Root + 4))
                tones |= PitchClasses.Bit(Root + 3) | PitchClasses.Bit(Root + 4);
            return tones;
        }
    }
}

/// <summary>
///     Reads the chord timeline off one guitar level: its chords, its notes struck together, and its hand shapes (which
///     cover an arpeggio's single notes). A struck chord holds until the guitar's next sound, at least for its sustain
///     and at most a bar of four beats; a hand shape holds for its length. Where two overlap the later one wins.
/// </summary>
public static class GuitarChords
{
    private const double MaxRingBeats = 4;

    public static GuitarChord[] Read(Arrangement guitar, ChartLevel level)
    {
        var onsets = Onsets(level);
        var found = new List<GuitarChord>();
        var templates = new Dictionary<int, ChordTemplate>();
        foreach (var template in guitar.ChordTemplates) templates.TryAdd(template.Id, template);

        foreach (var chord in level.Chords)
        {
            templates.TryGetValue(chord.TemplateId, out var template);
            var sounds = chord.ChordNotes.Count > 0
                ? chord.ChordNotes.Where(n => n.Mute != MuteType.Full && n.Harmonic == HarmonicType.None && !n.Ignore)
                    .Select(n => (n.StringIndex, n.Fret))
                : template?.Frets.Where(f => f.Value >= 0).Select(f => (f.Key, f.Value)) ?? [];
            var start = chord.Position.DoubleValue;
            AddStruck(found, guitar, sounds, start, start + chord.GetMaxSustain().DoubleValue, onsets, template?.Name);
        }

        foreach (var group in level.Notes.Where(n => n.Mute != MuteType.Full && n.Harmonic == HarmonicType.None)
                     .GroupBy(n => n.Position).Where(g => g.Count() > 1))
        {
            var start = group.Key.DoubleValue;
            var end = start + group.Max(n => n.Sustain.DoubleValue);
            AddStruck(found, guitar, group.Select(n => (n.StringIndex, n.Fret)), start, end, onsets, null);
        }

        foreach (var shape in level.HandShapes)
        {
            if (!templates.TryGetValue(shape.TemplateId, out var template)) continue;
            var chord = Make(guitar, template.Frets.Where(f => f.Value >= 0).Select(f => (f.Key, f.Value)),
                shape.Position.DoubleValue, shape.EndPosition.DoubleValue, template.Name);
            if (chord is { } c) found.Add(c);
        }

        return Settle(found);
    }

    private static double[] Onsets(ChartLevel level)
    {
        var onsets = new double[level.Notes.Count + level.Chords.Count];
        var i = 0;
        foreach (var note in level.Notes) onsets[i++] = note.Position.DoubleValue;
        foreach (var chord in level.Chords) onsets[i++] = chord.Position.DoubleValue;
        Array.Sort(onsets);
        return onsets;
    }

    private static void AddStruck(List<GuitarChord> found, Arrangement guitar, IEnumerable<(int String, int Fret)> sounds,
        double start, double sustainEnd, double[] onsets, string? name)
    {
        var next = NextAfter(onsets, start) ?? start + MaxRingBeats;
        var end = Math.Min(Math.Max(sustainEnd, next), start + MaxRingBeats);
        if (Make(guitar, sounds, start, end, name) is { } chord) found.Add(chord);
    }

    private static double? NextAfter(double[] sorted, double value)
    {
        var index = Array.BinarySearch(sorted, value);
        index = index < 0 ? ~index : index + 1;
        while (index < sorted.Length && sorted[index] <= value) index++;
        return index < sorted.Length ? sorted[index] : null;
    }

    /// <summary>A chord of at least two pitch classes, or null.</summary>
    private static GuitarChord? Make(Arrangement guitar, IEnumerable<(int String, int Fret)> sounds, double start, double end,
        string? name)
    {
        var tones = 0;
        int? lowest = null;
        foreach (var (stringIndex, fret) in sounds)
        {
            if (SoundingPitch.MidiFor(guitar, stringIndex, fret) is not { } midi) continue;
            tones |= PitchClasses.Bit(midi);
            if (lowest is null || midi < lowest) lowest = midi;
        }

        if (lowest is not { } low || System.Numerics.BitOperations.PopCount((uint)tones) < 2 || end <= start) return null;
        var root = PitchClasses.RootOfName(name) ?? RootOf(tones, PitchClasses.Of(low));
        var label = string.IsNullOrWhiteSpace(name) ? PitchClasses.Describe(tones) : name.Trim();
        return new GuitarChord(start, end, tones, root, label);
    }

    /// <summary>The root of a set: the bass note if it carries a fifth, else the first note under a triad, else under a
    /// fifth, else the bass note.</summary>
    private static int RootOf(int tones, int bass)
    {
        if (PitchClasses.Has(tones, bass + 7)) return bass;
        for (var pc = 0; pc < 12; pc++)
        {
            if (PitchClasses.Has(tones, pc) && PitchClasses.Has(tones, pc + 7)
                && (PitchClasses.Has(tones, pc + 3) || PitchClasses.Has(tones, pc + 4)))
            {
                return pc;
            }
        }

        for (var pc = 0; pc < 12; pc++)
        {
            if (PitchClasses.Has(tones, pc) && PitchClasses.Has(tones, pc + 7)) return pc;
        }

        return bass;
    }

    /// <summary>Sorted by start, each cut where the next begins, empty ones dropped.</summary>
    private static GuitarChord[] Settle(List<GuitarChord> found)
    {
        found.Sort((a, b) => a.Start.CompareTo(b.Start));
        var settled = new List<GuitarChord>(found.Count);
        for (var i = 0; i < found.Count; i++)
        {
            var chord = found[i];
            var end = i + 1 < found.Count ? Math.Min(chord.End, found[i + 1].Start) : chord.End;
            if (end > chord.Start) settled.Add(chord with { End = end });
        }

        return [.. settled];
    }
}
