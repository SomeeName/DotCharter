namespace DotCharter.Services.Audio.Dsp.Tones;

/// <summary>One note of a chart clip: when it starts (milliseconds from the clip's start), its sounding MIDI pitch and how long it is held.</summary>
public sealed record ToneClipNote(double OnsetMs, int Midi, double RingMs);

/// <summary>The notes of a bar range, with the stretch of the song's time they cover.</summary>
public sealed record ToneClipChartRange(double StartMs, double EndMs, IReadOnlyList<ToneClipNote> Notes)
{
    /// <summary>The range's length in seconds.</summary>
    public double Seconds => (EndMs - StartMs) / 1000;
}

/// <summary>
///     Picks the notes of a bar range from a chart level for a tone clip, so a tone is judged on the song's own part
///     rather than on the stock riff. Pure: only the chart's beat map decides the times.
/// </summary>
public static class ToneClipChartNotes
{
    /// <summary>
    ///     The notes and chord notes that start from <paramref name="startMs" /> up to, not including, <paramref name="endMs" />,
    ///     at the pitch the listener hears. A note the tuning and capo give no pitch for is left out.
    /// </summary>
    public static ToneClipChartRange Collect(Arrangement arrangement, ChartLevel level, IList<BeatMarker> beats, double startMs, double endMs)
    {
        ArgumentNullException.ThrowIfNull(arrangement);
        ArgumentNullException.ThrowIfNull(level);
        ArgumentNullException.ThrowIfNull(beats);
        var found = new List<ToneClipNote>();
        foreach (var n in level.Notes) Add(found, arrangement, n, n.Position, beats, startMs, endMs);
        foreach (var c in level.Chords)
        {
            foreach (var n in c.ChordNotes) Add(found, arrangement, n, c.Position, beats, startMs, endMs);
        }

        found.Sort((a, b) => a.OnsetMs.CompareTo(b.OnsetMs));
        return new ToneClipChartRange(startMs, endMs, found);
    }

    private static void Add(List<ToneClipNote> into, Arrangement arrangement, IGuitarSound sound, FractionalPosition position,
        IList<BeatMarker> beats, double startMs, double endMs)
    {
        var at = position.GetPositionMs(beats);
        if (at < startMs || at >= endMs) return;
        if (SoundingPitch.SoundingMidiFor(arrangement, sound.StringIndex, sound.Fret) is not { } midi) return;
        var end = (position + sound.Sustain).GetPositionMs(beats);
        into.Add(new ToneClipNote(at - startMs, midi, Math.Max(0, end - at)));
    }
}
