using System.ComponentModel;
using System.Windows.Input;
using DotCharter.Presentation.Dialogs;

namespace DotCharter.Presentation.Contracts.Dialogs;

/// <summary>
///     File ▸ Export Rocksmith package: the target (platform, package form), the
///     arrangements to include, audio, package identity and version, the output file, the pre-export
///     findings, then the build with progress and a result. Export is greyed with its reason on
///     screen while anything blocks it. <see cref="IDialogScreen{TResult}.Result" /> is true when a
///     package was built.
/// </summary>
public interface IRocksmithExportScreen : IDialogScreen<bool>
{
    /// <summary>The export target: the platform and the package form.</summary>
    IExportTarget Target { get; }

    IReadOnlyList<IExportArrangementRow> Arrangements { get; }

    /// <summary>What the Include vocals box shows: ticked only while there is a vocal track to include. Ticking while there is none keeps the choice for later.</summary>
    bool VocalsTicked { get; set; }

    /// <summary>A lyric track exists; without one the vocals box is greyed and says so.</summary>
    bool HasVocals { get; }

    string AudioPath { get; set; }

    /// <summary>The localized main-audio placeholder describing accepted file formats.</summary>
    string MainAudioWatermark { get; }

    string PreviewAudioPath { get; set; }

    /// <summary>Where the auto-cut preview starts, <c>m:ss.fff</c>; blank = automatic (a quarter into the song).</summary>
    string PreviewStartText { get; set; }

    /// <summary>The start text is neither blank nor a readable time; Export is greyed while that holds.</summary>
    bool HasInvalidPreviewStart { get; }

    /// <summary>Fills <see cref="PreviewStartText" /> with the playhead time and keeps it as the song's, one undo step.</summary>
    ICommand PreviewStartAtPlayheadCommand { get; }

    double AudioVolume { get; set; }

    double PreviewVolume { get; set; }

    /// <summary>Measures the main audio and sets <see cref="AudioVolume" /> the way DLC Builder does.</summary>
    ICommand AutoVolumeCommand { get; }

    /// <summary>The same for the preview audio; greyed while there is none.</summary>
    ICommand AutoPreviewVolumeCommand { get; }

    /// <summary>A volume measurement is running (or the last one failed: <see cref="VolumeMessage" />).</summary>
    bool IsMeasuringVolume { get; }

    /// <summary>Why the last Auto volume produced nothing; empty otherwise.</summary>
    string VolumeMessage { get; }

    bool HasVolumeMessage { get; }

    /// <summary>
    ///     Writes the chart as a DLC Builder project (<c>.rs2dlc</c> and its XML) into a folder the user
    ///     picks, for a standard chart that needs an encrypted package. It sits in the warning
    ///     <see cref="IExportTarget.WritesPlainPackage" /> shows.
    /// </summary>
    ICommand ExportDlcBuilderProjectCommand { get; }

    /// <summary>The DLC Builder project gets one level with every note, so DLC Builder generates the levels. No package follows it.</summary>
    bool DlcBuilderHardestLevelOnly { get; set; }

    /// <summary>Where the last DLC Builder project went; empty when none was written.</summary>
    string DlcBuilderProjectMessage { get; }

    bool HasDlcBuilderProjectMessage { get; }

    /// <summary>What the platform choice writes: both file names for PC + Mac, or why
    /// there is no Mac package (PC + Mac then writes PC alone). Empty for PC.</summary>
    string PlatformNote { get; }

    bool HasPlatformNote { get; }

    /// <summary>The ticked arrangements mix RS Extended Range and stock ones; the standard-package box shows.</summary>
    bool OffersStandardPackage { get; }

    /// <summary>Also write a standard package with the stock arrangements alone (on by default).</summary>
    bool WriteStandardPackage { get; set; }

    /// <summary>A ticked stock bass reaches below C1, so the low bass tuning box shows.</summary>
    bool OffersLowBassTuningFix { get; }

    /// <summary>Write such a bass an octave up at A220 in the package; the project is unchanged.</summary>
    bool FixLowBassTuning { get; set; }

    /// <summary>Why the box shows, naming the arrangements.</summary>
    string LowBassTuningReason { get; }

    /// <summary>The warning while the box is cleared: those notes will not register in the game.</summary>
    string LowBassTuningWarning { get; }

    bool HasLowBassTuningWarning { get; }

    string DlcKey { get; set; }

    /// <summary>The song's package version ("1" by default), also followed by an automatically derived
    /// release filename. A filename the user chose keeps its name.</summary>
    string Version { get; set; }

    /// <summary>Where Test export writes; blank uses a "test" folder beside the output file.</summary>
    string TestFolder { get; set; }

    /// <summary>The folder a blank <see cref="TestFolder" /> stands for.</summary>
    string TestFolderWatermark { get; }

    /// <summary>The key derived from the song when the field is left empty.</summary>
    string DlcKeyWatermark { get; }

    string AppId { get; set; }

    string AlbumArtPath { get; set; }

    string OutputPath { get; set; }

    /// <summary>"2 errors, 3 warnings", or that the chart passed.</summary>
    string ValidationSummary { get; }

    bool HasFindings { get; }

    IReadOnlyList<IExportFinding> ValidationItems { get; }

    /// <summary>What the export would drop, change or refuse, listed on request before anything is written.</summary>
    IExportPreview Preview { get; }

    /// <summary>
    /// Closes the export and opens the Inspector's Issues tab, where the whole-project report lists
    ///     every finding (the non-blocking ones too, each with Go to and Fix). Disabled while a build
    ///     runs, and where the host has no Inspector.
    /// </summary>
    ICommand ShowInIssuesCommand { get; }


    /// <summary>
    ///     Why Export is greyed: every failing gate clause (Mac, an error on an included
    ///     arrangement, a short DLC key, missing paths, nothing ticked), one sentence per line, in
    /// that order. Empty when it can run. It is the one place the dialog says any of
    /// them.
    /// </summary>
    string ExportBlockedReason { get; }

    /// <summary>Export is greyed for the reason <see cref="ExportBlockedReason" /> names.</summary>
    bool IsExportBlocked { get; }

    bool IsBuilding { get; }

    double ProgressFraction { get; }

    /// <summary>"Step 3 of 7 — Writing SNG".</summary>
    string ProgressMessage { get; }

    bool HasResult { get; }

    string ResultPath { get; }

    IReadOnlyList<string> ResultWarnings { get; }

    /// <summary>Opens the Tone designer over this dialog.</summary>
    ICommand OpenToneDesignerCommand { get; }

    ICommand BrowseAudioCommand { get; }

    ICommand BrowsePreviewAudioCommand { get; }

    ICommand BrowseAlbumArtCommand { get; }

    ICommand BrowseOutputCommand { get; }

    ICommand ExportCommand { get; }

    ICommand BrowseTestFolderCommand { get; }

    /// <summary>
    ///     A test build like DLC Builder's: into the test folder, version "test"; while the game
    ///     runs it is a new <c>_vN</c> package, otherwise it replaces the earlier test builds.
    /// </summary>
    ICommand TestExportCommand { get; }

    ICommand CancelBuildCommand { get; }

    ICommand OpenOutputFolderCommand { get; }

    /// <summary>Closes; while a build runs it cancels the build instead.</summary>
    ICommand CloseCommand { get; }
}

/// <summary>The export target section: the platform and the package form.</summary>
public interface IExportTarget : INotifyPropertyChanged
{
    IReadOnlyList<IExportChoice> PlatformOptions { get; }

    IExportChoice SelectedPlatformOption { get; set; }

    /// <summary>Encrypted and Plain; without encryption keys, Plain is the only choice.</summary>
    IReadOnlyList<IExportChoice> PackageOptions { get; }

    IExportChoice SelectedPackageOption { get; set; }

    /// <summary>The package picker is enabled when the content permits a choice and encryption is available.</summary>
    bool CanChoosePackage { get; }

    bool WritesExtendedRange { get; }

    /// <summary>
    ///     The PC package will be written unencrypted, by choice or because no encrypted one can be:
    ///     Rocksmith 2014 loads that only with the RS7String mod, and the dialog warns. Never for a
    ///     Mac-only target, whose package is always encrypted.
    /// </summary>
    bool WritesPlainPackage { get; }
}

public interface IExportChoice
{
    string Label { get; }
}

public interface IExportArrangementRow : INotifyPropertyChanged
{
    string Name { get; }

    string TypeLabel { get; }

    bool IsSelected { get; set; }
}

/// <summary>
///     The export dialog's "What the export changes" section: a dry run of the export's own steps on a copy of
///     the chart, listed on request. Shown visibly disabled, with its reason, when there is nothing it can run on.
/// </summary>
public interface IExportPreview : INotifyPropertyChanged
{
    /// <summary>Why <see cref="ListCommand" /> is greyed; empty when it is not.</summary>
    string UnavailableReason { get; }

    bool HasUnavailableReason { get; }

    /// <summary>"3 changes", that the export ships the chart as charted, "Listing changes…", or why the run failed; empty before the first run.</summary>
    string Summary { get; }

    bool HasSummary { get; }

    bool HasRows { get; }

    IReadOnlyList<IExportPreviewRow> Rows { get; }

    /// <summary>Runs the dry run off the UI thread and lists what it found.</summary>
    ICommand ListCommand { get; }
}

/// <summary>One change the export would make: where ("Lead · bar 12 · 0:31.250") and what.</summary>
public interface IExportPreviewRow
{
    string Location { get; }

    string Message { get; }
}

/// <summary>One pre-export finding; one with a time can seek the editor behind the dialog.</summary>
public interface IExportFinding
{
    bool IsError { get; }

    /// <summary>"Rhythm · 1:23.456".</summary>
    string Location { get; }

    string Message { get; }

    bool HasTime { get; }

    ICommand JumpCommand { get; }

    /// <summary>An existing verb repairs this finding.</summary>
    bool HasFix { get; }

    /// <summary>The finding is about a Song metadata field (a title or artist the game's font cannot show).</summary>
    bool HasSongMetadataLink { get; }

    /// <summary>Opens Song metadata over the export; the file name and the findings follow what is saved there.</summary>
    ICommand OpenSongMetadataCommand { get; }

    /// <summary>What Fix will do, for its tooltip: "Auto-fix Lead: …".</summary>
    string FixDescription { get; }

    /// <summary>Runs the fix as ONE undo step and re-checks; a tone finding opens the Tone designer,
    /// except an undefined key with exactly one possible repair, which is renamed in place.</summary>
    ICommand FixCommand { get; }
}
