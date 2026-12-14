using System.ComponentModel;
using System.Windows.Input;

namespace DotCharter.Presentation.Contracts.Settings;

/// <summary>
///     Settings ▸ Import &amp; export: the files a save writes next to the
///     project, the timed project backup, moving the whole setup to another
///     machine, and the decoded-audio cache that opening a Rocksmith archive
///     fills. The cache readout and the backup status are status, never
///     settings.
/// </summary>
public interface IFilesSettingsScreen : INotifyPropertyChanged
{
    // ── save companions ──────────────────────────────────────────────────

    bool SaveCompanionEof { get; set; }

    bool SaveCompanionEofAudio { get; set; }

    bool SaveCompanionPsarc { get; set; }

    /// <summary>0 PCM, 1 IMA ADPCM.</summary>
    int SaveCompanionPsarcCodecIndex { get; set; }

    bool SaveCompanionRs2Dlc { get; set; }

    /// <summary>Save a 7-/8-string guitar's <c>.xml</c> as a six-string arrangement for EOF and DLC Builder.</summary>
    bool RsXmlSixStringProjection { get; set; }

    /// <summary>Write a phrase that starts on a note between two beats as moveR&lt;N&gt; on the beat before it, in the saved <c>.xml</c> and the DTRS XML bundle.</summary>
    bool RsXmlMoverPhrases { get; set; }

    /// <summary>Write one level with every note to the DTRS XML folder and the DLC Builder project, so DLC Builder generates the levels.</summary>
    bool ExportXmlHardestLevelOnly { get; set; }

    /// <summary>Count each phrase's levels with DLC Builder's trained model instead of its Simple count.</summary>
    bool ExportDdUseMlModel { get; set; }

    /// <summary>Apply DLC Builder's arrangement fixes, on a copy, to every arrangement a Rocksmith export writes.</summary>
    bool ExportApplyDlcBuilderFixes { get; set; }

    // ── opening Rocksmith songs ──────────────────────────────────────────

    /// <summary>Open a .psarc with only its hardest difficulty level.</summary>
    bool PsarcOpenHardestLevelOnly { get; set; }

    // ── Guitar Pro import ────────────────────────────────────────────────

    bool GpImportTruncateShortNotes { get; set; }

    bool GpImportTruncateShortChords { get; set; }

    bool GpImportPreserveShortRests { get; set; }

    bool OnlineLatinNameLookup { get; set; }

    bool GpImportBeatTextTechniques { get; set; }

    bool GpImportMarkersToSections { get; set; }

    bool GpImportTimeSignatures { get; set; }

    bool GpImportDropMidBeatTempoChanges { get; set; }

    /// <summary>The tab's staccato imports as the staccato mark; off, as nothing.</summary>
    bool GpImportStaccatoMark { get; set; }

    /// <summary>The tab's accent imports as the accent mark; off, as nothing.</summary>
    bool GpImportAccentMark { get; set; }

    /// <summary>A left-hand tap imports as its mark; off, as a hammer-on.</summary>
    bool GpImportLeftHandTapMark { get; set; }

    /// <summary>A pick scrape imports as its mark; off, as tap, tremolo, unpitched slide and ignore.</summary>
    bool GpImportPickScrapeMark { get; set; }

    /// <summary>What a slide-in imports as: 0 the mark, 1 a start note and slide, 2 nothing.</summary>
    int GpImportSlideIns { get; set; }

    /// <summary>Frets below or above the target a slide-in starts from, 1 to 3.</summary>
    int ExportSlideInFretDistance { get; set; }

    /// <summary>The yt-dlp program YouTube audio import runs; empty uses the bundled copy. Read on every import.</summary>
    string YtDlpPath { get; set; }

    // ── backups ──────────────────────────────────────────────────────────

    bool AutoBackupEnabled { get; set; }

    int AutoBackupIntervalMinutes { get; set; }

    /// <summary>Auto-backups kept per project, newest first; 0 keeps every one.</summary>
    int AutoBackupKeepCount { get; set; }

    /// <summary>Hidden snapshots of unsaved work for crash recovery. Read on every autosave tick, so it applies at once.</summary>
    bool RecoveryEnabled { get; set; }

    /// <summary>Seconds between recovery snapshots while there are unsaved changes, 5 to 3600.</summary>
    int RecoveryAutosaveSeconds { get; set; }

    IBackupMigratePart Backup { get; }

    // ── decoded song audio ───────────────────────────────────────────────

    /// <summary>"412 songs, 6.1 GB of 8.0 GB", or that the cache is empty; blank before the first measure.</summary>
    string LibraryAudioCacheUsage { get; }

    bool LibraryAudioCacheHasEntries { get; }

    /// <summary>What the last clear did, or why it failed.</summary>
    string LibraryAudioCacheDetail { get; }

    bool HasLibraryAudioCacheDetail { get; }

    ICommand ClearLibraryAudioCacheCommand { get; }

    ICommand RefreshLibraryAudioCacheCommand { get; }

    // ── search ───────────────────────────────────────────────────────────

    /// <summary>Row and group keys the current search filters OUT. Empty when there is no query.</summary>
    IReadOnlySet<string> HiddenKeys { get; }
}

/// <summary>
///     Export the user's whole setup to one zip, or import one back. An import
///     replaces files behind the services that cache them, so the page reloads
///     every tab afterwards.
/// </summary>
public interface IBackupMigratePart : INotifyPropertyChanged
{
    ICommand ExportCommand { get; }

    ICommand ImportCommand { get; }

    bool IsBusy { get; }

    /// <summary>What the last export or import did, or why it failed; empty before one.</summary>
    string StatusText { get; }

    bool HasStatus { get; }
}
