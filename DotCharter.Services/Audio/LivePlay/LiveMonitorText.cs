namespace DotCharter.Services.Audio.LivePlay;

/// <summary>Text the live-play detection monitor shows: time tags, note names, technique flags.</summary>
public static class LiveMonitorText
{
    private static readonly string[] NoteNames =
        ["C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"];

    /// <summary>"[mm:ss.fff]" for a chart time; negative times read as zero.</summary>
    public static string TimeTag(double ms)
    {
        var t = TimeSpan.FromMilliseconds(Math.Max(0, ms));
        return $"[{(int)t.TotalMinutes:00}:{t.Seconds:00}.{t.Milliseconds:000}]";
    }

    /// <summary>"mm:ss" for a chart time; negative times read as zero.</summary>
    public static string TimeLabel(double ms)
    {
        var t = TimeSpan.FromMilliseconds(Math.Max(0, ms));
        return $"{(int)t.TotalMinutes:00}:{t.Seconds:00}";
    }

    /// <summary>Scientific pitch name of a MIDI note ("E2" for 40).</summary>
    public static string MidiName(int midi)
        => $"{NoteNames[((midi % 12) + 12) % 12]}{midi / 12 - 1}";

    /// <summary>Up to three sufficiently salient candidates as "E3+B3+E4".</summary>
    public static string PitchSet(LivePitch[] pitches)
    {
        var names = new List<string>(3);
        foreach (var p in pitches)
        {
            // Weak candidates confuse more than they inform in the monitor;
            // the matcher ignores them too.
            if (p.Salience < 0.3f && names.Count > 0) continue;
            names.Add(MidiName(p.Midi));
            if (names.Count == 3) break;
        }

        return string.Join('+', names);
    }

    /// <summary>The strongest pitch classes of a chroma frame ("E A C#"), or "-" when it is silent.</summary>
    public static string TopChroma(float[] chroma)
    {
        var max = 0f;
        foreach (var c in chroma)
        {
            if (c > max)
                max = c;
        }

        if (max <= 0f) return "-";

        Span<int> top = stackalloc int[3];
        var count = 0;
        for (var rank = 0; rank < 3; rank++)
        {
            var best = -1;
            var bestVal = 0f;
            for (var pc = 0; pc < 12; pc++)
            {
                var already = false;
                for (var t = 0; t < count; t++)
                {
                    if (top[t] == pc)
                        already = true;
                }

                if (already || chroma[pc] <= bestVal) continue;
                best = pc;
                bestVal = chroma[pc];
            }

            if (best < 0 || bestVal < max * 0.35f) break;
            top[count++] = best;
        }

        var names = new string[count];
        for (var i = 0; i < count; i++) names[i] = NoteNames[top[i]];
        return string.Join(' ', names);
    }

    /// <summary>Short words for the detected technique flags ("mute slap"), empty for none.</summary>
    public static string FlagText(LiveTechniqueFlags flags)
    {
        if (flags == LiveTechniqueFlags.None) return string.Empty;
        var parts = new List<string>(4);
        if (flags.HasFlag(LiveTechniqueFlags.PalmMute)) parts.Add("mute");
        if (flags.HasFlag(LiveTechniqueFlags.PinchHarmonic)) parts.Add("pinch");
        else if (flags.HasFlag(LiveTechniqueFlags.Harmonic)) parts.Add("harm");
        if (flags.HasFlag(LiveTechniqueFlags.Slap)) parts.Add("slap");
        if (flags.HasFlag(LiveTechniqueFlags.Pop)) parts.Add("pop");
        if (flags.HasFlag(LiveTechniqueFlags.Percussive) &&
            !flags.HasFlag(LiveTechniqueFlags.Slap) && !flags.HasFlag(LiveTechniqueFlags.Pop))
        {
            parts.Add("perc");
        }

        if (flags.HasFlag(LiveTechniqueFlags.Legato)) parts.Add("legato");
        return string.Join(' ', parts);
    }
}
