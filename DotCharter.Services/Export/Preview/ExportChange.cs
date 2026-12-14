namespace DotCharter.Services.Export.Preview;

/// <summary>What kind of change a Rocksmith export makes to a chart on its way into the package.</summary>
public enum ExportChangeKind
{
    /// <summary>The export refuses the arrangement; <see cref="ExportChange.Subject" /> says why.</summary>
    Refused,

    /// <summary>A warning the export's own steps raised (a step that failed, a tone it could not find).</summary>
    Warning,

    /// <summary>No phrases were charted, so the export makes its own; <see cref="ExportChange.After" /> is the count.</summary>
    PhrasesGenerated,

    /// <summary>The chart has one level, so the export fills the difficulty levels; before and after are the counts.</summary>
    LevelsGenerated,

    PhraseRenamed,
    PhraseRemoved,
    PhraseAdded,

    /// <summary>A phrase start had no anchor of its own, so the hand position in force there is copied onto it.</summary>
    AnchorCopiedToPhraseStart,

    AnchorAdded,
    AnchorRemoved,

    /// <summary>A technique the package cannot carry as charted: <see cref="ExportChange.Subject" /> names it.</summary>
    TechniqueChanged,

    NoteRemoved,
    NoteAdded,

    /// <summary>A note ships at another time; <see cref="ExportChange.After" /> is the shift in milliseconds.</summary>
    NoteMoved,

    EventAdded,
    EventRemoved,

    /// <summary>A section marker is added, removed or renamed.</summary>
    SectionChanged,

    /// <summary>The tuning ships shifted (a low bass an octave up); before and after are the cent offsets.</summary>
    TuningShifted
}

/// <summary>
///     One change a Rocksmith export makes, at its spot: the arrangement, the time and the measure (when it has a
///     time), and the words that describe it. <see cref="String" /> and <see cref="Fret" /> name a note's place.
/// </summary>
public sealed record ExportChange(
    ExportChangeKind Kind,
    string Arrangement,
    double? TimeMs = null,
    int? Measure = null,
    string Subject = "",
    string Before = "",
    string After = "",
    int? String = null,
    int? Fret = null);
