using Avalonia.Media;
using DotCharter.Rendering.Timeline2D;
using DotCharter.UI.Editing.Tempo;

namespace DotCharter.UI.Controls.Layers;

/// <summary>
///     The TEMPO lane, its own row between the measure band and the note lanes (the approved mockup): the tempo curve
///     on a scale fitted to the view, a dot at every tempo point with its tempo beside it, each ramp drawn brighter with
///     its "accel. 170 → 185", and the "Tempo ▾" chip that opens and closes it. Closed, it is a 10 px strip holding only
///     that toggle. Everything is placed by <see cref="TempoLaneGeometry" /> first; this layer only draws it, inside the
///     lane's own rectangle.
/// </summary>
public sealed class TempoLaneLayer : ITimelineRenderLayer
{
    private static readonly Color LaneFill = Color.FromRgb(21, 23, 28);
    private static readonly Color Hairline = Color.FromRgb(42, 45, 53);
    private static readonly Color BarLine = Color.FromRgb(44, 49, 59);
    private static readonly Color Curve = Color.FromRgb(111, 155, 255);
    private static readonly Color Ramp = Color.FromRgb(159, 192, 255);
    private static readonly Color Area = Color.FromArgb(26, 91, 141, 255);
    private static readonly Color DotHole = Color.FromRgb(15, 17, 22);
    private static readonly Color PointText = Color.FromRgb(201, 214, 242);
    private static readonly Color DimText = Color.FromRgb(111, 127, 156);
    private static readonly Color ChipFill = Color.FromRgb(27, 33, 48);
    private static readonly Color ChipBorder = Color.FromRgb(47, 58, 82);
    private static readonly Color ChipText = Color.FromRgb(159, 182, 220);

    private Func<string, float>? _measure;
    private TimelineBatcher? _measureBatcher;

    public void Render(TimelineBatcher batcher, ChartRenderContext rc)
    {
        var ribbon = rc.Ribbon;
        if (!ribbon.ShowTempoLane || rc.Editor is not { } editor) return;
        if (!ReferenceEquals(_measureBatcher, batcher))
        {
            _measureBatcher = batcher;
            _measure = batcher.MeasureTextWidth;
        }

        var lane = editor.TempoLane;
        var label = lane.Label(editor.Localization);
        var g = lane.Geometry;
        var width = (float)rc.Width;
        g.Build(editor.Beats, rc.ViewStartMs, rc.CurrentZoom, width, ribbon, _measure!, label,
            lane.SongRange(editor.Beats, editor.HistoryRevision));

        batcher.AddRect(0, g.Top, width, g.Height, LaneFill);
        batcher.AddRect(0, g.Top, width, 1, Hairline);
        batcher.AddRect(0, g.Top + g.Height - 1, width, 1, Hairline);
        if (g.IsOpen) DrawLane(batcher, g, lane);

        var chip = g.Chip;
        batcher.AddRoundRectAa((float)chip.X - 1, (float)chip.Y - 1, (float)chip.Width + 2, (float)chip.Height + 2, 5, ChipBorder);
        batcher.AddRoundRectAa((float)chip.X, (float)chip.Y, (float)chip.Width, (float)chip.Height, 4, ChipFill);
        DrawChevron(batcher, (float)chip.X + 7, (float)chip.Center.Y, g.IsOpen);
        batcher.AddTextScaled(label, (float)chip.X + 20, (float)chip.Center.Y, ChipText, TempoLaneGeometry.LabelScale);
    }

    private static void DrawLane(TimelineBatcher batcher, TempoLaneGeometry g, TempoLane lane)
    {
        for (var i = 0; i < g.BarCount; i++) batcher.AddRect(MathF.Round(g.BarX(i)), g.Top + 1, 1, g.Height - 2, BarLine);
        DrawCurve(batcher, g);
        DrawDots(batcher, g, lane);
        for (var i = 0; i < g.LabelCount; i++)
        {
            var l = g.Label(i);
            var color = l.Kind switch
            {
                TempoLabelKind.Point => PointText,
                TempoLabelKind.Ramp => Ramp,
                _ => DimText
            };
            batcher.AddTextScaled(l.Text, (float)l.Box.X, (float)l.Box.Center.Y, color, TempoLaneGeometry.LabelScale);
        }
    }

    private static void DrawCurve(TimelineBatcher batcher, TempoLaneGeometry g)
    {
        var bottom = g.Top + g.Height - 1;
        for (var k = 0; k + 1 < g.CurveCount; k++)
        {
            float x0 = g.CurveX(k), y0 = g.CurveY(k), x1 = g.CurveX(k + 1), y1 = g.CurveY(k + 1);
            if (x1 - x0 <= 0.01f) continue;
            batcher.AddSolidQuadRaw(x0, y0, x0, bottom, x1, bottom, x1, y1, Area.R / 255f, Area.G / 255f, Area.B / 255f, Area.A / 255f);
        }

        for (var k = 0; k + 1 < g.CurveCount; k++)
        {
            var ramp = g.IsRampSegment(k);
            batcher.AddThickLine(g.CurveX(k), g.CurveY(k), g.CurveX(k + 1), g.CurveY(k + 1), ramp ? 2.5f : 2f, ramp ? Ramp : Curve);
        }
    }

    // A dot is a ring; the hovered or dragged one is filled and a pixel larger, as in the mockup's selected point.
    private static void DrawDots(TimelineBatcher batcher, TempoLaneGeometry g, TempoLane lane)
    {
        for (var i = 0; i < g.DotCount; i++)
        {
            var dot = g.Dot(i);
            var emph = dot.Beat == lane.DraggedBeat || dot.Beat == lane.HoveredBeat;
            var r = TempoLaneGeometry.DotRadius + (emph ? 1 : 0);
            batcher.AddSprite(dot.X - r, dot.Y - r, r * 2, r * 2, Curve, 1f);
            if (!emph) batcher.AddSprite(dot.X - r + 2, dot.Y - r + 2, (r - 2) * 2, (r - 2) * 2, DotHole, 1f);
        }
    }

    // "▾" on the open lane's chip, "▸" on the closed one: the chip says which way a click turns it.
    private static void DrawChevron(TimelineBatcher batcher, float x, float midY, bool open)
    {
        if (open)
        {
            batcher.AddThickLine(x, midY - 2, x + 4, midY + 2, 1.5f, DimText);
            batcher.AddThickLine(x + 4, midY + 2, x + 8, midY - 2, 1.5f, DimText);
            return;
        }

        batcher.AddThickLine(x + 2, midY - 4, x + 6, midY, 1.5f, DimText);
        batcher.AddThickLine(x + 6, midY, x + 2, midY + 4, 1.5f, DimText);
    }
}
