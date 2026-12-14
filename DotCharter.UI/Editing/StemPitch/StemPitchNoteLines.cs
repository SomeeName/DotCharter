namespace DotCharter.UI.Editing.StemPitch;

/// <summary>
///     One chart note as the stem pitch lane draws it: where it starts and how long it sounds (ms), its string, its
///     pitch (MIDI), the pitch a slide ends on, whether the slide is unpitched, the slide-in mark and the pitch it slides in
///     from, and its bends (time and pitch in semitones over the note, in time order).
/// </summary>
public sealed record StemPitchLineNote(double Ms, double SustainMs, int String, int Midi, int? SlideToMidi = null, bool UnpitchedSlide = false,
    SlideInDirection SlideIn = SlideInDirection.None, int? SlideInMidi = null, IReadOnlyList<(double Ms, double Semitones)>? Bends = null);

/// <summary>A straight piece of a note's line, from (time, pitch) to (time, pitch); pitch in fractional MIDI.</summary>
public readonly record struct StemPitchSegment(double Ms0, double Pitch0, double Ms1, double Pitch1, int String);

/// <summary>
///     The lines the stem pitch lane draws for chart notes, in time and pitch, so they can be laid over the pitch the stem
///     plays: a held note is a flat line as long as its sustain (a note with none is a short dash); a pitched slide is
///     ONE ramp from its start pitch to its end pitch over the whole sustain, never a jump; an unpitched slide-out and a
///     slide-in are short ramps at the end and at the start; a bend follows its curve. Pure.
/// </summary>
public static class StemPitchNoteLines
{
    /// <summary>How long a note with no sustain is drawn.</summary>
    public const double MinLengthMs = 60;

    /// <summary>The longest a slide-in or an unpitched slide-out ramp runs.</summary>
    public const double ShortRampMs = 120;

    /// <summary>How far below or above its note a slide-in starts when the chart names no fret for it.</summary>
    public const int SlideInSemitones = 2;

    /// <summary>Adds <paramref name="note" />'s line to <paramref name="into" />.</summary>
    public static void Build(StemPitchLineNote note, List<StemPitchSegment> into)
    {
        ArgumentNullException.ThrowIfNull(note);
        ArgumentNullException.ThrowIfNull(into);
        var end = note.Ms + Math.Max(note.SustainMs, MinLengthMs);
        var start = note.Ms;
        double pitch = note.Midi;
        var s = note.String;

        if (note.SlideIn != SlideInDirection.None)
        {
            var from = note.SlideInMidi ?? note.Midi + (note.SlideIn == SlideInDirection.FromBelow ? -SlideInSemitones : SlideInSemitones);
            var ramp = Math.Min(ShortRampMs, (end - start) / 2);
            into.Add(new StemPitchSegment(start, from, start + ramp, pitch, s));
            start += ramp;
        }

        if (note.Bends is { Count: > 0 } bends)
        {
            foreach (var (ms, semitones) in bends)
            {
                var at = Math.Clamp(ms, start, end);
                var to = note.Midi + semitones;
                if (at > start || to != pitch) into.Add(new StemPitchSegment(start, pitch, at, to, s));
                start = at;
                pitch = to;
            }

            if (end > start) into.Add(new StemPitchSegment(start, pitch, end, pitch, s));
            return;
        }

        if (note.SlideToMidi is { } target)
        {
            if (!note.UnpitchedSlide)
            {
                into.Add(new StemPitchSegment(start, pitch, end, target, s));
                return;
            }

            var ramp = Math.Min(ShortRampMs, (end - start) / 2);
            into.Add(new StemPitchSegment(start, pitch, end - ramp, pitch, s));
            into.Add(new StemPitchSegment(end - ramp, pitch, end, target, s));
            return;
        }

        into.Add(new StemPitchSegment(start, pitch, end, pitch, s));
    }
}
