namespace DotCharter.Services.Editing.Arrangements;

/// <summary>
///     The tuning an arrangement is converted to: the number of strings and one offset per string, lowest first, in
///     the same steps as the arrangement settings dialog (<see cref="Arrangement.TuningPitches" />). A null
///     <paramref name="Name" /> names the copy after the source and its new open strings.
/// </summary>
public sealed record TuningConversionTarget(int StringCount, IReadOnlyList<int> Offsets, string? Name = null)
{
    /// <summary>The most strings a target may have.</summary>
    public const int MaxStrings = StandardOpenStrings.MaxStringCount;

    /// <summary>True when the count is 1 to <see cref="MaxStrings" /> and there is one offset per string.</summary>
    public bool IsValid => StringCount is >= 1 and <= MaxStrings && Offsets.Count == StringCount;

    private static readonly int[] BassCounts = [4, 5];
    private static readonly int[] GuitarCounts = [6, 7];

    /// <summary>
    ///     The targets the Arrangements menu offers: every tuning preset (<see cref="ArrangementSettingsEdit.TuningPresets" />)
    ///     on a four- and five-string bass, or on a six- and seven-string guitar.
    /// </summary>
    public static IReadOnlyList<TuningConversionTarget> Presets(bool bass) =>
    [
        .. (bass ? BassCounts : GuitarCounts).SelectMany(count => ArrangementSettingsEdit.TuningPresets
            .Select(preset => ArrangementSettingsEdit.PresetOffsets(preset, count, bass))
            .OfType<int[]>()
            .Select(offsets => new TuningConversionTarget(count, offsets)))
    ];

    /// <summary>The open strings, lowest first ("E A D G").</summary>
    public string OpenStrings => string.Join(" ", TuningUtilities.GetTuningNames(StringCount, [.. Offsets]));
}

/// <summary>What a line of the conversion report is about.</summary>
public enum TuningConversionNoteKind
{
    /// <summary>A figure (or a single note) was out of range and moved up by <see cref="TuningConversionNote.Semitones" />.</summary>
    OctaveUp,

    /// <summary>A figure (or a single note) was out of range and moved down.</summary>
    OctaveDown,

    /// <summary>A slide that stayed on one string now goes on to the next note on another string.</summary>
    SlideCrossesStrings,

    /// <summary>A hammer-on or pull-off whose note was on the string before it now sits on another string.</summary>
    LegatoCrossesStrings,

    /// <summary>A note the new tuning cannot play in any octave, or a chord note with no string left; it was left out.</summary>
    Dropped
}

/// <summary>
///     One line of the conversion report: what happened, in which measure (1-based) and at which chart position.
///     <see cref="Count" /> is how many notes moved for an octave line (the busiest difficulty level's count);
///     <see cref="Semitones" /> is how far they moved (12 or 24).
/// </summary>
public sealed record TuningConversionNote(TuningConversionNoteKind Kind, int Measure, FractionalPosition Position, int Count = 1,
    int Semitones = 0)
{
    /// <summary>The line in plain English, for the log and the MCP step's notes.</summary>
    public string Describe() => Kind switch
    {
        TuningConversionNoteKind.OctaveUp => $"measure {Measure}: {Notes(Count)} moved up {Octaves(Semitones)}",
        TuningConversionNoteKind.OctaveDown => $"measure {Measure}: {Notes(Count)} moved down {Octaves(Semitones)}",
        TuningConversionNoteKind.SlideCrossesStrings => $"measure {Measure}: a slide now crosses strings",
        TuningConversionNoteKind.LegatoCrossesStrings => $"measure {Measure}: a hammer-on or pull-off now crosses strings",
        _ => $"measure {Measure}: a note the new tuning cannot play was left out"
    };

    private static string Notes(int count) => count == 1 ? "1 note" : $"{count} notes";

    private static string Octaves(int semitones) => Math.Abs(semitones) >= 24 ? "two octaves" : "an octave";
}

/// <summary>The converted copy (not yet in the project) and its report, in chart order.</summary>
public sealed record TuningConversionResult(Arrangement Arrangement, IReadOnlyList<TuningConversionNote> Report)
{
    /// <summary>How many report lines are octave moves.</summary>
    public int OctaveMoves => Report.Count(n => n.Kind is TuningConversionNoteKind.OctaveUp or TuningConversionNoteKind.OctaveDown);

    /// <summary>How many report lines are slides or hammer-ons/pull-offs that now cross strings.</summary>
    public int Crossings => Report.Count(n =>
        n.Kind is TuningConversionNoteKind.SlideCrossesStrings or TuningConversionNoteKind.LegatoCrossesStrings);
}
