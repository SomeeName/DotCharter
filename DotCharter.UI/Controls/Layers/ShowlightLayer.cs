using Avalonia;
using Avalonia.Media;
using DotCharter.Rendering.Data;
using DotCharter.Rendering.Timeline2D;
using DotCharter.Services.Editing.Showlights;
using DotCharter.UI.Constants;
using DotCharter.UI.Controls.Layers.Helpers;
using DotCharter.UI.Editing.Showlights;

namespace DotCharter.UI.Controls.Layers;

/// <summary>
///     The SHOWLIGHTS row: one rounded block per cue at its time, filled in the colour the 3D stage
///     paints it (<see cref="ShowlightPalette" />), with its label when there is room
///     (<see cref="ShowlightRowLayout" /> picks "Fog: Green", "Green" or a plain swatch per position).
///     "Off" cues are a dark block. A selected or hovered block wears the same lifted ring as the
///     other rows' chips; dragged blocks are drawn where the drop would put them. The cues in effect at
///     the left edge keep their blocks pinned there in full, like the section and phrase chips
///     (<see cref="StickyLabel" />), and register them in <see cref="PinnedLabelHitRegistry" /> so a
///     click on the pinned block reaches its cue. Draws from cached arrays only: no allocation per frame.
/// </summary>
public sealed class ShowlightLayer : ITimelineRenderLayer
{
    private static readonly Color OffFill = Color.FromRgb(58, 60, 70);
    private static readonly Color DarkText = Color.FromRgb(20, 22, 30);
    private static readonly Color LightText = Color.FromArgb(245, 240, 244, 250);

    private readonly PinnedLabelHitRegistry? _pins;
    private readonly object _owner;

    private Func<string, float>? _measure;
    private TimelineBatcher? _measureBatcher;

    /// <summary>A row that pins its labels but registers no click targets (offscreen captures).</summary>
    public ShowlightLayer() => _owner = this;

    /// <summary>A row whose pinned blocks are clickable: <paramref name="owner" /> is the viewport whose
    /// pixel space the rects are in, as for <see cref="EventLayer" />.</summary>
    public ShowlightLayer(PinnedLabelHitRegistry pins, object owner)
    {
        _pins = pins;
        _owner = owner;
    }

    public void Render(TimelineBatcher batcher, ChartRenderContext rc)
    {
        _pins?.Clear(_owner, PinnedLabelHitRegistry.PinnedLabelKind.Showlight);
        if (!rc.Ribbon.ShowShowlights || rc.Editor is not { } editor || rc.Project is not { } project) return;
        var lights = project.Showlights;
        var row = editor.ShowlightRow;
        if (lights.Count == 0)
        {
            // Nothing to draw: drop the old blocks too, or the pointer would still hit cues that are gone.
            row.Layout.Reset();
            return;
        }

        var layout = row.Layout;
        var labels = row.Labels(editor.Localization);
        var bar = rc.Ribbon.Bar;
        var revision = editor.HistoryRevision;
        if (!layout.IsCurrent(lights, revision, rc.CurrentZoom, bar, batcher.FontAtlas, labels))
        {
            if (!ReferenceEquals(_measureBatcher, batcher))
            {
                _measureBatcher = batcher;
                _measure = batcher.MeasureTextWidth;
            }

            layout.Build(lights, editor.Beats, revision, rc.CurrentZoom, bar, batcher.FontAtlas, labels, _measure!);
        }

        var top = rc.Ribbon.BarTop(rc.Ribbon.ShowlightY);
        var selection = editor.Selection;
        var drag = row.Drag;
        var (pinStart, pinEnd) = FindPin(layout, rc.ViewStartMs, drag);
        for (var i = 0; i < layout.Count; i++)
        {
            if (i >= pinStart && i < pinEnd) continue; // shown by its pinned block
            var light = layout.Light(i);
            var timeMs = layout.TimeMs(i);
            if (drag != null && drag.Carries(light))
                timeMs = (light.Position + drag.Applied).GetPositionMs(editor.Beats);
            var x = (float)((timeMs - rc.ViewStartMs) * rc.CurrentZoom) + layout.Offset(i);
            var w = layout.Width(i);
            if (x + w < -ChartEditorConstants.RenderMetrics.EventCullBufferPx || x > rc.Width) continue;

            var emph = selection.SelectedShowlights.Contains(light) || ReferenceEquals(selection.HoveredShowlight, light);
            DrawBlock(batcher, x, top, w, bar, Fill(light), emph, layout.Text(i));
        }

        if (pinStart >= 0) DrawPinned(batcher, rc, layout, pinStart, pinEnd, top, bar);
    }

    /// <summary>
    ///     The cues at the latest position at or before the view start, as an index range
    ///     [start, end) into <paramref name="layout" />; (-1, -1) when there is none, or while one of
    ///     them is being dragged (a dragged block is drawn where the drop would put it).
    /// </summary>
    private static (int Start, int End) FindPin(ShowlightRowLayout layout, double viewStartMs, ShowlightDrag? drag)
    {
        var end = layout.Count;
        while (end > 0 && layout.TimeMs(end - 1) > viewStartMs) end--;
        if (end == 0) return (-1, -1);
        var start = end - 1;
        while (start > 0 && layout.Light(start - 1).Position == layout.Light(end - 1).Position) start--;
        if (drag == null) return (start, end);
        for (var i = start; i < end; i++)
        {
            if (drag.Carries(layout.Light(i))) return (-1, -1);
        }

        return (start, end);
    }

    // The pinned position's blocks, side by side from the left edge, until the next position's
    // blocks push them out (StickyLabel), each registered as a click target for its own cue.
    private void DrawPinned(TimelineBatcher batcher, ChartRenderContext rc, ShowlightRowLayout layout, int start, int end,
        float top, float bar)
    {
        var width = layout.Offset(end - 1) + layout.Width(end - 1);
        var next = end < layout.Count ? (float)((layout.TimeMs(end) - rc.ViewStartMs) * rc.CurrentZoom) : float.PositiveInfinity;
        var x0 = StickyLabel.PinnedX(ChartEditorConstants.RenderMetrics.ActiveLabelFixedX, width, next);
        if (!StickyLabel.IsVisible(x0, width)) return;
        var selection = rc.Editor!.Selection;
        for (var i = start; i < end; i++)
        {
            var light = layout.Light(i);
            var x = x0 + layout.Offset(i);
            var w = layout.Width(i);
            var emph = selection.SelectedShowlights.Contains(light) || ReferenceEquals(selection.HoveredShowlight, light);
            DrawBlock(batcher, x, top, w, bar, Fill(light), emph, layout.Text(i));
            _pins?.Add(_owner, new PinnedLabelHitRegistry.Entry(new Rect(x, top, w, bar), layout.TimeMs(i),
                PinnedLabelHitRegistry.PinnedLabelKind.Showlight, light));
        }
    }

    /// <summary>The block's colour: the stage colour, or a dark grey for an "off" cue (the palette's black).</summary>
    public static Color Fill(Showlight light)
    {
        var note = ShowlightRowLayout.NoteOf(light);
        return note is ShowlightPalette.BeamsOff or ShowlightPalette.LasersOff ? OffFill : ShowlightPalette.ColorFromNote(note);
    }

    /// <summary>Dark text on a light block, light text on a dark one.</summary>
    public static Color TextOn(Color fill) => fill.R * 0.299 + fill.G * 0.587 + fill.B * 0.114 > 140 ? DarkText : LightText;

    private static void DrawBlock(TimelineBatcher batcher, float x, float top, float w, float bar, Color fill, bool emph,
        string? text)
    {
        const float radius = 4f;
        if (emph) batcher.AddRoundRectAa(x - 1.5f, top - 1.5f, w + 3f, bar + 3f, radius + 1.5f, Lift(fill));
        batcher.AddRoundRectAa(x, top, w, bar, radius, fill);
        if (text != null) batcher.AddText(text, x + ShowlightRowLayout.TextPad, top + bar * 0.5f, TextOn(fill), centerY: true);
    }

    private static Color Lift(Color c) => Color.FromRgb((byte)Math.Min(255, c.R + 60), (byte)Math.Min(255, c.G + 60),
        (byte)Math.Min(255, c.B + 60));
}
