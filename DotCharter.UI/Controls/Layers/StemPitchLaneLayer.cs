using Avalonia;
using Avalonia.Media;
using DotCharter.Analysis.Features;
using DotCharter.Rendering.Timeline2D;
using DotCharter.UI.Editing.StemPitch;

namespace DotCharter.UI.Controls.Layers;

/// <summary>
///     The STEM PITCH lane, its own row under the tempo lane: the stem's pitch map on a semitone grid labelled
///     at every C, the chart's notes as lines in their string colours (slides as ramps, bends as curves), and the stem
///     checks' marks: another pitch (red ring, with a red tick on the pitch heard), no pluck heard (amber ring), a pluck
///     with no note (violet tick). The map is read once per stem (<see cref="StemPitchLane" />, in the background) and
///     drawn here from its precomputed levels as merged runs of cells, the way the waveform draws its pyramid; nothing
///     is measured per frame. Without a usable stem the lane prints why.
/// </summary>
public sealed class StemPitchLaneLayer(StemPitchLane? fixedLane = null) : ITimelineRenderLayer
{
    /// <summary>Another pitch.</summary>
    public static readonly Color WrongPitch = Color.FromRgb(240, 64, 64);

    /// <summary>No pluck heard.</summary>
    public static readonly Color NoPluck = Color.FromRgb(240, 170, 40);

    /// <summary>A pluck with no note.</summary>
    public static readonly Color ExtraPluck = Color.FromRgb(176, 112, 255);

    private const float LabelScale = 0.72f;
    private static readonly Color LaneFill = Color.FromRgb(16, 18, 23);
    private static readonly Color Hairline = Color.FromRgb(42, 45, 53);
    private static readonly Color OctaveLine = Color.FromRgb(36, 40, 50);
    private static readonly Color BarLine = Color.FromRgb(34, 38, 47);
    private static readonly Color LabelText = Color.FromRgb(111, 127, 156);
    private static readonly Color MessageText = Color.FromRgb(170, 182, 204);
    private static readonly Color ChipFill = Color.FromRgb(27, 33, 48);
    private static readonly Color ChipBorder = Color.FromRgb(47, 58, 82);
    private static readonly Color ChipText = Color.FromRgb(159, 182, 220);
    private static readonly Color Splitter = Color.FromRgb(52, 57, 68);

    // Seven steps of the map's levels (0 is not drawn), from a dim blue to a warm white.
    private static readonly Color[] MapColors =
    [
        Color.FromRgb(16, 18, 23), Color.FromRgb(24, 34, 52), Color.FromRgb(30, 50, 82), Color.FromRgb(38, 72, 112),
        Color.FromRgb(58, 104, 140), Color.FromRgb(98, 140, 160), Color.FromRgb(160, 180, 170), Color.FromRgb(230, 220, 170)
    ];

    public void Render(TimelineBatcher batcher, ChartRenderContext rc)
    {
        var ribbon = rc.Ribbon;
        if (!ribbon.ShowStemPitch) return;
        var editor = rc.Editor;
        var lane = fixedLane ?? editor?.StemPitchLane;
        if (lane is null) return;
        if (fixedLane is null && editor is not null)
        {
            lane.Update(rc.Project, rc.Arrangement ?? editor.ActiveArrangement, editor.ActiveLevel, editor.Beats, editor.HistoryRevision,
                editor.ProjectPath, editor.AudioFileName);
        }

        var top = ribbon.StemPitchY;
        var height = ribbon.StemPitchHeight;
        var width = (float)rc.Width;
        var g = lane.Geometry;
        g.Set(top, height, lane.Rows.Low, lane.Rows.High, rc.ViewStartMs, rc.CurrentZoom);

        batcher.AddRect(0, top, width, height, LaneFill);
        DrawBars(batcher, rc, g);
        if (lane.Map is { } map) DrawMap(batcher, rc, g, map);
        DrawGrid(batcher, g, width);
        DrawLines(batcher, rc, g, lane);
        DrawMarks(batcher, g, lane, width);
        batcher.AddRect(0, top, width, 1, Hairline);
        batcher.AddRect(0, top + height - 2, width, 2, Splitter);

        if (editor is not null)
        {
            var message = lane.Message(editor.Localization);
            if (message.Length > 0) batcher.AddTextScaled(message, 44, top + height / 2, MessageText, 0.85f);
            DrawChip(batcher, lane, editor.Localization, top, width);
        }

        if (lane.HoverText.Length > 0)
        {
            var w = batcher.MeasureTextWidth(lane.HoverText) * LabelScale;
            batcher.AddTextScaled(lane.HoverText, (float)lane.Chip.X - w - 12, top + 12, ChipText, LabelScale);
        }
    }

    private static void DrawBars(TimelineBatcher batcher, ChartRenderContext rc, StemPitchLaneGeometry g)
    {
        var snapshot = rc.Snapshot;
        if (snapshot is null) return;
        for (var i = 0; i < snapshot.BeatCount; i++)
        {
            if (!snapshot.Beats[i].IsMeasure) continue;
            batcher.AddRect(MathF.Round(g.X(snapshot.Beats[i].Time)), g.Top + 1, 1, g.Height - 2, BarLine);
        }
    }

    // One rect per run of equal-stepped cells on a row: a few hundred quads for a typical view.
    private static void DrawMap(TimelineBatcher batcher, ChartRenderContext rc, StemPitchLaneGeometry g, StemPitchMap map)
    {
        var level = map.LevelFor(rc.CurrentZoom);
        var first = Math.Max(0, map.CellAt(level, rc.ViewStartMs));
        var last = Math.Min(map.CellCount(level) - 1, map.CellAt(level, rc.ViewStartMs + rc.Width / rc.CurrentZoom) + 1);
        if (last < first) return;
        var rowH = g.RowHeight;
        var low = Math.Max(g.Low, map.MinMidi);
        var high = Math.Min(g.High, map.MaxMidi);
        for (var midi = low; midi <= high; midi++)
        {
            var y = g.Y(midi) - rowH / 2;
            var runStart = first;
            var runStep = 0;
            for (var c = first; c <= last + 1; c++)
            {
                var step = c <= last ? map.Value(level, c, midi) >> 5 : 0;
                if (step == runStep) continue;
                if (runStep > 0)
                {
                    var x0 = g.X(map.CellStartMs(level, runStart));
                    var x1 = g.X(map.CellStartMs(level, c));
                    batcher.AddRect(x0, y, x1 - x0, rowH, MapColors[runStep]);
                }

                runStart = c;
                runStep = step;
            }
        }
    }

    private static void DrawGrid(TimelineBatcher batcher, StemPitchLaneGeometry g, float width)
    {
        var rowH = g.RowHeight;
        for (var midi = g.Low; midi <= g.High; midi++)
        {
            if (midi % 12 != 0) continue;
            var y = MathF.Round(g.Y(midi) + rowH / 2);
            batcher.AddRect(0, y, width, 1, OctaveLine);
            batcher.AddTextScaled(SoundingPitch.NameFor(midi), 4, g.Y(midi), LabelText, LabelScale);
        }
    }

    private static void DrawLines(TimelineBatcher batcher, ChartRenderContext rc, StemPitchLaneGeometry g, StemPitchLane lane)
    {
        var lines = lane.Lines;
        var from = rc.ViewStartMs - lane.LongestLineMs;
        var to = rc.ViewStartMs + rc.Width / rc.CurrentZoom;
        var lo = 0;
        var hi = lines.Count;
        while (lo < hi)
        {
            var mid = (lo + hi) / 2;
            if (lines[mid].Ms0 < from) lo = mid + 1;
            else hi = mid;
        }

        var thick = Math.Clamp(g.RowHeight * 0.6f, 1.5f, 3f);
        for (var i = lo; i < lines.Count && lines[i].Ms0 <= to; i++)
        {
            var s = lines[i];
            if (s.Ms1 < rc.ViewStartMs) continue;
            batcher.AddThickLine(g.X(s.Ms0), g.Y(s.Pitch0), g.X(s.Ms1), g.Y(s.Pitch1), thick, rc.StringColorFor(s.String));
        }
    }

    private static void DrawMarks(TimelineBatcher batcher, StemPitchLaneGeometry g, StemPitchLane lane, float width)
    {
        var marks = lane.Marks;
        var rowH = g.RowHeight;
        for (var i = 0; i < marks.Count; i++)
        {
            var mark = marks[i];
            var c = g.MarkCentre(mark);
            var x = (float)c.X;
            var y = (float)c.Y;
            if (x < -10 || x > width + 10) continue;
            var hovered = i == lane.HoveredMark;
            switch (mark.Kind)
            {
                case StemPitchMarkKind.WrongPitch:
                    Ring(batcher, x, y, WrongPitch, hovered);
                    if (mark.HeardMidi is { } heard && heard >= g.Low && heard <= g.High)
                        batcher.AddRect(x - 1, g.Y(heard) - Math.Max(1, rowH / 2), 12, Math.Max(2, rowH), WrongPitch);
                    break;
                case StemPitchMarkKind.NoPluck:
                    Ring(batcher, x, y, NoPluck, hovered);
                    break;
                default:
                    batcher.AddRect(x - 1.5f, y - 7, 3, 14, ExtraPluck);
                    if (hovered) batcher.AddSprite(x - 4, y - 11, 8, 8, ExtraPluck, 1f);
                    break;
            }
        }
    }

    private static void Ring(TimelineBatcher batcher, float x, float y, Color color, bool filled)
    {
        const float r = 7;
        batcher.AddSprite(x - r, y - r, r * 2, r * 2, Color.FromArgb(filled ? (byte)200 : (byte)70, color.R, color.G, color.B), 1f);
        batcher.AddSprite(x - r, y - r, r * 2, r * 2, color, 2f);
    }

    private static void DrawChip(TimelineBatcher batcher, StemPitchLane lane, ILocalizationService localization, float top, float width)
    {
        var text = lane.StemName.Length > 0 ? lane.Label(localization) + " · " + lane.StemName : lane.Label(localization);
        var w = batcher.MeasureTextWidth(text) * LabelScale + 16;
        var chip = new Rect(width - w - 8, top + 4, w, 16);
        lane.Chip = chip;
        batcher.AddRoundRectAa((float)chip.X - 1, (float)chip.Y - 1, (float)chip.Width + 2, (float)chip.Height + 2, 5, ChipBorder);
        batcher.AddRoundRectAa((float)chip.X, (float)chip.Y, (float)chip.Width, (float)chip.Height, 4, ChipFill);
        batcher.AddTextScaled(text, (float)chip.X + 8, (float)chip.Center.Y, ChipText, LabelScale);
    }
}
