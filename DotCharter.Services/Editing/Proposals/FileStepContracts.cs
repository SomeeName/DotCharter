using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     Merges a Rocksmith XML file (an arrangement, a vocal track or show lights) into the open project, as File ▸ Import ▸
///     Rocksmith XML does (<see cref="Parsing.Xml.ImportRsXmlAction" />, one undo step). <see cref="FilePath" /> is a full path the
///     MCP server checked exists; the file is read when the step is planned.
/// </summary>
[ChartOperation("Merge a Rocksmith XML file (an arrangement, vocals or show lights) into the open project, as File > Import > Rocksmith XML does.",
    Codes.Malformed)]
public sealed record ImportRsXmlStep(string FilePath, AppConfig Config) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "import-rs-xml";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     The package fields of the Song metadata dialog: a null field stays as it is, an empty text clears it.
///     <see cref="CoverArtPath" /> is the cover's path relative to the project folder, which the MCP server resolved and checked.
/// </summary>
public sealed record PackageMetadataChange(
    string? DlcKey = null,
    string? ArtistSort = null,
    string? TitleSort = null,
    string? AlbumSort = null,
    string? CoverArtPath = null)
{
    /// <summary>True when no field is set.</summary>
    public bool IsEmpty => DlcKey is null && ArtistSort is null && TitleSort is null && AlbumSort is null && CoverArtPath is null;
}

/// <summary>Sets the package fields (DLC key, sort names, cover) as the Song metadata dialog's Save does (<see cref="SetSongMetadataAction" />).</summary>
[ChartOperation("Set the package's DLC key, the artist, title and album sort names or the cover (an image inside the project folder), as the Song metadata dialog's Save does; fields left out stay.",
    Codes.Malformed, Codes.NoChange)]
public sealed record SetPackageMetadataStep(PackageMetadataChange Change) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "set-package-metadata";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     Adds the chosen tracks of a Guitar Pro file as new arrangements, as File ▸ Import ▸ Guitar Pro's "add new" does
///     (<see cref="Import.GuitarPro.GpAddNewImport" />): on the project's tempo map, or on the score's when
///     <see cref="ReplaceTempoMap" /> is set and the beat map is not locked. <see cref="TrackIds" /> null takes every track.
///     <see cref="FilePath" /> is a full path the MCP server checked exists; the file is read when the step is planned.
///     <see cref="ProjectPath" /> (the open project's file) finds the project's audio: when it is the tab's own audio
///     track, a replaced tempo map is lined up with the tab's sync points, as in the editor.
///     With <see cref="Into" /> set, the one chosen track's notes and chords replace those of that arrangement instead
///     (<see cref="Import.GuitarPro.GpNotesReimport" />): everything else stays, and the plan's notes list the spots to check.
///     <see cref="KeepTab" /> (on unless asked off) stores a copy of the file with the project when the proposal is applied, as the dialog does.
/// </summary>
[ChartOperation("Add tracks of a Guitar Pro file as new arrangements, as File > Import > Guitar Pro (add new) does; on the project's tempo map unless replaceGrid asks for the score's. With arrangement, one track's notes replace that arrangement's and the rest stays.",
    Codes.Malformed)]
public sealed record ImportGuitarProStep(string FilePath, IReadOnlyList<int>? TrackIds, bool ReplaceTempoMap, AppConfig Config,
    string? ProjectPath = null, ChartArrangementTarget? Into = null, bool KeepTab = true) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "import-guitar-pro";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     Records a Guitar Pro file as the tab the project came from (<see cref="ChartProject.GpSourceFile" />), as File ▸ Import ▸
///     Guitar Pro (add new) records its file, for a project imported before that was kept: <c>get_tab</c> then reads it without a
///     path. Nothing in the chart changes; it is one undo step. <see cref="FilePath" /> is a full path the MCP server checked exists.
/// </summary>
[ChartOperation("Record a Guitar Pro file as the tab the project came from, so get_tab reads it without a path; changes no chart data and can be undone.",
    Codes.Malformed, Codes.NoChange)]
public sealed record AttachTabStep(string FilePath) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "attach-tab";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     Adds a MIDI file's notes as a new draft arrangement, as File ▸ Import ▸ MIDI does
///     (<see cref="Parsing.Midi.MidiDraftImport" />). <see cref="Track" /> null takes every track; the frets follow the
///     tuning of the arrangement at <see cref="TemplateIndex" /> (the first one when it is out of range).
/// </summary>
[ChartOperation("Add a MIDI file's notes as a new draft arrangement, as File > Import > MIDI does; replaceGrid also takes the MIDI's tempo map.",
    Codes.Malformed, Codes.NoChange)]
public sealed record ImportMidiStep(string FilePath, int? Track, bool IncludeDrums, bool ReplaceBeatGrid, int TemplateIndex, string DraftName)
    : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "import-midi";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     A step that runs one of the app's own audio commands instead of editing the chart: it is planned as a check only,
///     it must be the only step of its proposal, and it runs when the charter applies the proposal in the app
///     (<see cref="ChartProposalHost.ApplyAsync" />, through <see cref="IProjectMediaCommands" />). It cannot be undone.
/// </summary>
public interface IProjectMediaStep;

/// <summary>Attaches an audio file as the song audio, as File ▸ Attach audio does. <see cref="FilePath" /> is a file the client named.</summary>
[ChartOperation("Attach an existing audio file as the song audio, as File > Attach audio does; only step of its proposal; runs when the charter applies it and cannot be undone.",
    Codes.Malformed, Codes.StepFailed)]
public sealed record AttachAudioStep(string FilePath) : ChartOperationStep, IProjectMediaStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "attach-audio";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>Downloads a YouTube video's audio and attaches it, as File ▸ Audio from YouTube does. <see cref="Url" /> is the one the client gave.</summary>
[ChartOperation("Download the audio of the YouTube URL given and attach it as the song audio, as File > Audio from YouTube does; only step of its proposal; runs when the charter applies it and cannot be undone.",
    Codes.Malformed, Codes.StepFailed)]
public sealed record AttachYoutubeAudioStep(string Url) : ChartOperationStep, IProjectMediaStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "attach-youtube-audio";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     Separates the song's stems as Tools ▸ Separate Stems does: the song's <c>.dcstems</c> cache first (stems are never
///     regenerated), a separation only when there is none, saved to the cache after. Made by the <c>separate_stems</c> tool.
/// </summary>
[ChartOperation("Separate the song's stems as Tools > Separate Stems does (the stem cache first, never regenerated); made by the separate_stems tool; runs when the charter applies it.",
    Codes.StepFailed)]
public sealed record SeparateStemsStep : ChartOperationStep, IProjectMediaStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "separate-stems";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     The app's own audio commands a <see cref="IProjectMediaStep" /> runs once the charter applies it. The app implements it
///     over File ▸ Attach audio, File ▸ Audio from YouTube and Tools ▸ Separate Stems; nothing here touches the chart's history.
/// </summary>
public interface IProjectMediaCommands
{
    /// <summary>Why a YouTube download cannot be proposed for <paramref name="url" /> (the feature is off, or it is not a YouTube URL), or null.</summary>
    string? YoutubeRefusal(string url);

    /// <summary>
    ///     Why stems may not be made now, or null: no song audio, any <c>.dcstems</c> archive file exists for the song (current or
    ///     legacy name, stale or not, readable or not),
    ///     the song already has stems, or the stems folder already holds files (nothing is ever regenerated, replaced or deleted).
    /// </summary>
    string? StemsRefusal();

    /// <summary>Attaches <paramref name="filePath" /> as File ▸ Attach audio does; true when it was attached.</summary>
    Task<bool> AttachAudioAsync(string filePath);

    /// <summary>
    ///     Opens File ▸ Audio from YouTube with <paramref name="url" /> filled in, so the charter confirms the rights notice
    ///     and starts the download there; true when the download was attached.
    /// </summary>
    Task<bool> AttachYoutubeAudioAsync(string url);

    /// <summary>Separates the stems as Tools ▸ Separate Stems does, only while <see cref="StemsRefusal" /> is null; true when the song has stems after.</summary>
    Task<bool> SeparateStemsAsync();
}
