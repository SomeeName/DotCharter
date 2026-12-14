namespace DotCharter.Analysis.Features;

/// <summary>The playing techniques a stem can hint at.</summary>
public enum StemTechniqueKind
{
    Slide,
    Legato,
    Bend,
    Vibrato,
    Accent,
    Ghost,
    Slap,
    Pop
}

/// <summary>
///     A charted note the technique hints read: when it starts and its sustain ends (ms), its sounding pitch, its string,
///     whether it is part of a chord (the pitch curve skips those) and which phrase it is in (dynamics compare within one).
/// </summary>
public readonly record struct StemTechniqueNote(double Ms, double EndMs, int Midi, int String, bool InChord = false, int Phrase = 0);

/// <summary>
///     One hint: the note (index into the notes read), the technique, a detail (such as <c>hammer-on</c> or
///     <c>from-below</c>), a confidence from 0 to 1, the numbers it rests on and, for a slide between notes, the note it
///     slides to.
/// </summary>
public sealed record StemTechniqueHint(int Note, StemTechniqueKind Kind, string Detail, double Confidence, IReadOnlyDictionary<string, double> Evidence, int? Target = null);

/// <summary>
///     The thresholds of the hints: the rise in dB over the moments before that makes an attack (<see cref="MinRiseDb" />),
///     how far over or under its phrase neighbours an attack must be for an accent or a ghost note, and how bright (RMS
///     frequency) and sharp an attack must be for a slap or a pop.
/// </summary>
public sealed record StemTechniqueOptions(double MinRiseDb = 3, double AccentDb = 6, double GhostDb = 10, double SlapBrightnessHz = 700, double SlapSharpnessDb = 6)
{
    public static StemTechniqueOptions Default { get; } = new();
}

/// <summary>
///     Technique hints from a stem's pitch curve (<see cref="StemAnalysis.PitchCurve" />, 20 ms steps). Between a note and
///     the next on its string with no attack of its own: a glide through the pitches between is a slide, a step is a
///     hammer-on or pull-off. Within an attacked note: a start off its pitch that glides onto it is a slide in. Within a
///     note: a periodic wobble of 3.5 to 9 Hz is vibrato, otherwise a rise of at least 60 cents held for three readings is
///     a bend. Chord notes are skipped. Pure and deterministic.
/// </summary>
public static class StemPitchTechniques
{
    /// <summary>The step between pitch readings.</summary>
    public const double StepMs = 20;

    // The furthest apart two notes may be and still be one legato or slide, and the longest span a note's own curve is read.
    private const double MaxPairMs = 2000;
    private const double MaxSpanMs = 2000;
    private const double MinSpanMs = 300;

    /// <summary>The pitch-curve hints for <paramref name="notes" /> (in time order).</summary>
    public static List<StemTechniqueHint> Find(StemAnalysis stem, IReadOnlyList<StemTechniqueNote> notes, StemTechniqueOptions? options = null)
    {
        options ??= StemTechniqueOptions.Default;
        var hints = new List<StemTechniqueHint>();
        for (var i = 0; i < notes.Count; i++)
        {
            var note = notes[i];
            if (note.InChord) continue;
            var next = Next(notes, i);
            var stop = Math.Min(next >= 0 ? notes[next].Ms : double.MaxValue, note.Ms + Math.Clamp(note.EndMs - note.Ms, MinSpanMs, MaxSpanMs));
            if (next >= 0 && notes[next] is { InChord: false } b && b.String == note.String && b.Midi != note.Midi && b.Ms - note.Ms <= MaxPairMs
                && Transition(stem, note, b, i, next, options) is { Hint: { } hint } transition)
            {
                hints.Add(hint);
                stop = Math.Min(stop, transition.GlideMs);
            }

            if (stem.Attacks.Read(note.Ms) is { } attack && attack.RiseDb >= options.MinRiseDb && SlideIn(stem, note, i) is { } slideIn) hints.Add(slideIn);
            var curve = stem.PitchCurve(note.Ms + 60, stop - 20, StepMs, note.Midi - 12);
            if ((Vibrato(curve, i) ?? Bend(curve, note, i)) is { } held) hints.Add(held);
        }

        return hints;
    }

    // The first note after notes[i] in time, or -1.
    private static int Next(IReadOnlyList<StemTechniqueNote> notes, int i)
    {
        for (var j = i + 1; j < notes.Count; j++)
        {
            if (notes[j].Ms > notes[i].Ms) return j;
        }

        return -1;
    }

    // From a into b with no attack at b: a slide (hint on a, from where the glide starts) or a hammer-on / pull-off (hint on b).
    private static (StemTechniqueHint? Hint, double GlideMs) Transition(StemAnalysis stem, StemTechniqueNote a, StemTechniqueNote b, int ia, int ib, StemTechniqueOptions options)
    {
        var rise = stem.Attacks.Read(b.Ms)?.RiseDb ?? 0;
        if (rise >= options.MinRiseDb) return (null, 0);
        var (lo, hi) = (Math.Min(a.Midi, b.Midi), Math.Max(a.Midi, b.Midi));
        var curve = stem.PitchCurve(Math.Max(a.Ms + 40, b.Ms - 300), b.Ms + 150, StepMs, lo - 2);
        var nearA = curve.FindIndex(r => Math.Abs(r.Midi - a.Midi) < 0.5);
        var nearB = curve.FindLastIndex(r => Math.Abs(r.Midi - b.Midi) < 0.5);
        if (nearA < 0 || nearB <= nearA) return (null, 0);
        var between = curve.Where(r => r.Midi > lo + 0.5 && r.Midi < hi - 0.5).ToList();
        if (between.Count >= 3)
        {
            var glide = between[^1].Ms - between[0].Ms + StepMs;
            var evidence = new Dictionary<string, double> { ["glideMs"] = Math.Round(glide), ["readingsBetween"] = between.Count, ["riseDb"] = Math.Round(rise, 1) };
            return (new StemTechniqueHint(ia, StemTechniqueKind.Slide, "to", Math.Min(1, 0.4 + 0.1 * between.Count), evidence, ib), between[0].Ms - StepMs);
        }

        if (between.Count > 1) return (null, 0);
        var legato = new Dictionary<string, double> { ["riseDb"] = Math.Round(rise, 1), ["readingsBetween"] = between.Count };
        return (new StemTechniqueHint(ib, StemTechniqueKind.Legato, b.Midi > a.Midi ? "hammer-on" : "pull-off", Math.Clamp(0.5 + (options.MinRiseDb - rise) / 10, 0, 1), legato), b.Ms);
    }

    // An attacked note whose first reading is a semitone or more off its pitch and glides onto it within 300 ms.
    private static StemTechniqueHint? SlideIn(StemAnalysis stem, StemTechniqueNote note, int i)
    {
        var curve = stem.PitchCurve(note.Ms + 20, note.Ms + 300, StepMs, note.Midi - 12);
        if (curve.Count < 4 || curve[0].Ms > note.Ms + 60) return null;
        var start = curve[0].Midi - note.Midi;
        if (Math.Abs(start) is < 1 or > 12) return null;
        var settle = curve.FindIndex(r => Math.Abs(r.Midi - note.Midi) < 0.4);
        if (settle < 3) return null;
        var between = curve.Take(settle).Count(r => Math.Sign(r.Midi - note.Midi) == Math.Sign(start) && Math.Abs(r.Midi - note.Midi) < Math.Abs(start) - 0.2);
        if (between < 2) return null;
        var evidence = new Dictionary<string, double> { ["startSemitones"] = Math.Round(start, 1), ["settleMs"] = Math.Round(curve[settle].Ms - note.Ms) };
        return new StemTechniqueHint(i, StemTechniqueKind.Slide, start < 0 ? "from-below" : "from-above", Math.Min(1, 0.4 + 0.1 * between), evidence);
    }

    // A wobble around the note's own mean: at least two crossings each way (8 cents of hysteresis), 3.5 to 9 Hz, 15 to 150 cents deep.
    private static StemTechniqueHint? Vibrato(List<(double Ms, double Midi)> curve, int i)
    {
        if (curve.Count < 8) return null;
        var mean = curve.Average(r => r.Midi);
        var crossings = new List<double>();
        var side = 0;
        foreach (var (ms, midi) in curve)
        {
            var cents = (midi - mean) * 100;
            if (Math.Abs(cents) < 8) continue;
            if (side != 0 && Math.Sign(cents) != side) crossings.Add(ms);
            side = Math.Sign(cents);
        }

        if (crossings.Count < 4) return null;
        var rate = (crossings.Count - 1) / (2 * (crossings[^1] - crossings[0]) / 1000);
        var depth = (curve.Max(r => r.Midi) - curve.Min(r => r.Midi)) * 50;
        if (rate is < 3.5 or > 9 || depth is < 15 or > 150) return null;
        var evidence = new Dictionary<string, double> { ["rateHz"] = Math.Round(rate, 1), ["depthCents"] = Math.Round(depth), ["cycles"] = crossings.Count / 2 };
        return new StemTechniqueHint(i, StemTechniqueKind.Vibrato, "", Math.Min(1, 0.3 + 0.1 * crossings.Count), evidence);
    }

    // A rise over the first three readings (which must be the note's pitch) of at least 60 cents, 50 or more for three readings in a row.
    private static StemTechniqueHint? Bend(List<(double Ms, double Midi)> curve, StemTechniqueNote note, int i)
    {
        if (curve.Count < 6) return null;
        var start = curve.Take(3).Select(r => r.Midi).Order().ElementAt(1);
        if (Math.Abs(start - note.Midi) >= 0.5) return null;
        var (run, longest, peak) = (0, 0, 0);
        for (var k = 0; k < curve.Count; k++)
        {
            run = (curve[k].Midi - start) * 100 >= 50 ? run + 1 : 0;
            longest = Math.Max(longest, run);
            if (curve[k].Midi > curve[peak].Midi) peak = k;
        }

        var peakCents = (curve[peak].Midi - start) * 100;
        if (peakCents < 60 || longest < 3) return null;
        var released = curve.Skip(peak + 1).Any(r => (r.Midi - start) * 100 < 30);
        var evidence = new Dictionary<string, double> { ["peakCents"] = Math.Round(peakCents), ["peakMs"] = Math.Round(curve[peak].Ms - note.Ms) };
        return new StemTechniqueHint(i, StemTechniqueKind.Bend, released ? "bend-release" : "bend", Math.Min(1, 0.5 + (peakCents - 60) / 200), evidence);
    }
}
