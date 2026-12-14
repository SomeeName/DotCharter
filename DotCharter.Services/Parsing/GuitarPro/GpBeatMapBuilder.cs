namespace DotCharter.Services.Parsing.GuitarPro;

/// <summary>
///     Turns a <see cref="GpImportMetadata"/> (bar meters + tempo automations
///     from Guitar Pro / Songsterr) into a project beat map. Shared by the GP and
///     Songsterr import dialogs so the two Editor-on-Fire toggles apply the same
///     way to both:
///     <list type="bullet">
///         <item><c>importTimeSignatures</c> (EOF <c>import_ts</c>, default on) —
///         when off, every bar is treated as 4/4.</item>
///         <item><c>dropMidBeatTempoChanges</c> (EOF, default off) — when on,
///         tempo changes that do not land on a beat are discarded.</item>
///     </list>
///     Extracted verbatim from the dialogs' former private BuildBeatsFromMetadata
///     so the toggle logic is unit-testable and identical across both paths.
/// </summary>
public static class GpBeatMapBuilder
{
    /// <summary>Tolerance for "this tempo point sits ON that beat". Shared by the
    /// applier's window and <see cref="IsOnBeat"/>, so the toggle that KEEPS an
    /// on-beat change and the pass that APPLIES one cannot disagree about which
    /// points are on a beat.</summary>
    private const double OnBeatEpsilon = 1e-6;

    /// <summary>
    ///     The song's OPENING tempo: the BPM of the tempo point that sorts
    ///     earliest by <c>(BarIndex, BarPosition)</c>, or
    ///     <paramref name="fallback"/> when the file states none.
    ///     <para>
    ///     No caller may spell this <c>TempoPoints.FirstOrDefault()?.Bpm</c>
    ///     — DOCUMENT order, not bar order. <see cref="Build"/> sorts internally,
    ///     so the beat map itself was right, but the value it is HANDED for every
    ///     bar before the first tempo point was whichever point the parser
    ///     happened to append first. `GpMetadataParser` walks
    ///     <c>&lt;Automations&gt;</c> in document order and fans a repeated
    ///     section's automation out over every unfolded pass, and
    ///     `SongsterrConverter` appends its `automations` block AFTER the
    ///     beat-level tempos it read bar by bar — so a score whose bar-0 tempo
    ///     lives in `automations` and whose first beat-level tempo sits at bar 12
    ///     opened at BAR 12's tempo. That value also became `project.Bpm` and the
    ///     transport's BPM, so the whole head of the song played at the wrong
    ///     speed.
    ///     </para>
    ///     The filter is <see cref="Build"/>'s own, so the two cannot disagree
    ///     about which points are usable.
    /// </summary>
    public static double InitialBpm(GpImportMetadata? meta, double fallback)
    {
        var first = meta?.TempoPoints
            .Where(p => double.IsFinite(p.Bpm) && p.Bpm > 0)
            .OrderBy(p => p.BarIndex)
            .ThenBy(p => p.BarPosition)
            .FirstOrDefault();
        return first?.Bpm ?? fallback;
    }

    public static List<BeatMarker> Build(GpImportMetadata meta, double initialBpm, double startOffsetMs,
        bool importTimeSignatures = true, bool dropMidBeatTempoChanges = false)
    {
        var beats = new List<BeatMarker>();
        var bpm = initialBpm > 0 ? initialBpm : 120.0;
        var t = startOffsetMs;

        // Effective bar meters: 4/4 for every bar when TS import is off.
        var bars = meta.Bars
            .Select(b => importTimeSignatures
                ? b
                : new GpBarInfo { BeatsInMeasure = 4, NoteDenominator = 4, TripletFeel = b.TripletFeel })
            .ToList();

        // Tempo points, optionally filtered to on-beat changes only, then sorted
        // by (bar, position) for the same lookup the dialogs did.
        // A non-positive or non-finite tempo point turns `60000.0 / bpm` into
        // Infinity/NaN, so every later BeatMarker.Time is unusable and the grid
        // stops ascending — which BinarySearchBeats assumes. Only the INITIAL
        // bpm was guarded; drop the bad points here too so no caller can feed
        // one in (the metadata parsers each guard at their own read as well).
        var tempoByBar = meta.TempoPoints
            .Where(p => double.IsFinite(p.Bpm) && p.Bpm > 0)
            .Where(p => !dropMidBeatTempoChanges || IsOnBeat(p, bars))
            .OrderBy(p => p.BarIndex)
            .ThenBy(p => p.BarPosition)
            .ToList();
        var barStarts = BarStartsInQuarters(bars);
        var barFirstBeat = new int[bars.Count];
        GpTempoPoint? active = null;

        for (var barIndex = 0; barIndex < bars.Count; barIndex++)
        {
            var bar = bars[barIndex];
            var beatsInMeasure = bar.BeatsInMeasure > 0 ? bar.BeatsInMeasure : 4;
            var noteDenominator = bar.NoteDenominator > 0 ? bar.NoteDenominator : 4;
            barFirstBeat[barIndex] = beats.Count;

            // Apply tempo points whose position is 0 at the start of this bar.
            foreach (var tp in tempoByBar.Where(p => p.BarIndex == barIndex && p.BarPosition <= 0.0001))
            {
                bpm = tp.Bpm;
                active = tp;
            }

            for (var beatInBar = 0; beatInBar < beatsInMeasure; beatInBar++)
            {
                // Tempo points whose position falls in THIS beat's half-open
                // window [posFrac, nextFrac).
                //
                // The lower bound is INCLUSIVE; an exclusive one would drop the most
                // common spelling of all: a change authored exactly ON a beat
                // inside the bar. Such a point equals this window's lower bound
                // and the PREVIOUS window's upper bound, so neither admitted it,
                // and the bar-start pass above only takes `<= 0.0001` — the
                // change vanished and every later beat kept the old tempo, so
                // the rest of the import drifted in wall-clock time. Worse, it
                // made `dropMidBeatTempoChanges` self-contradictory: IsOnBeat
                // KEEPS exactly these points, and then nothing applied them.
                //
                // The epsilon is what makes it hold for a meter whose beats are
                // not binary-exact (1/3 and 2/3 of a 3/4 bar): a file's stored
                // 0.333333 must still land on beat 1, not one beat early.
                var posFrac = (double)beatInBar / beatsInMeasure;
                var nextFrac = (double)(beatInBar + 1) / beatsInMeasure;
                foreach (var tp in tempoByBar
                             .Where(p => p.BarIndex == barIndex && p.BarPosition > 0.0001 &&
                                         p.BarPosition >= posFrac - OnBeatEpsilon &&
                                         p.BarPosition < nextFrac))
                {
                    bpm = tp.Bpm;
                    active = tp;
                }

                if (active is { IsLinear: true })
                {
                    var beatAt = barStarts[barIndex] + beatInBar * 4.0 / noteDenominator;
                    bpm = GlideBpm(active, tempoByBar, barStarts, bars, beatAt) ?? bpm;
                }

                // A fermata on this beat holds it longer, the way Guitar Pro plays it back; the beats after it shift.
                var held = FermataStretch(meta.Fermatas, barIndex, beatInBar * 4.0 / noteDenominator, 4.0 / noteDenominator);
                beats.Add(new BeatMarker
                {
                    Time = t,
                    Bpm = bpm / (1 + held),
                    BeatsInMeasure = beatsInMeasure,
                    NoteDenominator = noteDenominator,
                    IsMeasure = beatInBar == 0,
                    HasFermata = held > 0
                });

                var msPerBeat = 60000.0 / bpm * 4.0 / noteDenominator;
                t += msPerBeat * (1 + held);
            }
        }

        if (meta.UsesTabAudio) AlignToSyncPoints(beats, meta, barFirstBeat);
        return beats;
    }

    /// <summary>The frame rate of Guitar Pro's sync point offsets and audio padding, whatever the audio file's own rate.</summary>
    public const double SyncFramesPerSecond = 44100.0;

    /// <summary>
    ///     Where a sync point puts its bar in the tab's audio file, in milliseconds: its frame offset less the audio
    ///     track's padding (Guitar Pro counts the offsets from the padded start).
    /// </summary>
    public static double SyncTimeMs(GpSyncPoint point, long paddingFrames) =>
        (point.FrameOffset - paddingFrames) * 1000.0 / SyncFramesPerSecond;

    /// <summary>
    ///     How much longer a fermata holds the beat that starts <paramref name="beatAt" /> quarter notes into the bar and
    ///     lasts <paramref name="beatLength" />, as a share of the beat (0 = no fermata). A fermata between two beats holds
    ///     the beat it falls in. The tab's <c>Length</c> is the share; a fermata with none takes its type's usual hold.
    /// </summary>
    private static double FermataStretch(List<GpFermata> fermatas, int barIndex, double beatAt, double beatLength)
    {
        var held = 0.0;
        foreach (var f in fermatas)
        {
            var inBeat = f.BarIndex == barIndex && f.OffsetQuarters >= beatAt - OnBeatEpsilon &&
                         f.OffsetQuarters < beatAt + beatLength - OnBeatEpsilon;
            if (!inBeat) continue;
            held = Math.Max(held, FermataLength(f));
        }

        return held;
    }

    /// <summary>The fermata's extra time as a share of its beat: the tab's length, else short ¼, medium ½, long 1.</summary>
    public static double FermataLength(GpFermata fermata)
    {
        if (double.IsFinite(fermata.Length) && fermata.Length > 0) return Math.Min(fermata.Length, MaxFermataLength);
        return fermata.Type.ToUpperInvariant() switch
        {
            "SHORT" => 0.25,
            "LONG" => 1.0,
            _ => 0.5
        };
    }

    /// <summary>The longest hold a fermata gets, ten beats more, so a broken length cannot stretch the map without end.</summary>
    private const double MaxFermataLength = 10.0;

    /// <summary>
    ///     Lines the beat map up with the tab's own audio track: every bar with a sync point starts at that point's time
    ///     in the audio (<see cref="SyncTimeMs" />). Between two sync points the beats keep their share of the segment,
    ///     so the tempo is scaled to fit and a ramp stays a ramp. The beats before the first sync point move with it; the
    ///     ones after the last are scaled by that point's played tempo over the score's tempo. Each beat's tempo is then
    ///     read off its new spacing.
    /// </summary>
    private static void AlignToSyncPoints(List<BeatMarker> beats, GpImportMetadata meta, int[] barFirstBeat)
    {
        var anchors = new List<(int Beat, double Time, GpSyncPoint Point)>();
        foreach (var point in meta.SyncPoints.OrderBy(p => p.BarIndex))
        {
            if (point.BarIndex < 0 || point.BarIndex >= barFirstBeat.Length) continue;
            var beat = barFirstBeat[point.BarIndex];
            if (beat >= beats.Count || (anchors.Count > 0 && beat <= anchors[^1].Beat)) continue;
            var time = SyncTimeMs(point, meta.AudioPaddingFrames);
            if (anchors.Count > 0 && time <= anchors[^1].Time) continue;
            anchors.Add((beat, time, point));
        }

        if (anchors.Count == 0) return;
        var old = beats.Select(b => b.Time).ToArray();

        var first = anchors[0];
        for (var i = 0; i <= first.Beat; i++) beats[i].Time = old[i] + (first.Time - old[first.Beat]);

        for (var k = 0; k + 1 < anchors.Count; k++)
        {
            var (from, to) = (anchors[k], anchors[k + 1]);
            var scale = (to.Time - from.Time) / (old[to.Beat] - old[from.Beat]);
            for (var i = from.Beat + 1; i <= to.Beat; i++) beats[i].Time = from.Time + (old[i] - old[from.Beat]) * scale;
        }

        var last = anchors[^1];
        var tail = last.Point is { ModifiedTempo: > 0, OriginalTempo: > 0 } p ? p.OriginalTempo / p.ModifiedTempo : 1.0;
        for (var i = last.Beat + 1; i < beats.Count; i++) beats[i].Time = last.Time + (old[i] - old[last.Beat]) * tail;

        for (var i = 0; i + 1 < beats.Count; i++)
        {
            var span = beats[i + 1].Time - beats[i].Time;
            var quarters = 4.0 / (beats[i].NoteDenominator > 0 ? beats[i].NoteDenominator : 4);
            if (span > 0) beats[i].Bpm = 60000.0 * quarters / span;
        }

        beats[^1].Bpm /= tail;
    }

    /// <summary>
    ///     The tempo a beat at <paramref name="beatAt" /> quarter notes plays at inside a Guitar Pro linear tempo
    ///     automation: the tempo moves in a straight line over the music (not over the clock) from the linear point to the
    ///     next point, and each beat takes the tempo where it starts. Null when nothing follows the point to glide to.
    /// </summary>
    private static double? GlideBpm(GpTempoPoint from, List<GpTempoPoint> points, double[] barStarts,
        IReadOnlyList<GpBarInfo> bars, double beatAt)
    {
        var index = points.IndexOf(from);
        if (index < 0 || index + 1 >= points.Count) return null;
        var to = points[index + 1];
        var start = PointAt(from, barStarts, bars);
        var end = PointAt(to, barStarts, bars);
        if (end - start <= 1e-9) return null;
        var t = Math.Clamp((beatAt - start) / (end - start), 0.0, 1.0);
        return from.Bpm + (to.Bpm - from.Bpm) * t;
    }

    /// <summary>Where a tempo point sits, in quarter notes from the first bar.</summary>
    private static double PointAt(GpTempoPoint point, double[] barStarts, IReadOnlyList<GpBarInfo> bars)
    {
        if (point.BarIndex >= bars.Count) return barStarts[^1];
        var bar = Math.Max(0, point.BarIndex);
        return barStarts[bar] + point.BarPosition * (barStarts[bar + 1] - barStarts[bar]);
    }

    /// <summary>Each bar's start in quarter notes, with one more entry for the end of the last bar.</summary>
    private static double[] BarStartsInQuarters(IReadOnlyList<GpBarInfo> bars)
    {
        var starts = new double[bars.Count + 1];
        for (var i = 0; i < bars.Count; i++)
        {
            var beatsInMeasure = bars[i].BeatsInMeasure > 0 ? bars[i].BeatsInMeasure : 4;
            var noteDenominator = bars[i].NoteDenominator > 0 ? bars[i].NoteDenominator : 4;
            starts[i + 1] = starts[i] + beatsInMeasure * 4.0 / noteDenominator;
        }

        return starts;
    }

    /// <summary>A tempo change lands on a beat when its fractional bar position is
    /// an integer multiple of 1/beatsInMeasure (bar start included).</summary>
    private static bool IsOnBeat(GpTempoPoint tp, IReadOnlyList<GpBarInfo> bars)
    {
        var beatsInMeasure = tp.BarIndex >= 0 && tp.BarIndex < bars.Count
            ? bars[tp.BarIndex].BeatsInMeasure
            : 4;
        if (beatsInMeasure <= 0) beatsInMeasure = 4;
        var beatPos = tp.BarPosition * beatsInMeasure;
        return Math.Abs(beatPos - Math.Round(beatPos)) < OnBeatEpsilon;
    }
}
