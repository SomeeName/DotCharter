using DotCharter.Localization;
using DotCharter.Services.Editing.Highway;
using DotCharter.Services.Editing.Tempo;
using DotCharter.Services.Editing.Tracks;
using DotCharter.Services.Parsing.Midi;
using DotCharter.Services.State;

namespace DotCharter.Services.Editing.ExternalPaste;

/// <summary>What <see cref="GuitarProClipboardPaste.TryPasteAsync" /> did.</summary>
public enum ClipboardPasteKind
{
    /// <summary>Nothing from another program to paste: use the chart clipboard as before.</summary>
    None,

    /// <summary>A MIDI clip was handled: pasted, or refused with a status note.</summary>
    PastedMidi,

    /// <summary>A Guitar Pro file is on the clipboard: open the tab import for <see cref="ClipboardPasteResult.TabFilePath" />.</summary>
    OpenTabImport,

    /// <summary>A clip was there but could not be read; the status rail says why.</summary>
    Failed
}

public sealed record ClipboardPasteResult(ClipboardPasteKind Kind, string? TabFilePath = null)
{
    public static ClipboardPasteResult None { get; } = new(ClipboardPasteKind.None);
}

/// <summary>
///     Ctrl+V of a Guitar Pro copy. Guitar Pro puts a file drop of a
///     temporary <c>.mid</c> on the clipboard (its own <c>app/gp</c> format is a
///     one-byte marker with no data) and deletes the file soon after, so the file is
///     read the moment the paste runs. The MIDI carries pitch, rhythm, lengths and
///     pitch bends only: strings and frets are chosen by the MIDI import's own rule
///     (<see cref="MidiToDraftConverter.AssignStrings" />), starting from the hand
///     position the chart already has at the cursor. A dropped Guitar Pro FILE
///     (<c>.gp</c>, <c>.gp5</c>, ...) goes to the real tab import instead.
///     <para>
///     The chart's own clipboard keeps priority while the system clipboard has not
///     changed since the last chart copy; where the platform cannot report changes,
///     a chart copy always wins.
///     </para>
/// </summary>
public sealed class GuitarProClipboardPaste
{
    /// <summary>Lower-case, dot-prefixed; the tab import's own set.</summary>
    public static IReadOnlyList<string> TabExtensions { get; } =
        [".gp", ".gpx", ".gp7", ".gpa", ".gp5", ".gp4", ".gp3"];

    public static IReadOnlyList<string> MidiExtensions { get; } = [".mid", ".midi"];

    private const int NeutralHandFret = 3;

    private readonly IClipboardFileSource _files;
    private readonly IClipboardService _chartClipboard;
    private readonly ProjectState _projectState;
    private readonly ITrackContextRegistry _tracks;
    private readonly ITempoService _tempo;
    private readonly IHighwayEditingService _highway;
    private readonly ILocalizationService _localization;
    private readonly IAppLogger _logger;
    private readonly string _scratchDirectory;
    private long? _stampAtChartCopy;

    public GuitarProClipboardPaste(
        IClipboardFileSource files,
        IClipboardService chartClipboard,
        ProjectState projectState,
        ITrackContextRegistry tracks,
        ITempoService tempo,
        IHighwayEditingService highway,
        ILocalizationService localization,
        IAppLogger logger,
        string? scratchDirectory = null)
    {
        _files = files;
        _chartClipboard = chartClipboard;
        _projectState = projectState;
        _tracks = tracks;
        _tempo = tempo;
        _highway = highway;
        _localization = localization;
        _logger = logger;
        _scratchDirectory = scratchDirectory ?? Path.Combine(Path.GetTempPath(), "DotCharter", "clipboard");
        _chartClipboard.Copied += () => _stampAtChartCopy = _files.ChangeStamp;
    }

    /// <summary>
    ///     Pastes the system clipboard's MIDI clip at <paramref name="timeMs" />, or
    ///     reports a Guitar Pro file to import. <see cref="ClipboardPasteKind.None" />
    ///     means the caller pastes the chart clipboard as before.
    /// </summary>
    public async Task<ClipboardPasteResult> TryPasteAsync(double timeMs, int gridDivisor)
    {
        if (_chartClipboard.HasData && (_files.ChangeStamp is not { } stamp || stamp == _stampAtChartCopy))
            return ClipboardPasteResult.None;

        IReadOnlyList<string> paths;
        try
        {
            paths = await _files.GetFilePathsAsync();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
                                       or System.Runtime.InteropServices.COMException)
        {
            _logger.Warning(AppLogCategory.Editing, "System clipboard could not be read", ex);
            return ClipboardPasteResult.None;
        }

        if (paths.FirstOrDefault(p => HasExtension(p, TabExtensions)) is { } tab)
            return CopyTabForImport(tab);
        if (paths.FirstOrDefault(p => HasExtension(p, MidiExtensions)) is not { } midi)
            return ClipboardPasteResult.None;

        byte[] data;
        try
        {
            data = await File.ReadAllBytesAsync(midi);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.Warning(AppLogCategory.Editing, $"Guitar Pro clip '{midi}' could not be read", ex);
            _projectState.SetMessage(_localization.Format("ClipboardGp_ReadFailed", ex.Message), StatusSeverity.Error);
            return new ClipboardPasteResult(ClipboardPasteKind.Failed);
        }

        PasteMidi(data, timeMs, gridDivisor);
        return new ClipboardPasteResult(ClipboardPasteKind.PastedMidi);
    }

    /// <summary>
    ///     Parses <paramref name="data" /> and pastes its notes at the snapped cursor as
    ///     ONE undo step. Returns the number of notes pasted (0 when nothing fit).
    /// </summary>
    public int PasteMidi(byte[] data, double timeMs, int gridDivisor)
    {
        MidiFileData file;
        try
        {
            file = MidiFileParser.Parse(data);
        }
        catch (MidiParseException ex)
        {
            _logger.Warning(AppLogCategory.Editing, "Guitar Pro clip is not a readable MIDI file", ex);
            _projectState.SetMessage(_localization.Format("ClipboardGp_ReadFailed", ex.Message), StatusSeverity.Error);
            return 0;
        }

        var track = _tracks.FocusedTrack
                    ?? (_projectState.ActiveArrangement is { } active ? _tracks.GetOrCreate(active) : null);
        if (track == null)
        {
            _logger.Info(AppLogCategory.Editing, "Guitar Pro paste skipped: no focused or active track.");
            return 0;
        }

        var cursor = _tempo.SnapToGrid(timeMs, track.Beats, gridDivisor);
        var notes = MidiClipPlacement.Place(file, track.Arrangement, cursor, HandFretNear(track, cursor));
        if (notes.Count == 0)
        {
            _projectState.SetMessage(_localization.Format("ClipboardGp_NothingToPaste"), StatusSeverity.Warning);
            return 0;
        }

        _highway.CommitHandShapeDragAndDrop([], notes, [], [], [], [], [], [], preserveUnpastedSounds: true);

        var beat = cursor.BeatId >= 0 && cursor.BeatId < track.Beats.Count ? track.Beats[cursor.BeatId] : null;
        var pasted = _localization.Format("ClipboardGp_Pasted", notes.Count);
        if (MidiClipPlacement.DescribeMeterDifference(file, beat) is { } meter)
        {
            _projectState.SetMessage(
                pasted + " " + _localization.Format("ClipboardGp_MeterDiffers", meter.Clip, meter.Chart),
                StatusSeverity.Warning);
        }
        else
        {
            _projectState.SetMessage(pasted);
        }

        _logger.Info(AppLogCategory.Editing,
            $"Pasted Guitar Pro MIDI clip into '{track.Arrangement.Name}' at {cursor}: notes={notes.Count}, tracks={file.Tracks.Count}, tempos={file.TempoEvents.Count}, signatures={file.TimeSignatureEvents.Count}.");
        return notes.Count;
    }

    /// <summary>The hand position the chart has at the cursor: the last fret anchor
    /// at or before it, else the last fretted note before it, else a neutral fret.</summary>
    private static int HandFretNear(TrackEditorContext track, FractionalPosition cursor)
    {
        var anchor = track.Anchors.Where(a => a.Position <= cursor).OrderBy(a => a.Position).LastOrDefault();
        if (anchor != null) return anchor.Fret;
        var note = track.Notes.Where(n => n.Position <= cursor && n.Fret > 0).OrderBy(n => n.Position).LastOrDefault();
        return note?.Fret ?? NeutralHandFret;
    }

    private ClipboardPasteResult CopyTabForImport(string path)
    {
        try
        {
            Directory.CreateDirectory(_scratchDirectory);
            var copy = Path.Combine(_scratchDirectory, Path.GetFileName(path));
            File.Copy(path, copy, overwrite: true);
            _logger.Info(AppLogCategory.Editing, $"Guitar Pro file on the clipboard, opening the tab import: '{copy}'.");
            return new ClipboardPasteResult(ClipboardPasteKind.OpenTabImport, copy);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.Warning(AppLogCategory.Editing, $"Guitar Pro file '{path}' could not be copied", ex);
            _projectState.SetMessage(_localization.Format("ClipboardGp_ReadFailed", ex.Message), StatusSeverity.Error);
            return new ClipboardPasteResult(ClipboardPasteKind.Failed);
        }
    }

    private static bool HasExtension(string path, IReadOnlyList<string> extensions) =>
        extensions.Contains(Path.GetExtension(path).ToLowerInvariant());
}
