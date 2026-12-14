using System.Globalization;
using DotCharter.Services.Parsing.Midi;

namespace DotCharter.Services.Editing.ExternalPaste;

/// <summary>
///     Turns a MIDI clip (Guitar Pro's copy of some bars) into chart notes at a
///     cursor. Pure: no clipboard, no history.
///     <para>
///     Notes are placed by BEATS on the chart's own grid: one quarter note of the
///     clip is one chart beat from the cursor, whatever tempo either side has. The
///     clip's tempo and time signature, when it carries them, are only compared
///     with the chart (<see cref="DescribeMeterDifference" />); the grid is never
///     changed.
///     </para>
/// </summary>
public static class MidiClipPlacement
{
    /// <summary>A bend is kept when it reaches at least a half step; steps are
    /// rounded to half steps (quarter tones are not charted).</summary>
    private const double BendStepResolution = 0.5;

    private const double TempoTolerance = 0.5;

    /// <summary>The notes of <paramref name="file" /> placed from <paramref name="cursor" />,
    /// with strings and frets chosen for <paramref name="arrangement" /> starting from the
    /// hand position <paramref name="referenceFret" />.</summary>
    public static List<GuitarNote> Place(MidiFileData file, Arrangement arrangement, FractionalPosition cursor,
        int referenceFret)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(arrangement);

        var capo = Math.Max(0, arrangement.Capo);
        var openStrings = Enumerable.Range(0, arrangement.StringCount)
            .Select(s => (SoundingPitch.OpenStringMidi(arrangement, s) ?? 0) + capo)
            .ToList();
        var options = new MidiDraftOptions
        {
            OpenStringMidi = openStrings,
            MaxFret = FretLimits.MaxFret - capo,
            ReferenceFret = Math.Max(0, referenceFret - capo)
        };

        var tpq = file.TicksPerQuarterNote;
        var bends = file.Tracks.SelectMany(t => t.PitchBends).OrderBy(b => b.Ticks).ToList();
        var notes = new List<GuitarNote>();
        foreach (var fretted in MidiToDraftConverter.AssignStrings(file, options))
        {
            var position = cursor + Beats(fretted.StartTicks, tpq);
            var note = new GuitarNote
            {
                Position = position,
                StringIndex = fretted.StringIndex,
                Fret = fretted.Fret == 0 ? 0 : fretted.Fret + capo
            };

            var bendValues = BendsFor(fretted, bends, cursor, tpq);
            foreach (var bend in bendValues) note.BendValues.Add(bend);

            // A chart sustains only long notes; a short one is a tap of the gem.
            // A bent note keeps its length, or its bend has nowhere to go.
            if (fretted.LengthTicks >= tpq || bendValues.Count > 0)
                note.Sustain = Beats(fretted.LengthTicks, tpq);
            notes.Add(note);
        }

        return notes;
    }

    /// <summary>
    ///     Null when the clip's tempo and time signature match the chart's beat at the
    ///     cursor (or the clip carries neither); otherwise the two meters as text,
    ///     clip first, for the status note.
    /// </summary>
    public static (string Clip, string Chart)? DescribeMeterDifference(MidiFileData file, BeatMarker? chartBeat)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (chartBeat == null) return null;

        var signature = file.TimeSignatureEvents.Count > 0 ? file.TimeSignatureEvents[0] : (MidiTimeSignatureEvent?)null;
        var tempo = file.TempoEvents.Count > 0 ? file.TempoEvents[0] : (MidiTempoEvent?)null;

        var signatureDiffers = signature is { } sig &&
                               (sig.Numerator != chartBeat.BeatsInMeasure || sig.Denominator != chartBeat.NoteDenominator);
        var tempoDiffers = tempo is { } t && Math.Abs(t.BeatsPerMinute - chartBeat.Bpm) > TempoTolerance;
        if (!signatureDiffers && !tempoDiffers) return null;

        var clip = Meter(signature?.Numerator, signature?.Denominator, tempo?.BeatsPerMinute);
        var chart = Meter(signature == null ? null : chartBeat.BeatsInMeasure,
            signature == null ? null : chartBeat.NoteDenominator,
            tempo == null ? null : chartBeat.Bpm);
        return (clip, chart);
    }

    private static string Meter(int? numerator, int? denominator, double? bpm)
    {
        var parts = new List<string>();
        if (numerator is { } n && denominator is { } d) parts.Add(string.Create(CultureInfo.InvariantCulture, $"{n}/{d}"));
        if (bpm is { } b) parts.Add(string.Create(CultureInfo.InvariantCulture, $"{b:0.#} BPM"));
        return string.Join(", ", parts);
    }

    private static FractionalPosition Beats(long ticks, int tpq) =>
        new((int)(ticks / tpq), new Fraction(ticks % tpq, tpq));

    /// <summary>
    ///     The bend curve of one note from its channel's pitch-bend messages: the bend
    ///     already in force when the note starts (a pre-bend) and every change while
    ///     it sounds, rounded to half steps. Empty when the note never reaches a half
    ///     step, which is the "where clear" rule: vibrato-sized wobbles are dropped.
    /// </summary>
    private static List<BendValue> BendsFor(MidiFrettedNote note, List<MidiPitchBendEvent> bends,
        FractionalPosition cursor, int tpq)
    {
        var end = note.StartTicks + note.LengthTicks;
        var channel = bends.Where(b => b.Channel == note.Channel).ToList();
        var before = channel.Where(b => b.Ticks <= note.StartTicks).ToList();
        var points = new List<(long Ticks, double Step)>();
        if (before.Count > 0) points.Add((note.StartTicks, Round(before[^1].Semitones)));
        foreach (var bend in channel.Where(b => b.Ticks > note.StartTicks && b.Ticks < end))
            points.Add((bend.Ticks, Round(bend.Semitones)));

        if (!points.Any(p => p.Step >= BendStepResolution)) return [];

        var result = new List<BendValue>();
        double? previous = null;
        foreach (var (ticks, step) in points)
        {
            if (previous == step) continue;
            result.Add(new BendValue(cursor + Beats(ticks, tpq), step));
            previous = step;
        }

        return result;
    }

    private static double Round(double semitones) =>
        Math.Max(0, Math.Round(semitones / BendStepResolution) * BendStepResolution);
}
