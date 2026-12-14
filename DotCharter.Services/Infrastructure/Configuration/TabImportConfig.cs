namespace DotCharter.Services.Infrastructure.Configuration;

/// <summary>
///     The Guitar Pro and tab import options. <see cref="AppConfig" /> derives from it,
///     so the JSON file keeps the same flat names.
/// </summary>
public class TabImportConfig : InspectorLayoutConfig
{
    // NOTE (v0.33.2): GpImportDeadStrumsAsOpenMutes was REMOVED. It zeroed the
    // frets of a fully fret-hand-muted strum, which destroyed the authored shape
    // and forced a bogus all-open chord template; EOF and Charter both preserve
    // the shape, so preserving it is now unconditional (GpPostProcessor.
    // CleanDeadChordNotes). Old config files still carrying the key are fine —
    // System.Text.Json ignores unknown properties on read.

    /// <summary>
    ///     Ported EOF setting <c>eof_gp_import_truncate_short_notes</c>: a single
    ///     note whose authored sustain is SHORTER than one quarter note has its
    ///     sustain dropped on import. Default on (EOF default) — this is also the
    ///     app's pre-existing behaviour, so ON changes nothing; turning it OFF is
    ///     the new capability (short single-note sustains are preserved). Flows
    ///     through <c>GpImportSettings</c> to <c>GpPostProcessor</c>, so
    ///     gpif, legacy binary and Songsterr all honour it. Sounds that need a
    ///     sustain to render a technique (bend / slide / vibrato / tremolo /
    ///     link-next) are never truncated.
    /// </summary>
    public bool GpImportTruncateShortNotes { get; set; } = true;

    /// <summary>
    ///     Ported EOF setting <c>eof_gp_import_truncate_short_chords</c>: a chord
    ///     whose authored sustain is shorter than a quarter note has its sustain
    ///     dropped. Default OFF (EOF default) because the tab-import handshape
    ///     convention already carries a chord's duration on its hand-shape bar and
    ///     renders the chord as a short strike — turning this ON additionally
    ///     drops the sustain of short chords that a sustain-visible technique
    ///     would otherwise keep.
    /// </summary>
    public bool GpImportTruncateShortChords { get; set; }

    /// <summary>
    ///     Honour the SHORT RESTS a tab writes between repeated attacks, which
    ///     Rocksmith has no way to spell. Default ON.
    ///     <para>
    ///     Rocksmith drops a sub-quarter sustain, so a riff written as
    ///     eighth-note / eighth-rest / eighth-note (owner report,
    ///     measures 40-41 of a real GP8 file at 220 bpm) arrives as a run of
    ///     bare strikes with the articulation gone. RS has no staccato mark, and
    ///     the charting convention is to spell staccato as an ACCENT — so a note
    ///     shorter than a quarter followed by a rest of at most its own value (and at most a
    ///     quarter) is imported accented.
    ///     </para>
    ///     <para>
    ///     CHORDS take the other half of the same rule and need no accent: a
    ///     hand-shape bar already carries duration, so a rest between two
    ///     identical strums simply BREAKS the shared bar instead of being
    ///     swallowed by it (<c>ChordHandShapeBuilder</c>'s 2-beat merge gap).
    ///     </para>
    /// </summary>
    public bool GpImportPreserveShortRests { get; set; } = true;

    /// <summary>
    ///     When a new project's audio tags are in a non-Latin script, ask
    ///     MusicBrainz for the official Latin-script artist and title. Default
    ///     ON — the request is anonymous, rate-gated and fire-and-forget, and
    ///     NOTHING is applied automatically: the answer arrives as a suggestion
    ///     the charter accepts with one click, because the artist half is
    ///     reliable and the title half is best-effort.
    /// </summary>
    public bool OnlineLatinNameLookup { get; set; } = true;

    /// <summary>
    ///     Ported EOF setting: a beat text of "T", "S" or "P" (case-insensitive,
    ///     trimmed) marks that note as tap / slap / pop. Default on. gpif and
    ///     legacy binary honour it; Songsterr has no beat-text channel.
    /// </summary>
    public bool GpImportBeatTextTechniques { get; set; } = true;

    /// <summary>
    ///     Ported EOF setting: Guitar Pro section markers (and qualifying beat
    ///     texts) import as RS phrases, and — when the marker name is a valid RS
    ///     section name — also as section EventPoints. Default OFF. gpif only.
    /// </summary>
    public bool GpImportMarkersToSections { get; set; }

    /// <summary>
    ///     The tab import dialog's "Import tone changes" box: a Guitar Pro track's sound switches import as tone
    ///     changes. Default on; the dialog remembers the last choice.
    /// </summary>
    public bool GpImportToneChanges { get; set; } = true;

    /// <summary>Tab import: a staccato imports as the staccato mark. Off: as nothing. Default on.</summary>
    public bool GpImportStaccatoMark { get; set; } = true;

    /// <summary>Tab import: an accent imports as the accent mark. Off: no sound imports accented. Default on.</summary>
    public bool GpImportAccentMark { get; set; } = true;

    /// <summary>Tab import: a left-hand tap imports as its mark. Off: as a hammer-on. Default on.</summary>
    public bool GpImportLeftHandTapMark { get; set; } = true;

    /// <summary>Tab import: a pick scrape imports as its mark. Off: as tap, tremolo, unpitched slide and ignore. Default on.</summary>
    public bool GpImportPickScrapeMark { get; set; } = true;

    /// <summary>
    ///     Tab import: what a slide-in imports as (<c>GpSlideInImport</c>): 0 the mark (default), 1 a start note that
    ///     slides into the note, its fret from the hand position, 2 nothing.
    /// </summary>
    public int GpImportSlideIns { get; set; }

    /// <summary>
    ///     How far (in frets) below/above its note the Rocksmith export starts a
    ///     slide-in (<c>RocksmithSlideIns</c>) when the hand does not shift into it:
    ///     the chart keeps only the mark, and Rocksmith has none. The owner default is 2 (Log Charter's choice); EOF
    ///     uses 1. Valid 1–3 — the export clamps out-of-range values. Shown on
    ///     Settings ▸ Files beside the other Rocksmith export rows.
    /// </summary>
    public int ExportSlideInFretDistance { get; set; } = 2;

    /// <summary>
    ///     Ported EOF setting: import the Guitar Pro time signatures into the
    ///     project's beat map. Default on. When off, the beat map is built as 4/4
    ///     regardless of the file's meters.
    /// </summary>
    public bool GpImportTimeSignatures { get; set; } = true;

    /// <summary>Ported EOF setting: drop tempo changes off a beat when building the beat map (EOF default off).</summary>
    public bool GpImportDropMidBeatTempoChanges { get; set; }
}
