using System.Globalization;
using Avalonia;
using Avalonia.Threading;
using DotCharter.Analysis.Features;
using DotCharter.Rendering.Text;
using DotCharter.Services.Audio.Features;
using DotCharter.Services.Audio.SongForm;

namespace DotCharter.UI.Editing.StemPitch;

/// <summary>Why the stem pitch lane shows a map, a placeholder or a reason.</summary>
public enum StemPitchLaneStatus
{
    /// <summary>No arrangement is open.</summary>
    NoChart,

    /// <summary>The song has no lossless stem for this arrangement on disk.</summary>
    NoStem,

    /// <summary>The only stem is an Opus playback file, which is never read for pitch.</summary>
    OpusOnly,

    /// <summary>The stem is being read in the background; the lane shows a placeholder.</summary>
    Loading,

    /// <summary>The map is ready.</summary>
    Ready,

    /// <summary>The stem could not be read.</summary>
    Failed
}

/// <summary>
///     The charting view's stem pitch lane: the stem's pitch map, the chart's notes as lines over it and the marks
///     of the stem checks. The stem is picked by arrangement type (bass, guitar, other; the chip cycles through the other
///     lossless stems on disk) and read ONCE per stem file in the background through the shared
///     <see cref="StemPitchTrackStore" /> (the same reading the MCP stem checks use, so the lane and the tools agree).
///     Nothing is read while scrolling or playing: a frame only compares what it was given with what it has, and the
///     note lines and marks are rebuilt when the chart's revision changes. Stems are never separated, and Opus playback
///     stems are never read.
/// </summary>
public sealed class StemPitchLane
{
    /// <summary>The characters the lane's labels and readouts use besides its localized captions.</summary>
    public const string Glyphs = "ABCDEFG#0123456789+-−¢·:";

    private readonly StemPitchTrackStore _store;
    private readonly Action<Action> _post;
    private readonly Dictionary<ArrangementType, string> _picked = [];
    private readonly List<StemPitchSegment> _lines = [];
    private List<StemFile> _candidates = [];
    private List<object> _markSounds = [];
    private List<StemLaneNote> _struck = [];
    private object? _stemsKey;
    private string _stemsPath = "";
    private int _stemsCount = -1;
    private string _stemsAudio = "";
    private ArrangementType _stemsType;
    private string? _loadedPath;
    private object? _linesLevel;
    private long _linesRevision = -1;
    private StemAnalysis? _marksFor;
    private long _marksRevision = -1;
    private CancellationTokenSource? _readCts;
    private CancellationTokenSource? _marksCts;
    private Task _readTask = Task.CompletedTask;
    private Task _marksTask = Task.CompletedTask;
    private string _labelCulture = "";
    private string _label = "";

    public StemPitchLane() : this(new StemPitchTrackStore(), action => Dispatcher.UIThread.Post(action))
    {
    }

    /// <summary>A lane over <paramref name="store" />; <paramref name="post" /> runs a finished read's result on the UI thread.</summary>
    public StemPitchLane(StemPitchTrackStore store, Action<Action> post)
    {
        _store = store;
        _post = post;
    }

    /// <summary>Asked for a new frame when a background read finishes.</summary>
    public Action? Redraw { get; set; }

    public StemPitchLaneStatus Status { get; private set; } = StemPitchLaneStatus.NoChart;

    /// <summary>The stem the lane reads (or would read), for its chip and messages.</summary>
    public string StemName { get; private set; } = "";

    /// <summary>The lossless stems on disk the chip cycles through.</summary>
    public IReadOnlyList<string> Candidates => [.. _candidates.Select(c => c.Name)];

    /// <summary>The pitch map, once read.</summary>
    public StemPitchMap? Map { get; private set; }

    /// <summary>The shared analysis behind the map, once read.</summary>
    public StemAnalysis? Analysis { get; private set; }

    /// <summary>The stem checks' marks, in time order.</summary>
    public IReadOnlyList<StemPitchMark> Marks { get; private set; } = [];

    /// <summary>The note lines, ordered by start time.</summary>
    public IReadOnlyList<StemPitchSegment> Lines => _lines;

    /// <summary>The longest line, so a draw can start its search that far before the view.</summary>
    public double LongestLineMs { get; private set; }

    /// <summary>The semitones the lane shows.</summary>
    public (int Low, int High) Rows { get; private set; } = (28, 76);

    /// <summary>Where the lane was last drawn.</summary>
    public StemPitchLaneGeometry Geometry { get; } = new();

    /// <summary>The stem chip (caption and stem name) where it was last drawn; a click on it picks the next stem.</summary>
    public Rect Chip { get; set; }

    /// <summary>The pointer's readout ("A2 +12¢ · stem A2 −4¢"), empty when the pointer is off the lane.</summary>
    public string HoverText { get; private set; } = "";

    /// <summary>The mark under the pointer, or -1.</summary>
    public int HoveredMark { get; private set; } = -1;

    /// <summary>Completes when every background read started so far has finished (tests wait on it).</summary>
    public Task Idle => Task.WhenAll(_readTask, _marksTask);

    /// <summary>The lane's caption in the UI language.</summary>
    public string Label(ILocalizationService localization)
    {
        var culture = localization.Culture.Name;
        if (culture == _labelCulture) return _label;
        _labelCulture = culture;
        _label = localization["Ribbon_StemPitch"];
        return _label;
    }

    /// <summary>The placeholder or reason the lane prints instead of (or while waiting for) its map; empty when ready.</summary>
    public string Message(ILocalizationService localization)
    {
        var key = Status switch
        {
            StemPitchLaneStatus.NoChart or StemPitchLaneStatus.NoStem => "StemPitchLane_NoStem",
            StemPitchLaneStatus.OpusOnly => "StemPitchLane_OpusOnly",
            StemPitchLaneStatus.Loading => "StemPitchLane_Loading",
            StemPitchLaneStatus.Failed => "StemPitchLane_Failed",
            _ => null
        };
        return key is null ? "" : string.Format(CultureInfo.CurrentCulture, localization[key], StemName);
    }

    /// <summary>Adds the caption's, the messages' and the readout's glyphs to the chart font before a frame draws them.</summary>
    public void RegisterGlyphs(ChartFontAtlas atlas, ILocalizationService localization)
    {
        atlas.RegisterCharacters(Label(localization));
        atlas.RegisterCharacters(Glyphs);
        atlas.RegisterCharacters(Message(localization));
        atlas.RegisterCharacters(StemName);
    }

    /// <summary>
    ///     Brings the lane up to date with the open chart. Cheap when nothing changed (reference and number compares); a
    ///     new stem or chart revision starts its read in the background.
    /// </summary>
    public void Update(ChartProject? project, Arrangement? arrangement, ChartLevel? level, IList<BeatMarker> beats, long revision, string projectPath,
        string audioFile)
    {
        if (project is null || arrangement is null)
        {
            Status = StemPitchLaneStatus.NoChart;
            return;
        }

        if (!ReferenceEquals(_stemsKey, arrangement) || _stemsPath != projectPath || _stemsAudio != audioFile
            || _stemsCount != project.Stems.Count || _stemsType != arrangement.ArrangementType)
        {
            _stemsKey = arrangement;
            _stemsPath = projectPath;
            _stemsAudio = audioFile;
            _stemsCount = project.Stems.Count;
            _stemsType = arrangement.ArrangementType;
            Rows = StemPitchLaneGeometry.RowsFor(Enumerable.Range(0, arrangement.StringCount)
                .Select(s => SoundingPitch.SoundingMidiFor(arrangement, s, 0)).OfType<int>());
            LocateStem(project, arrangement.ArrangementType);
        }

        if (level is not null && (!ReferenceEquals(level, _linesLevel) || revision != _linesRevision))
        {
            _linesLevel = level;
            _linesRevision = revision;
            BuildLines(arrangement, level, beats);
        }

        if (Analysis is { } analysis && (!ReferenceEquals(analysis, _marksFor) || _marksRevision != _linesRevision)) StartMarks(analysis);
    }

    /// <summary>The chip: the next lossless stem on disk for this arrangement type; false when there is no other.</summary>
    public bool PickNext()
    {
        if (_candidates.Count < 2 && (_candidates.Count == 0 || _candidates[0].Name == StemName)) return false;
        var at = _candidates.FindIndex(c => c.Name == StemName);
        var next = _candidates[(at + 1) % _candidates.Count];
        _picked[_stemsType] = next.Name;
        StartRead(next);
        return true;
    }

    /// <summary>The mark under <paramref name="point" /> where the lane was last drawn, or -1.</summary>
    public int MarkAt(Point point) => Geometry.MarkAt(Marks, point);

    /// <summary>
    ///     A click on mark <paramref name="index" />: its chart note (or chord) becomes the selection. False for a pluck
    ///     with no note, whose spot the caller seeks to instead.
    /// </summary>
    public bool SelectMark(int index, ISelectionService selection)
    {
        ArgumentNullException.ThrowIfNull(selection);
        if (index < 0 || index >= Marks.Count || Marks[index].Note < 0 || Marks[index].Note >= _markSounds.Count) return false;
        selection.ClearSelections();
        switch (_markSounds[Marks[index].Note])
        {
            case GuitarNote note:
                selection.SelectedNotes.Add(note);
                break;
            case Chord chord:
                selection.SelectedChords.Add(chord);
                break;
        }

        return true;
    }

    /// <summary>The pointer over the lane: the mark under it and the readout (the pitch under it and the stem's measured pitch).</summary>
    public void Hover(Point point)
    {
        HoveredMark = MarkAt(point);
        var pitch = Geometry.PitchAt(point.Y);
        var text = PitchText(pitch);
        if (Analysis?.FinePitch(Geometry.MsAt(point.X)) is { } measured) text += " · " + PitchText(measured.Midi);
        HoverText = text;
    }

    /// <summary>The pointer left the lane.</summary>
    public void ClearHover()
    {
        HoveredMark = -1;
        HoverText = "";
    }

    /// <summary>A pitch as a note name and cents from it: "A2 +12¢".</summary>
    public static string PitchText(double midi)
    {
        var note = (int)Math.Round(midi);
        var cents = (int)Math.Round((midi - note) * 100);
        return string.Create(CultureInfo.InvariantCulture, $"{SoundingPitch.NameFor(note)} {(cents < 0 ? "−" : "+")}{Math.Abs(cents)}¢");
    }

    /// <summary>The stem an arrangement type reads unless the user picked another: bass, guitar or other.</summary>
    public static string PreferredStem(ArrangementType type) => type switch
    {
        ArrangementType.Bass => "bass",
        ArrangementType.Lead or ArrangementType.Rhythm or ArrangementType.Combo => "guitar",
        _ => "other"
    };

    private void LocateStem(ChartProject project, ArrangementType type)
    {
        var preferred = _picked.TryGetValue(type, out var p) ? p : PreferredStem(type);
        StemName = preferred;
        IReadOnlyList<StemFile> found;
        try
        {
            var declared = project.Stems.Select(s => new Stem { Name = s.Name, Path = s.Path, Offset = s.Offset }).ToList();
            found = StemLoudnessReader.Locate(declared, _stemsPath.Length > 0 ? _stemsPath : null, _stemsAudio).Found;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            found = [];
        }

        _candidates = [.. found.Where(f => !IsOpus(f.Path))];
        var match = _candidates.FirstOrDefault(c => c.Name.Equals(preferred, StringComparison.OrdinalIgnoreCase));
        if (match is not null)
        {
            StartRead(match);
            return;
        }

        CancelRead();
        Map = null;
        Analysis = null;
        Marks = [];
        _loadedPath = null;
        Status = found.Any(f => IsOpus(f.Path) && f.Name.Equals(preferred, StringComparison.OrdinalIgnoreCase))
            ? StemPitchLaneStatus.OpusOnly
            : StemPitchLaneStatus.NoStem;
    }

    private void StartRead(StemFile stem)
    {
        StemName = stem.Name;
        if (stem.Path == _loadedPath && Status is StemPitchLaneStatus.Ready or StemPitchLaneStatus.Loading) return;
        CancelRead();
        _loadedPath = stem.Path;
        Map = null;
        Analysis = null;
        Marks = [];
        Status = StemPitchLaneStatus.Loading;
        var cts = new CancellationTokenSource();
        _readCts = cts;
        var path = stem.Path;
        _readTask = Task.Run(() =>
        {
            try
            {
                var analysis = _store.ReadAnalysis(path, StemPitchTrackOptions.Default, cts.Token);
                var map = StemPitchMap.From(analysis.Pitch, cts.Token);
                _post(() => Finish(cts, path, analysis, map, StemPitchLaneStatus.Ready));
            }
            catch (OperationCanceledException)
            {
                // A newer read replaced this one.
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException or UnauthorizedAccessException or InvalidOperationException)
            {
                _post(() => Finish(cts, path, null, null, StemPitchLaneStatus.Failed));
            }
        });
    }

    private void Finish(CancellationTokenSource cts, string path, StemAnalysis? analysis, StemPitchMap? map, StemPitchLaneStatus status)
    {
        if (!ReferenceEquals(cts, _readCts) || path != _loadedPath) return;
        Analysis = analysis;
        Map = map;
        Status = status;
        if (analysis is not null) StartMarks(analysis);
        Redraw?.Invoke();
    }

    private void CancelRead()
    {
        _readCts?.Cancel();
        _readCts = null;
        _marksCts?.Cancel();
        _marksCts = null;
    }

    private void StartMarks(StemAnalysis analysis)
    {
        _marksFor = analysis;
        _marksRevision = _linesRevision;
        _marksCts?.Cancel();
        var cts = new CancellationTokenSource();
        _marksCts = cts;
        var notes = _struck;
        _marksTask = Task.Run(() =>
        {
            try
            {
                var marks = StemPitchMarks.Find(analysis, notes, cancellationToken: cts.Token);
                _post(() =>
                {
                    if (!ReferenceEquals(cts, _marksCts) || !ReferenceEquals(analysis, Analysis)) return;
                    Marks = marks;
                    Redraw?.Invoke();
                });
            }
            catch (OperationCanceledException)
            {
                // A newer chart revision replaced this one.
            }
        });
    }

    // The note lines (every pitched note) and the struck notes the marks check (the MCP's rule: no fret-hand mutes, no
    // harmonics, not the tied end of a linked note; hammer-ons, pull-offs and slide targets are legato).
    private void BuildLines(Arrangement arrangement, ChartLevel level, IList<BeatMarker> beats)
    {
        _lines.Clear();
        var sounds = new List<(double Ms, double EndMs, IGuitarSound Sound, object Owner)>();
        foreach (var n in level.Notes) sounds.Add((Ms(n.Position, beats), Ms(n.Position + n.Sustain, beats), n, n));
        foreach (var c in level.Chords)
        {
            foreach (var cn in c.ChordNotes) sounds.Add((Ms(c.Position, beats), Ms(c.Position + cn.Sustain, beats), cn, c));
        }

        sounds.Sort((a, b) => a.Ms.CompareTo(b.Ms) is var p and not 0 ? p : a.Sound.StringIndex.CompareTo(b.Sound.StringIndex));
        var lastOnString = new Dictionary<int, IGuitarSound>();
        var struck = new List<(double Ms, double EndMs, int Midi, int String, bool Legato, object Owner)>();
        foreach (var (ms, endMs, sound, owner) in sounds)
        {
            lastOnString.TryGetValue(sound.StringIndex, out var before);
            lastOnString[sound.StringIndex] = sound;
            if (sound.Mute == MuteType.Full || sound.Harmonic != HarmonicType.None) continue;
            if (SoundingPitch.SoundingMidiFor(arrangement, sound.StringIndex, sound.Fret) is not { } midi) continue;
            StemPitchNoteLines.Build(LineNote(arrangement, sound, ms, endMs, midi, beats), _lines);
            if (before?.LinkNext == true) continue;
            var legato = sound.Hopo != HopoType.None || (before?.SlideTo is not null && !before.UnpitchedSlide);
            struck.Add((ms, Math.Max(ms, endMs), midi, sound.StringIndex, legato, owner));
        }

        _lines.Sort((a, b) => a.Ms0.CompareTo(b.Ms0));
        LongestLineMs = _lines.Count == 0 ? 0 : _lines.Max(l => l.Ms1 - l.Ms0);
        _struck = [.. struck.Select(s => new StemLaneNote(s.Ms, s.EndMs, s.Midi,
            [.. struck.Where(o => o.Ms == s.Ms && o.String != s.String).Select(o => o.Midi)], s.Legato))];
        _markSounds = [.. struck.Select(s => s.Owner)];
    }

    private static StemPitchLineNote LineNote(Arrangement arrangement, IGuitarSound sound, double ms, double endMs, int midi, IList<BeatMarker> beats)
    {
        var slideTo = sound.SlideTo is { } to ? SoundingPitch.SoundingMidiFor(arrangement, sound.StringIndex, to) : null;
        var slideIn = sound.SlideInFret is { } from ? SoundingPitch.SoundingMidiFor(arrangement, sound.StringIndex, from) : null;
        List<(double, double)>? bends = sound.BendValues.Count == 0
            ? null
            : [.. sound.BendValues.OrderBy(b => b.Position).Select(b => (Ms(b.Position, beats), b.Step))];
        return new StemPitchLineNote(ms, endMs - ms, sound.StringIndex, midi, slideTo, sound.UnpitchedSlide, sound.SlideIn, slideIn, bends);
    }

    private static double Ms(FractionalPosition position, IList<BeatMarker> beats) => TimelineMath.CalculateTimeMs(position, beats);

    private static bool IsOpus(string path) => string.Equals(Path.GetExtension(path), ".opus", StringComparison.OrdinalIgnoreCase);
}
