// ChartRenderer: one offscreen frame of a DETACHED renderer (MCP render_measures), drawn by
// the real layer stack into its own headless Vulkan image; the visible timeline is not touched.

using DotCharter.Rendering.Data;
using DotCharter.UI.Constants;
using DotCharter.UI.Controls.Layers;
using DotCharter.UI.Editing.Tracks;
using DotCharter.UI.Graphics.Vulkan2D;
using DotCharter.UI.Input;

namespace DotCharter.UI.Controls;

public partial class ChartRenderer
{
    /// <summary>
    ///     The level an offscreen frame draws instead of the one the editor would pick (the shown level of the active
    ///     arrangement, the hardest of another). Null keeps the editor's pick.
    /// </summary>
    internal ChartLevel? OffscreenLevel { get; set; }

    /// <summary>
    ///     The project an offscreen frame draws the beat grid and links of, when its arrangement is not the editor's (an MCP
    ///     scratch copy). Null keeps the editor's project.
    /// </summary>
    internal ChartProject? OffscreenProject { get; set; }

    /// <summary>
    ///     Draws <paramref name="fromMs" /> to <paramref name="toMs" /> into a <paramref name="width" /> ×
    ///     <paramref name="height" /> picture through <paramref name="gpu" /> (a long-lived renderer at least that
    ///     large) and returns its pixels (BGRA8, top row first). For a renderer that is attached to no window: it builds
    ///     its own snapshot from its editor (the <see cref="OverrideArrangement" /> and <see cref="OffscreenLevel" />
    ///     when set) exactly as a frame does, and runs the editor's layers without the playhead and the cursor.
    /// </summary>
    internal byte[] RenderOffscreen(HeadlessVulkanTimelineRenderer gpu, double fromMs, double toMs, int width, int height, bool lefty, bool invert)
    {
        var editor = Editor ?? throw new InvalidOperationException("the timeline has no editor");
        var zoom = width / (toMs - fromMs);
        UpdateSnapshotContext(editor);
        var snapshot = new FrameSnapshot();
        FrameSnapshot.BuildSnapshot(fromMs, toMs, fromMs, snapshot, _snapshotCtx, []);
        var arrangement = OverrideArrangement ?? editor.ActiveArrangement;
        var ribbon = TopRibbon;
        var stringCount = StringDigitTargeting.StringCountOf(arrangement);
        var layout = TimelineGutterLayout.For(height, ribbon, stringCount, invert, BottomMargin, true);
        var rc = new ChartRenderContext
        {
            Width = width,
            Height = height,
            CurrentZoom = zoom,
            ViewStartMs = fromMs,
            ViewEndMs = toMs,
            TopMargin = layout.TopMargin,
            BottomMargin = layout.BottomMargin,
            LaneAreaHeight = layout.LaneAreaHeight,
            LaneHeight = layout.LaneHeight,
            FhpY = layout.TopMargin + layout.LaneAreaHeight + ChartEditorConstants.RenderMetrics.FhpYOffset,
            StringCount = stringCount,
            ColorLayout = StringColorLayout.Of(arrangement),
            LeftyFlip = lefty,
            InvertStrings = invert,
            CurrentTimeMs = fromMs,
            DrawLabels = true,
            WaveformData = ShowWaveform ? WaveformData : null,
            Editor = editor,
            Transport = Transport ?? throw new InvalidOperationException("the timeline has no transport"),
            Snapshot = snapshot,
            RendererPixelsPerMs = zoom,
            Ribbon = ribbon,
            Project = OffscreenProject ?? editor.ActiveProject,
            Arrangement = arrangement,
            IsOverrideView = OverrideArrangement != null && OverrideArrangement != editor.ActiveArrangement
        };
        return gpu.RenderCropped(rc, OffscreenLayers());
    }

    private static ITimelineRenderLayer[] OffscreenLayers() =>
    [
        new BackgroundLayer { IncludeBeatGrid = false },
        new WaveformLayer(),
        new BeatGridLayer(),
        new LaneLayer(),
        new EventLayer(new PinnedLabelHitRegistry(), new object()),
        new HandShapeLayer(),
        new FretAnchorLayer(),
        new NoteLayer(),
        new LinkLayer(),
        new TempoLaneLayer(),
        new StemPitchLaneLayer()
    ];
}
