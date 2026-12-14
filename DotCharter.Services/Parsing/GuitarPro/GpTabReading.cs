using DotCharter.Services.Editing.ChordShapes;
using System.Globalization;
using DotCharter.Core.Linking;

namespace DotCharter.Services.Parsing.GuitarPro;

/// <summary>What one track plays in one bar: each sound as <c>b{beat} s{string}f{fret}</c> plus its techniques, in time order.</summary>
public sealed record GpTabTrackBar(string Track, IReadOnlyList<string> Notes);

/// <summary>A tone switch the tab writes: the track, the tone key the import would give it and the beat in the bar (1 = its start).</summary>
public sealed record GpTabTone(string Track, string Tone, double Beat);

/// <summary>
///     A tempo the tab writes in a bar: where in the bar as a share of it (0 = its start) and as a beat (1 = its start),
///     the BPM, and whether Guitar Pro glides from here to the next tempo (its <c>Linear</c> flag, a ramp).
/// </summary>
public sealed record GpTabTempo(double Position, double Beat, double Bpm, bool Linear);

/// <summary>
///     An audio sync point on a bar: its frame offset into the tab's padded audio track (44.1 kHz frames), where that is in
///     the audio file in ms (the padding taken off), and the tempos Guitar Pro stores with it (0 when not given).
/// </summary>
public sealed record GpTabSync(long FrameOffset, double AudioMs, double ModifiedTempo, double OriginalTempo);

/// <summary>
///     One bar as played (repeats unfolded): the written bar (1-based), which pass, the section or marker text, the tracks
///     that play, the tone switches, the time signature, the tempos written in it and its audio sync point, if any.
/// </summary>
public sealed record GpTabBar(int WrittenBar, int Pass, string Marker, IReadOnlyList<GpTabTrackBar> Tracks, IReadOnlyList<GpTabTone> Tones)
{
    /// <summary>The bar's time signature, as <c>7/8</c>.</summary>
    public string TimeSignature { get; init; } = "4/4";

    public IReadOnlyList<GpTabTempo> Tempos { get; init; } = [];

    public GpTabSync? Sync { get; init; }
}

/// <summary>
///     A Guitar Pro tab read bar by bar, through the same import the File menu runs, so bar <c>i</c> (repeats unfolded) is
///     the bar the add-new import put on chart measure <c>i</c>, whether it replaced the beat map or kept it. Notes are
///     grouped by the score's own bars, so a chart grid that starts later or runs at another tempo still lines up.
///     Tone switches are the written ones (gpif files only; the binary GP3 to GP5 formats carry none the import reads).
/// </summary>
public sealed record GpTabReading(IReadOnlyList<string> Tracks, IReadOnlyList<GpTabBar> Bars)
{
    /// <summary>
    ///     The score metadata the import read: the audio track's padding, the SHA-1 of its source file and where the
    ///     archive keeps it, for <see cref="GpTabAudio.IsProjectAudio" />.
    /// </summary>
    public GpImportMetadata Metadata { get; init; } = new();

    /// <summary>Reads every track of the tab at <paramref name="path" />; throws when it is not a score the import reads.</summary>
    public static GpTabReading Read(IChordNamingPolicy policy, string path)
    {
        var importer = new GpImporter(policy);
        var tracks = importer.GetAvailableTracks(path);
        var settings = GpImportSettings.Default with { ImportToneChanges = false };
        var result = importer.ImportTracksWithMetadata(path, [.. tracks.Select(t => t.Id)], settings);
        var meta = result.Metadata;
        var measures = MeasureGrid.Build(GpBeatMapBuilder.Build(meta, 120, 0, settings.ImportTimeSignatures));
        var starts = measures.Select(m => m.StartBeat).ToArray();
        var count = meta.Bars.Count;

        var notes = new List<(string Track, int Bar, double At, string Text)>();
        foreach (var arrangement in result.Arrangements)
        {
            var level = arrangement.Levels.MaxBy(l => l.Notes.Count + l.Chords.Count);
            if (level == null) continue;
            var flags = result.SlideFlags;
            var sounds = level.Notes.Select(n => (n.Position, Text: Sound(n, flags)))
                .Concat(level.Chords.Select(c => (c.Position, Text: string.Join("+", c.ChordNotes.OrderBy(n => n.StringIndex).Select(n => Sound(n, flags))))));
            foreach (var (position, text) in sounds)
            {
                var bar = BarOf(starts, position.DoubleValue);
                if (bar >= count) continue;
                var beat = position.DoubleValue - starts[bar] + 1;
                notes.Add((arrangement.Name, bar, beat, $"b{Beat(beat)} {text}"));
            }
        }

        var tones = Tones(path, tracks, meta);
        var names = result.Arrangements.Select(a => a.Name).ToList();
        var bars = new List<GpTabBar>(count);
        for (var i = 0; i < count; i++)
        {
            var info = meta.Bars[i];
            var played = names.Select(name => new GpTabTrackBar(name,
                    [.. notes.Where(n => n.Bar == i && n.Track == name).OrderBy(n => n.At).Select(n => n.Text)]))
                .Where(t => t.Notes.Count > 0).ToList();
            var bar = i;
            var sync = meta.SyncPoints.FirstOrDefault(p => p.BarIndex == bar);
            bars.Add(new GpTabBar(info.SourceBarIndex + 1, info.RepeatPass, info.Marker.Trim(), played,
                [.. tones.Where(t => t.Bar == i).Select(t => t.Tone)])
            {
                TimeSignature = $"{info.BeatsInMeasure}/{info.NoteDenominator}",
                Tempos = [.. meta.TempoPoints.Where(p => p.BarIndex == bar).OrderBy(p => p.BarPosition).Select(p =>
                    new GpTabTempo(Math.Round(p.BarPosition, 4), Math.Round(p.BarPosition * info.BeatsInMeasure + 1, 3), p.Bpm, p.IsLinear))],
                Sync = sync == null ? null : new GpTabSync(sync.FrameOffset,
                    Math.Round(GpBeatMapBuilder.SyncTimeMs(sync, meta.AudioPaddingFrames), 1), sync.ModifiedTempo, sync.OriginalTempo)
            });
        }

        return new GpTabReading(names, bars) { Metadata = meta };
    }

    /// <summary>The written tone switches, once per pass through their bar, with the beat in the bar.</summary>
    private static List<(int Bar, GpTabTone Tone)> Tones(string path, IReadOnlyList<GpTrackInfo> tracks, GpImportMetadata meta)
    {
        var found = new List<(int Bar, GpTabTone Tone)>();
        var ext = Path.GetExtension(path).ToUpperInvariant();
        if (ext is ".GP3" or ".GP4" or ".GP5") return found;
        var doc = GpImporter.LoadScoreDocument(path);
        foreach (var node in doc?.Root?.Element("Tracks")?.Elements("Track") ?? [])
        {
            var id = int.TryParse((string?)node.Attribute("id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : -1;
            var name = tracks.FirstOrDefault(t => t.Id == id)?.Name ?? "";
            foreach (var sw in GpToneChanges.ReadSwitches(node))
            {
                for (var i = 0; i < meta.Bars.Count; i++)
                {
                    var bar = meta.Bars[i];
                    if (bar.SourceBarIndex != sw.Bar) continue;
                    var beat = sw.Offset.DoubleValue * bar.NoteDenominator / 4 + 1;
                    found.Add((i, new GpTabTone(name, sw.Sound, Math.Round(beat, 3))));
                }
            }
        }

        return found;
    }

    private static int BarOf(int[] starts, double beat)
    {
        var bar = 0;
        while (bar + 1 < starts.Length && starts[bar + 1] <= beat + 1e-9) bar++;
        return bar;
    }

    private static string Beat(double beat) => Math.Round(beat, 3).ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>
    ///     A sound as <c>s{string}f{fret}</c>, then its techniques by name, then the tab's own slide flags as
    ///     <c>gpSlide:</c> and their names (<see cref="SlideNames" />).
    /// </summary>
    private static string Sound(IGuitarSound n, IReadOnlyDictionary<IGuitarSound, int> slideFlags)
    {
        var parts = new List<string> { $"s{n.StringIndex}f{n.Fret}" };
        if (n.Mute != MuteType.None) parts.Add(Name(n.Mute));
        if (n.Hopo != HopoType.None) parts.Add(Name(n.Hopo));
        if (n.Harmonic != HarmonicType.None) parts.Add(Name(n.Harmonic) + "Harmonic");
        if (n.BassPicking != BassPickingType.None) parts.Add(Name(n.BassPicking));
        if (n.BendValues.Count > 0) parts.Add("bend" + Beat(n.BendValues.Max(b => b.Step)));
        if (n.SlideTo is { } to) parts.Add((n.UnpitchedSlide ? "unpitchedSlideTo" : "slideTo") + to);
        if (n.Vibrato) parts.Add("vibrato");
        if (n.Tremolo) parts.Add("tremolo");
        if (n.Accent) parts.Add("accent");
        if (n.Staccato) parts.Add("staccato");
        if (n.LeftHandTap) parts.Add("left-hand tap");
        if (n.LinkNext) parts.Add("linkNext");
        if (slideFlags.TryGetValue(n, out var flags) && flags != 0) parts.Add("gpSlide:" + SlideNames(flags));
        return string.Join(" ", parts);
    }

    /// <summary>The bits of Guitar Pro's <c>Slide</c> flags by name, joined by commas; an unknown bit as its number.</summary>
    public static string SlideNames(int flags)
    {
        string[] known = ["shift", "legato", "outDown", "outUp", "inFromBelow", "inFromAbove", "pickScrapeDown", "pickScrapeUp"];
        var names = new List<string>();
        for (var bit = 0; bit < 31; bit++)
        {
            if ((flags & (1 << bit)) == 0) continue;
            names.Add(bit < known.Length ? known[bit] : (1 << bit).ToString(CultureInfo.InvariantCulture));
        }

        return string.Join(",", names);
    }

    private static string Name<T>(T value) where T : struct, Enum
    {
        var text = value.ToString();
        return char.ToLowerInvariant(text[0]) + text[1..];
    }
}
