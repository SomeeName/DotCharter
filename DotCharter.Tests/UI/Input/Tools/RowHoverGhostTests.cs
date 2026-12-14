using DotCharter.Core.Domain.Vocals;
using DotCharter.Rendering.Data;
using DotCharter.Rendering.Timeline2D;
using DotCharter.Services.Editing.Selection;
using DotCharter.UI.Controls.Layers;
using DotCharter.UI.Editing.Tracks;
using DotCharter.UI.Input.Tools;

namespace DotCharter.Tests.UI.Input.Tools;

/// <summary>
///     The ghost an empty spot on a timeline event row shows under the pointer: which row
///     gets one, and that the layer draws it ON that row. Before the fix a hovered PHRASES row drew
///     its ghost on the SECTIONS row (nowhere once that row auto-hid), and the LYRICS and SHOWLIGHTS
///     rows had none. A real <see cref="FrameSnapshot" /> through the real <see cref="EventLayer" />
///     into a plain <see cref="TimelineBatcher" /> (6 floats per solid vertex), no GPU.
/// </summary>
public sealed class RowHoverGhostTests
{
    private const double Zoom = 0.2;
    private const double GhostMs = 2_000;

    private const RibbonLanes AllRows = RibbonLanes.Tones | RibbonLanes.Sections | RibbonLanes.Phrases |
                                        RibbonLanes.Lyrics | RibbonLanes.MeasureMetadata |
                                        RibbonLanes.Showlights | RibbonLanes.Links;

    private static readonly EventRow[] Placeable =
        [EventRow.Tone, EventRow.Section, EventRow.Phrase, EventRow.Lyric, EventRow.Showlight];

    public static TheoryData<EventRow> PlaceableRows => [.. Placeable];

    [Theory]
    [MemberData(nameof(PlaceableRows))]
    public void TheGhost_IsDrawnOnTheRowItNames_AndOnNoOther(EventRow row)
    {
        var ribbon = new RibbonLayout(AllRows);
        var rows = DrawnRows(ribbon, RowHoverGhost.Create(row, Position(GhostMs), "+ ghost"));
        Assert.Equal([row], rows);
    }

    [Fact]
    public void AGhostOnAHiddenRow_DrawsNothing()
    {
        var ribbon = new RibbonLayout(AllRows & ~RibbonLanes.Sections);
        Assert.Empty(DrawnRows(ribbon, RowHoverGhost.Create(EventRow.Section, Position(GhostMs), "+ ghost")));
        // The PHRASES ghost no longer depends on the SECTIONS row being there.
        Assert.Equal([EventRow.Phrase], DrawnRows(ribbon, RowHoverGhost.Create(EventRow.Phrase, Position(GhostMs), "+ ghost")));
    }

    [Fact]
    public void ADraggedMarkerPreview_IsNotAGhost()
    {
        Assert.Equal(EventRow.None, RowHoverGhost.RowOf(null));
        Assert.Equal(EventRow.None, RowHoverGhost.RowOf("B0,B1"));
        foreach (var row in Placeable)
            Assert.Equal(row, RowHoverGhost.RowOf(RowHoverGhost.Create(row, Position(0), "x").Events));
    }

    [Fact]
    public void EveryPlaceableRowHasALabel_AndLinksAndTheMeasureBandHaveNone()
    {
        foreach (var row in Placeable) Assert.NotNull(RowHoverGhost.LabelKey(row));
        Assert.Null(RowHoverGhost.LabelKey(EventRow.Link));
        Assert.Null(RowHoverGhost.LabelKey(EventRow.None));
    }

    [Fact]
    public void TheHoveredRowGetsTheGhost_UnlessThePointerIsOnAnItemThere()
    {
        var selection = new SelectionService();
        Assert.Equal(EventRow.Tone, EventInteractionTool.HoverGhostRow(EventRowType.Tone, selection, false));
        Assert.Equal(EventRow.Section, EventInteractionTool.HoverGhostRow(EventRowType.Section, selection, false));
        Assert.Equal(EventRow.Phrase, EventInteractionTool.HoverGhostRow(EventRowType.Phrase, selection, false));
        Assert.Equal(EventRow.Lyric, EventInteractionTool.HoverGhostRow(EventRowType.Lyric, selection, false));
        Assert.Equal(EventRow.Showlight, EventInteractionTool.HoverGhostRow(EventRowType.Showlight, selection, false));
        Assert.Equal(EventRow.None, EventInteractionTool.HoverGhostRow(EventRowType.Link, selection, false));
        Assert.Equal(EventRow.None, EventInteractionTool.HoverGhostRow(EventRowType.Other, selection, false));

        Assert.Equal(EventRow.None, EventInteractionTool.HoverGhostRow(EventRowType.Showlight, selection, true));
        selection.HoveredTone = new ToneChange();
        Assert.Equal(EventRow.None, EventInteractionTool.HoverGhostRow(EventRowType.Tone, selection, false));
        selection.HoveredTone = null;
        selection.HoveredEventPoint = new EventPoint { Phrase = "riff" };
        Assert.Equal(EventRow.None, EventInteractionTool.HoverGhostRow(EventRowType.Phrase, selection, false));
        selection.HoveredEventPoint = null;
        selection.HoveredLyric = new LyricEvent();
        Assert.Equal(EventRow.None, EventInteractionTool.HoverGhostRow(EventRowType.Lyric, selection, false));
    }

    private static List<BeatMarker> Beats() =>
        [.. Enumerable.Range(0, 32).Select(i => new BeatMarker { Time = i * 500.0, Bpm = 120 })];

    private static FractionalPosition Position(double ms) => TimelineMath.PositionFromMs(ms, Beats());

    /// <summary>The ribbon rows the layer painted a chip on for <paramref name="preview" />.</summary>
    internal static List<EventRow> DrawnRows(RibbonLayout ribbon, EventPoint preview)
    {
        var ctx = new SnapshotUpdateContext { ActiveBeats = Beats(), PreviewEventPoints = [preview] };
        var snapshot = new FrameSnapshot { StringCount = 6 };
        const double width = 1200;
        FrameSnapshot.BuildSnapshot(0, width / Zoom, 0, snapshot, ctx, []);
        var rc = new ChartRenderContext
        {
            Width = width, Height = 500, CurrentZoom = Zoom, ViewStartMs = 0, ViewEndMs = width / Zoom,
            StringCount = 6, DrawLabels = true, RendererPixelsPerMs = Zoom, Ribbon = ribbon, Snapshot = snapshot
        };
        var batcher = new TimelineBatcher();
        new EventLayer(new PinnedLabelHitRegistry(), new object()).Render(batcher, rc);
        batcher.FinalizeFrame();
        return RowsHit(batcher, ribbon);
    }

    internal static List<EventRow> RowsHit(TimelineBatcher batcher, RibbonLayout ribbon)
    {
        var hit = new List<EventRow>();
        foreach (var row in new[] { EventRow.Tone, EventRow.Section, EventRow.Phrase, EventRow.Lyric, EventRow.Showlight, EventRow.Link })
        {
            if (!ribbon.TryRowTop(row, out var top)) continue;
            // A chip, not a drop-line passing through: the painted span in the band is wider than a line.
            var (left, right) = (float.PositiveInfinity, float.NegativeInfinity);
            for (var v = 0; v < batcher.SolidVertexCount; v++)
            {
                var y = batcher.SolidBuffer[v * 6 + 1];
                if (y <= ribbon.BarTop(top) + 1 || y >= ribbon.BarBottom(top) - 1) continue;
                left = Math.Min(left, batcher.SolidBuffer[v * 6]);
                right = Math.Max(right, batcher.SolidBuffer[v * 6]);
            }

            if (right - left > 8) hit.Add(row);
        }

        return hit;
    }
}
