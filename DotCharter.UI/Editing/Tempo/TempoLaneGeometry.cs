using System.Collections.Concurrent;
using System.Globalization;
using Avalonia;
using DotCharter.UI.Controls.Layers.Helpers;
using DotCharter.UI.Editing.Tracks;

namespace DotCharter.UI.Editing.Tempo;

/// <summary>What a tempo-lane label says.</summary>
public enum TempoLabelKind
{
    /// <summary>The tempo of a dot, beside it.</summary>
    Point,

    /// <summary>A ramp's "accel. 170 → 185", over or under its slope.</summary>
    Ramp,

    /// <summary>The tempo in effect at the left edge, after the chip, when no dot is near.</summary>
    Lead
}

/// <summary>A dot on the tempo curve: a tempo point in view.</summary>
public readonly record struct TempoLaneDot(int Beat, float X, float Y, double Bpm, bool StartsRamp);

/// <summary>A label in the lane: its text and the box its ink fills.</summary>
public readonly record struct TempoLaneLabel(string Text, Rect Box, TempoLabelKind Kind);

/// <summary>
///     Where everything in the tempo lane goes for one frame, worked out before anything is drawn: the tempo scale, the
///     curve, a dot per tempo point, the labels and the "Tempo ▾" chip. Pure, so tests read the same numbers the layer
///     draws. One instance per editor; its buffers are reused, so a warm frame allocates nothing.
///     <para>
///         The curve is the tempo of each beat's gap: a tempo change belongs to the beat it starts on, so a step rises
///         or falls AT its point and the level before it holds up to there. A ramp is a straight slope from its first
///         point to its last.
///     </para>
///     <para>
///         The scale fits the tempos in view, with padding, so a 3 BPM change still reads as a step and one far-off
///         tempo (a count-in bar) does not flatten the rest.
///     </para>
///     <para>
///         Labels are placed one by one, each in the first free spot beside its anchor, and dropped when none is free:
///         no label ever crosses the curve, a dot, the chip, another label or the lane's edges.
///     </para>
/// </summary>
public sealed class TempoLaneGeometry
{
    /// <summary>The value labels' size against the chart font (about 11.5 px at the default 14 px).</summary>
    public const float LabelScale = 0.82f;

    /// <summary>The height of a value label's ink box (digits, at <see cref="LabelScale" />).</summary>
    public const float LabelHeight = 10f;

    /// <summary>The "Tempo ▾" chip's height, open and closed alike.</summary>
    public const float ChipHeight = 18f;

    /// <summary>A dot's radius; a hovered or dragged dot is one pixel larger.</summary>
    public const float DotRadius = 5f;

    /// <summary>Space above the scale's top: a label over the fastest dot still fits in the lane.</summary>
    public const float PlotTopInset = 14f;

    /// <summary>Space under the scale's bottom: a label under the slowest dot still fits in the lane.</summary>
    public const float PlotBottomInset = 11f;

    /// <summary>The smallest span the scale shows, in BPM: a flat tempo sits in the middle, not on an edge.</summary>
    public const double MinSpanBpm = 16;

    private const float LabelGap = 8f;

    // The curve never comes closer than this to the lane's top or bottom edge, even for a tempo off the scale.
    private const float EdgeClearance = 7f;
    private const float Clearance = 2f;

    private static readonly ConcurrentDictionary<long, string> BpmLabels = new();

    private bool[] _isPoint = [];
    private int[] _rampEnd = [];
    private int[] _rampOf = [];
    private float[] _xs = new float[64];
    private float[] _ys = new float[64];
    private bool[] _ramp = new bool[64];
    private int[] _cornerBeat = new int[64];
    private TempoLaneDot[] _dots = new TempoLaneDot[16];
    private TempoLaneLabel[] _labels = new TempoLaneLabel[16];
    private float[] _bars = new float[32];

    /// <summary>The lane's top edge.</summary>
    public float Top { get; private set; }

    /// <summary>The lane's height: open or closed.</summary>
    public float Height { get; private set; }

    /// <summary>The lane is open (curve, dots and labels); closed it holds only <see cref="Chip" />.</summary>
    public bool IsOpen { get; private set; }

    /// <summary>The toggle: the chip in the open lane, the strip's left end closed.</summary>
    public Rect Chip { get; private set; }

    /// <summary>The scale: the tempo at <see cref="PlotBottom" /> and at <see cref="PlotTop" />.</summary>
    public (double Low, double High) Range { get; private set; }

    public float PlotTop { get; private set; }
    public float PlotBottom { get; private set; }

    /// <summary>The curve's corners, left to right; segment k runs from corner k to k + 1.</summary>
    public int CurveCount { get; private set; }

    public float CurveX(int k) => _xs[k];
    public float CurveY(int k) => _ys[k];

    /// <summary>Segment k (corner k to k + 1) is a ramp's slope.</summary>
    public bool IsRampSegment(int k) => _ramp[k];

    public int DotCount { get; private set; }
    public TempoLaneDot Dot(int i) => _dots[i];

    public int LabelCount { get; private set; }
    public TempoLaneLabel Label(int i) => _labels[i];

    /// <summary>The bar lines in view (x of each measure's first beat).</summary>
    public int BarCount { get; private set; }

    public float BarX(int i) => _bars[i];

    /// <summary>The height <paramref name="bpm" /> is drawn at, on this frame's scale.</summary>
    public float YOf(double bpm)
    {
        var (low, high) = Range;
        var t = (bpm - low) / Math.Max(1e-6, high - low);
        return (float)Math.Clamp(PlotBottom - t * (PlotBottom - PlotTop), Top + EdgeClearance, Top + Height - EdgeClearance);
    }

    /// <summary>The tempo a height means, on this frame's scale (the inverse of <see cref="YOf" />).</summary>
    public double BpmAt(float y)
    {
        var (low, high) = Range;
        return low + (PlotBottom - y) / Math.Max(1f, PlotBottom - PlotTop) * (high - low);
    }

    /// <summary>
    ///     Lays the lane out for a <paramref name="width" />-pixel view starting at <paramref name="viewStartMs" />,
    ///     <paramref name="zoom" /> pixels per ms. <paramref name="measure" /> is the chart font's text width;
    ///     <paramref name="range" /> is the song's scale (<see cref="SongScaleOf" />), read once per committed edit so it
    ///     holds still while scrolling and while a dot is dragged.
    /// </summary>
    public void Build(IReadOnlyList<BeatMarker> beats, double viewStartMs, double zoom, float width, RibbonLayout ribbon,
        Func<string, float> measure, string chipLabel, (double Low, double High) range)
    {
        Top = ribbon.TempoY;
        Height = ribbon.TempoHeight;
        IsOpen = ribbon.TempoLaneOpen;
        CurveCount = DotCount = LabelCount = BarCount = 0;
        var chipWidth = 25 + measure(chipLabel) * LabelScale + 8;
        if (!IsOpen)
        {
            // The same chip as in the open lane, centred in the closed strip.
            Chip = new Rect(4, Top + (Height - ChipHeight) / 2, chipWidth, ChipHeight);
            return;
        }

        Chip = new Rect(4, Top + 4, chipWidth, ChipHeight);
        PlotTop = Top + PlotTopInset;
        PlotBottom = Top + Height - PlotBottomInset;
        var count = beats.Count;
        if (count == 0 || !(zoom > 0)) return;

        var viewEndMs = viewStartMs + width / zoom;
        EnsureBeatArrays(count);
        TempoPoints.Mark(beats, count, _isPoint, _rampEnd, _rampOf);
        var first = Math.Max(0, FirstAfter(beats, viewStartMs) - 1);
        var last = Math.Min(count - 1, FirstAfter(beats, viewEndMs));
        Range = range;

        BuildCurve(beats, first, viewStartMs, zoom, width);
        BuildDotsAndBars(beats, first, last, viewStartMs, zoom, width);
        PlacePointLabels(measure, width);
        PlaceRampLabels(beats, measure, width);
        PlaceLeadLabel(beats, measure, viewStartMs, zoom);
    }

    /// <summary>
    ///     ONE scale for the whole song: the slowest to the fastest tempo the song spends real time at, padded by an
    ///     eighth of the span (at least 4 BPM) each side and at least <see cref="MinSpanBpm" /> wide. The slowest and
    ///     fastest 1 % of the song's playing time are left out, so a count-in bar at a far-off tempo does not flatten
    ///     everything else; a dot off the scale is drawn at the scale's edge.
    /// </summary>
    public static (double Low, double High) SongScaleOf(IReadOnlyList<BeatMarker> beats)
    {
        var spans = new List<(double Bpm, double Ms)>(beats.Count);
        var total = 0.0;
        for (var i = 0; i + 1 < beats.Count; i++)
        {
            var bpm = beats[i].Bpm;
            var ms = beats[i + 1].Time - beats[i].Time;
            if (!(bpm > 0) || !double.IsFinite(bpm) || !(ms > 0)) continue;
            spans.Add((bpm, ms));
            total += ms;
        }

        if (spans.Count == 0) return beats.Count > 0 && beats[0].Bpm > 0 ? Pad(beats[0].Bpm, beats[0].Bpm) : (100, 140);
        spans.Sort((a, b) => a.Bpm.CompareTo(b.Bpm));
        return Pad(Quantile(spans, total * 0.01), Quantile(spans, total * 0.99));
    }

    // The tempo at `at` ms into the song's playing time, counted from its slowest tempo up.
    private static double Quantile(List<(double Bpm, double Ms)> sorted, double at)
    {
        var sum = 0.0;
        foreach (var (bpm, ms) in sorted)
        {
            sum += ms;
            if (sum >= at) return bpm;
        }

        return sorted[^1].Bpm;
    }

    private static (double Low, double High) Pad(double low, double high)
    {
        var pad = Math.Max(4, (high - low) / 8);
        low -= pad;
        high += pad;
        if (high - low < MinSpanBpm)
        {
            var mid = (low + high) / 2;
            low = mid - MinSpanBpm / 2;
            high = mid + MinSpanBpm / 2;
        }

        return (Math.Max(0, Math.Floor(low)), Math.Ceiling(high));
    }

    /// <summary>A tempo as the lane prints it: up to two decimals, invariant ("167.16", "165").</summary>
    public static string BpmLabel(double bpm)
    {
        var key = (long)Math.Round(bpm * 100.0);
        if (BpmLabels.TryGetValue(key, out var text)) return text;
        text = (key / 100.0).ToString("0.##", CultureInfo.InvariantCulture);
        if (BpmLabels.Count < 4096) BpmLabels.TryAdd(key, text);
        return text;
    }

    // Left to right from the point in effect at the view start: a flat run to the next point, the step there, or a
    // ramp's slope to its end. Stops one point past the right edge.
    private void BuildCurve(IReadOnlyList<BeatMarker> beats, int first, double viewStartMs, double zoom, float width)
    {
        var count = beats.Count;
        var i = _rampOf[first] >= 0 ? _rampOf[first] : first;
        AddCorner(i, X(beats[i].Time, viewStartMs, zoom), YOf(beats[i].Bpm), false);
        while (i < count - 1)
        {
            var x = X(beats[i].Time, viewStartMs, zoom);
            if (x > width + 40) break;
            if (_rampEnd[i] >= 0)
            {
                var end = _rampEnd[i];
                AddCorner(end, X(beats[end].Time, viewStartMs, zoom), YOf(beats[end].Bpm), true);
                i = end;
                continue;
            }

            var next = i + 1;
            while (next < count - 1 && !_isPoint[next]) next++;
            var nextX = X(beats[next].Time, viewStartMs, zoom);
            AddCorner(next, nextX, YOf(beats[i].Bpm), false);
            if (_isPoint[next] && TempoPoints.Differs(beats[i].Bpm, beats[next].Bpm))
                AddCorner(next, nextX, YOf(beats[next].Bpm), false);
            i = next;
        }
    }

    private void BuildDotsAndBars(IReadOnlyList<BeatMarker> beats, int first, int last, double viewStartMs, double zoom,
        float width)
    {
        for (var i = first; i <= last; i++)
        {
            var x = X(beats[i].Time, viewStartMs, zoom);
            if (beats[i].IsMeasure && x >= 0 && x <= width) Push(ref _bars, BarCount++, x);
            if (!_isPoint[i] || x < -DotRadius || x > width + DotRadius) continue;
            Push(ref _dots, DotCount++, new TempoLaneDot(i, x, YOf(beats[i].Bpm), beats[i].Bpm, _rampEnd[i] >= 0));
        }
    }

    // Each dot's tempo beside it: above-right, below-right, above-left, below-left — the first free spot.
    private void PlacePointLabels(Func<string, float> measure, float width)
    {
        for (var i = 0; i < DotCount; i++)
        {
            var dot = _dots[i];
            var text = BpmLabel(dot.Bpm);
            var w = measure(text) * LabelScale;
            var right = dot.X + LabelGap;
            var left = dot.X - LabelGap - w;
            var above = dot.Y - LabelGap - LabelHeight / 2;
            var below = dot.Y + LabelGap + LabelHeight / 2;
            _ = TryPlace(text, right, above, w, TempoLabelKind.Point, width)
                || TryPlace(text, right, below, w, TempoLabelKind.Point, width)
                || TryPlace(text, left, above, w, TempoLabelKind.Point, width)
                || TryPlace(text, left, below, w, TempoLabelKind.Point, width);
        }
    }

    // A ramp's "accel. 170 → 185" in the middle of its slope's visible part, over it or under it.
    private void PlaceRampLabels(IReadOnlyList<BeatMarker> beats, Func<string, float> measure, float width)
    {
        for (var k = 0; k + 1 < CurveCount; k++)
        {
            if (!_ramp[k]) continue;
            var x0 = Math.Max(_xs[k], 0f);
            var x1 = Math.Min(_xs[k + 1], width);
            if (x1 - x0 < 20) continue;
            var text = TempoRampSpans.Label(beats[_cornerBeat[k]].Bpm, beats[_cornerBeat[k + 1]].Bpm, full: true);
            var w = measure(text) * LabelScale;
            var cx = Math.Clamp((x0 + x1 - w) / 2, x0, Math.Max(x0, x1 - w));
            var (yLow, yHigh) = SpanY(k, cx, cx + w);
            _ = TryPlace(text, cx, yLow - LabelGap - LabelHeight / 2, w, TempoLabelKind.Ramp, width)
                || TryPlace(text, cx, yHigh + LabelGap + LabelHeight / 2, w, TempoLabelKind.Ramp, width);
        }
    }

    // The tempo in effect at the left edge, just after the chip, when no dot's label is already there to say it.
    private void PlaceLeadLabel(IReadOnlyList<BeatMarker> beats, Func<string, float> measure, double viewStartMs, double zoom)
    {
        var x = (float)Chip.Right + 8;
        for (var i = 0; i < DotCount; i++)
        {
            if (_dots[i].X > x - 12 && _dots[i].X < x + 60) return;
        }

        var beat = Math.Max(0, FirstAfter(beats, viewStartMs + x / zoom) - 1);
        if (beat >= beats.Count) return;
        var text = BpmLabel(beats[beat].Bpm);
        var w = measure(text) * LabelScale;
        var (yLow, yHigh) = CurveSpanY(x, x + w);
        _ = TryPlace(text, x, yLow - LabelGap - LabelHeight / 2, w, TempoLabelKind.Lead, float.MaxValue)
            || TryPlace(text, x, yHigh + LabelGap + LabelHeight / 2, w, TempoLabelKind.Lead, float.MaxValue);
    }

    private bool TryPlace(string text, float x, float centerY, float w, TempoLabelKind kind, float width)
    {
        var box = new Rect(x, centerY - LabelHeight / 2, w, LabelHeight);
        if (box.Top < Top + 2 || box.Bottom > Top + Height - 2) return false;
        if (box.X < 0 || box.Right > width) return false;
        if (Hits(box)) return false;
        Push(ref _labels, LabelCount++, new TempoLaneLabel(text, box, kind));
        return true;
    }

    /// <summary>True when <paramref name="box" /> comes within the clearance of the chip, a label, a dot or the curve.</summary>
    public bool Hits(Rect box)
    {
        var padded = box.Inflate(Clearance);
        if (padded.Intersects(Chip)) return true;
        for (var i = 0; i < LabelCount; i++)
        {
            if (padded.Intersects(_labels[i].Box)) return true;
        }

        for (var i = 0; i < DotCount; i++)
        {
            var d = _dots[i];
            if (padded.Intersects(new Rect(d.X - DotRadius, d.Y - DotRadius, DotRadius * 2, DotRadius * 2))) return true;
        }

        return CurveHits(padded);
    }

    /// <summary>True when a segment of the curve passes through <paramref name="box" />.</summary>
    public bool CurveHits(Rect box)
    {
        for (var k = 0; k + 1 < CurveCount; k++)
        {
            var (y0, y1) = SegmentSpanY(k, (float)box.Left, (float)box.Right);
            if (float.IsNaN(y0)) continue;
            if (y1 >= box.Top && y0 <= box.Bottom) return true;
        }

        return false;
    }

    // The highest and lowest the curve gets between x0 and x1 (NaN when it is not there).
    private (float Low, float High) CurveSpanY(float x0, float x1)
    {
        var low = float.NaN;
        var high = float.NaN;
        for (var k = 0; k + 1 < CurveCount; k++)
        {
            var (a, b) = SegmentSpanY(k, x0, x1);
            if (float.IsNaN(a)) continue;
            low = float.IsNaN(low) ? a : Math.Min(low, a);
            high = float.IsNaN(high) ? b : Math.Max(high, b);
        }

        return float.IsNaN(low) ? (PlotTop, PlotTop) : (low, high);
    }

    private (float Low, float High) SpanY(int k, float x0, float x1)
    {
        var (a, b) = SegmentSpanY(k, x0, x1);
        return float.IsNaN(a) ? (_ys[k], _ys[k]) : (a, b);
    }

    // The y extent of segment k between x0 and x1, smaller y first; NaN when the segment is outside.
    private (float Low, float High) SegmentSpanY(int k, float x0, float x1)
    {
        float ax = _xs[k], ay = _ys[k], bx = _xs[k + 1], by = _ys[k + 1];
        if (Math.Max(ax, bx) < x0 || Math.Min(ax, bx) > x1) return (float.NaN, float.NaN);
        if (Math.Abs(bx - ax) < 0.01f) return (Math.Min(ay, by), Math.Max(ay, by));
        var from = Math.Max(Math.Min(ax, bx), x0);
        var to = Math.Min(Math.Max(ax, bx), x1);
        var ya = ay + (by - ay) * (from - ax) / (bx - ax);
        var yb = ay + (by - ay) * (to - ax) / (bx - ax);
        return (Math.Min(ya, yb), Math.Max(ya, yb));
    }

    private void AddCorner(int beat, float x, float y, bool rampIn)
    {
        if (CurveCount >= _xs.Length)
        {
            Array.Resize(ref _xs, _xs.Length * 2);
            Array.Resize(ref _ys, _xs.Length);
            Array.Resize(ref _ramp, _xs.Length);
            Array.Resize(ref _cornerBeat, _xs.Length);
        }

        _cornerBeat[CurveCount] = beat;

        if (CurveCount > 0) _ramp[CurveCount - 1] = rampIn;
        _xs[CurveCount] = x;
        _ys[CurveCount] = y;
        _ramp[CurveCount] = false;
        CurveCount++;
    }

    private void EnsureBeatArrays(int count)
    {
        if (_isPoint.Length >= count) return;
        var size = Math.Max(count, _isPoint.Length * 2);
        _isPoint = new bool[size];
        _rampEnd = new int[size];
        _rampOf = new int[size];
    }

    private static void Push<T>(ref T[] items, int index, T item)
    {
        if (index >= items.Length) Array.Resize(ref items, items.Length * 2);
        items[index] = item;
    }

    private static float X(double timeMs, double viewStartMs, double zoom) => (float)((timeMs - viewStartMs) * zoom);

    // The first beat after timeMs (beats.Count when none).
    private static int FirstAfter(IReadOnlyList<BeatMarker> beats, double timeMs)
    {
        int lo = 0, hi = beats.Count;
        while (lo < hi)
        {
            var mid = (lo + hi) / 2;
            if (beats[mid].Time <= timeMs) lo = mid + 1;
            else hi = mid;
        }

        return lo;
    }
}
