namespace DotCharter.Services.Parsing.GuitarPro;

/// <summary>
///     The tab-import options threaded through every shared import entry point
///     (gpif <see cref="GpArrangementParser"/>, legacy binary
///     <see cref="GpLegacyImporter"/>, <see cref="GpPostProcessor"/> and the
///     Songsterr converter). Carries the Editor-on-Fire import settings ported
///     from EOF. Built from
///     <see cref="AppConfig"/> via <see cref="FromConfig"/>; <see cref="Default"/>
///     carries EOF's defaults and is used whenever a caller passes none.
///     <para>
///     The tempo option (<c>GpImportDropMidBeatTempoChanges</c>) is NOT here — it
///     is consumed when the UI turns <see cref="GpImportMetadata"/> into a beat
///     map (<see cref="GpBeatMapBuilder"/>). <see cref="ImportTimeSignatures"/>
///     is: the importer must place notes on the same grid that map will have.
///     </para>
/// </summary>
public sealed record GpImportSettings
{
    /// <summary>Drop the sustain of a single note authored shorter than a quarter
    /// note (EOF <c>truncate_short_notes</c>). Default on.</summary>
    public bool TruncateShortNotes { get; init; } = true;

    /// <summary>Drop the sustain of a chord authored shorter than a quarter note
    /// (EOF <c>truncate_short_chords</c>). Default OFF — the handshape convention
    /// already carries chord duration.</summary>
    public bool TruncateShortChords { get; init; }

    /// <summary>Honour the SHORT RESTS a tab writes between repeated attacks —
    /// Rocksmith cannot spell them. A note shorter than a quarter followed by a rest of at most its
    /// own value (and at most a quarter) imports ACCENTED, the charting
    /// convention for staccato; a rest between two identical CHORDS breaks their
    /// shared hand-shape bar instead of being swallowed by it. Default on.</summary>
    public bool PreserveShortRests { get; init; } = true;

    /// <summary>Map a "T"/"S"/"P" beat text to a tap / slap / pop technique on the
    /// beat's note. Default on.</summary>
    public bool BeatTextTechniques { get; init; } = true;

    /// <summary>Import section markers (and qualifying beat texts) as RS phrases +
    /// section EventPoints. Default OFF. Includes GP3-5 measure markers.</summary>
    public bool MarkersToSections { get; init; }

    /// <summary>The beat map will carry the score's time signatures
    /// (<c>AppConfig.GpImportTimeSignatures</c>, passed to
    /// <see cref="GpBeatMapBuilder.Build"/>): a 6/8 bar is six eighth-note beats,
    /// so the importer places its notes in those beats (<see cref="GpMeterGrid"/>).
    /// Off ⇒ every bar is four quarter beats and positions stay in quarter notes.
    /// Default on, as in AppConfig.</summary>
    public bool ImportTimeSignatures { get; init; } = true;

    /// <summary>Import the track's sound switches as tone changes, placed by the tone rules
    /// (<see cref="GpToneChanges"/>). Default on.</summary>
    public bool ImportToneChanges { get; init; } = true;

    /// <summary>A staccato imports as the staccato mark. Off: it imports as nothing (<see cref="GpImportMarks" />).</summary>
    public bool StaccatoMark { get; init; } = true;

    /// <summary>An accent imports as the accent mark. Off: no sound imports accented.</summary>
    public bool AccentMark { get; init; } = true;

    /// <summary>A left-hand tap imports as its mark. Off: it imports as a hammer-on, as before the mark existed.</summary>
    public bool LeftHandTapMark { get; init; } = true;

    /// <summary>A pick scrape imports as its mark. Off: it imports spelled the Rocksmith way (tap, tremolo, unpitched
    /// slide, ignore), as before the mark existed.</summary>
    public bool PickScrapeMark { get; init; } = true;

    /// <summary>What a slide-in imports as: the mark, a start note that slides into the note, or nothing.</summary>
    public GpSlideInImport SlideIns { get; init; } = GpSlideInImport.Mark;

    /// <summary>The fixed start distance a start note falls back to when the hand does not shift
    /// (<c>AppConfig.ExportSlideInFretDistance</c>, as the export uses it).</summary>
    public int SlideInFretDistance { get; init; } = RocksmithSlideIns.DefaultFretDistance;

    /// <summary>EOF defaults, used when a caller passes no settings.</summary>
    public static GpImportSettings Default { get; } = new();

    /// <summary>Projects the persisted <see cref="AppConfig"/> flags onto the
    /// importer-facing settings.</summary>
    public static GpImportSettings FromConfig(AppConfig config) => new()
    {
        TruncateShortNotes = config.GpImportTruncateShortNotes,
        TruncateShortChords = config.GpImportTruncateShortChords,
        PreserveShortRests = config.GpImportPreserveShortRests,
        BeatTextTechniques = config.GpImportBeatTextTechniques,
        MarkersToSections = config.GpImportMarkersToSections,
        ImportTimeSignatures = config.GpImportTimeSignatures,
        ImportToneChanges = config.GpImportToneChanges,
        StaccatoMark = config.GpImportStaccatoMark,
        AccentMark = config.GpImportAccentMark,
        LeftHandTapMark = config.GpImportLeftHandTapMark,
        PickScrapeMark = config.GpImportPickScrapeMark,
        SlideIns = Enum.IsDefined((GpSlideInImport)config.GpImportSlideIns) ? (GpSlideInImport)config.GpImportSlideIns : GpSlideInImport.Mark,
        SlideInFretDistance = config.ExportSlideInFretDistance
    };

    /// <summary>These settings with every note mark imported as a mark: the MCP import keeps the marks whatever the
    /// tab-import switches say.</summary>
    public GpImportSettings WithEveryMark() => this with
    {
        StaccatoMark = true,
        AccentMark = true,
        LeftHandTapMark = true,
        PickScrapeMark = true,
        SlideIns = GpSlideInImport.Mark
    };
}

/// <summary>What a Guitar Pro slide-in imports as (Settings ▸ Files ▸ Tab import).</summary>
public enum GpSlideInImport
{
    /// <summary>The slide-in mark; the Rocksmith export builds the start note.</summary>
    Mark,

    /// <summary>A real start note sliding into the note, as before the mark existed, its fret from the hand position.</summary>
    StartNote,

    /// <summary>Nothing: the note imports plain.</summary>
    Ignore
}
