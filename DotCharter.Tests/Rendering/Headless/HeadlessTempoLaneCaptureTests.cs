using DotCharter.Rendering.Data;
using DotCharter.Rendering.Headless;
using DotCharter.Services.Editing.Tracks;
using DotCharter.Services.Parsing.Rscp;
using DotCharter.Tests.Services.State.Linking;
using DotCharter.Tests.UI.Linking;
using DotCharter.UI.Constants;
using DotCharter.UI.Controls.Layers;
using DotCharter.UI.Editing.Tracks;
using DotCharter.UI.Graphics.Vulkan2D;

namespace DotCharter.Tests.Rendering.Headless;

/// <summary>
///     Review captures of the TEMPO lane (#1507) on a real project, through the whole timeline layer stack: a few
///     measure ranges at the owner's zoom, the lane open and closed, and the same project with a tempo ramp. Writes PNGs
///     for a person to look at; asserts only that the lane was drawn. Runs when <c>DOTCHARTER_GPU_TESTS</c> is on and
///     <c>DOTCHARTER_TEMPO_LANE_PROJECT</c> names a project file (read from a copy, never written) and
///     <c>DOTCHARTER_TEMPO_LANE_CAPTURES</c> a folder for the pictures.
/// </summary>
[Collection("HeadlessGpu")]
public class HeadlessTempoLaneCaptureTests
{
    private const int Width = 1800;
    private const int Height = 460;

    // About what the owner's screenshot shows: a 5/4 bar at 165 BPM is some 600 px wide.
    internal const double Zoom = 0.33;

    [Fact]
    public void Captures_the_lane_on_a_real_project()
    {
        var source = Environment.GetEnvironmentVariable("DOTCHARTER_TEMPO_LANE_PROJECT");
        var output = Environment.GetEnvironmentVariable("DOTCHARTER_TEMPO_LANE_CAPTURES");
        Assert.SkipWhen(!GoldenFrame.GpuTestsEnabled || string.IsNullOrEmpty(source) || string.IsNullOrEmpty(output),
            "review captures: set DOTCHARTER_GPU_TESTS, DOTCHARTER_TEMPO_LANE_PROJECT and DOTCHARTER_TEMPO_LANE_CAPTURES.");
        Directory.CreateDirectory(output!);

        using var gpu = new HeadlessVulkanTimelineRenderer(Width, Height);
        var plain = Load(source!);
        Capture(gpu, plain, 5, 12, open: true, output!, "m05-m12_open");
        Capture(gpu, plain, 5, 12, open: false, output!, "m05-m12_closed", firstOnly: true);
        Capture(gpu, plain, 66, 73, open: true, output!, "m66-m73_open");
        Capture(gpu, plain, 66, 73, open: false, output!, "m66-m73_closed", firstOnly: true);

        // The same song with a ramp written over M30–M35 the way Tempo map ▸ Tempo ramp writes one.
        var ramped = Load(source!);
        var beats = ramped.Links.Project.Beats;
        var start = TempoRampEdit.BeatIndexOf(beats, 30, 1);
        var end = TempoRampEdit.BeatIndexOf(beats, 36, 1);
        Assert.True(TempoRampEdit.Apply(beats, start, end, 230, new TempoService(new FakeAppLogger())));
        Capture(gpu, ramped, 29, 37, open: true, output!, "m29-m37_ramp_open");
    }

    internal static LinkedMeasuresHarness Load(string source)
    {
        var copy = Path.Combine(Path.GetTempPath(), "dc-tempo-lane-" + Guid.NewGuid().ToString("N"), "project.dcproj");
        Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
        File.Copy(source, copy);
        var project = new RscpChartSerializer().Load(copy);
        return new LinkedMeasuresHarness(new LinkHarness(project));
    }

    internal static void Capture(HeadlessVulkanTimelineRenderer gpu, LinkedMeasuresHarness t, int fromMeasure, int toMeasure,
        bool open, string folder, string name, bool firstOnly = false, double zoom = Zoom)
    {
        var beats = t.Links.Project.Beats;
        var fromMs = beats[TempoRampEdit.BeatIndexOf(beats, fromMeasure, 1)].Time - 400;
        var toIndex = TempoRampEdit.BeatIndexOf(beats, toMeasure + 1, 1);
        var toMs = toIndex >= 0 ? beats[toIndex].Time + 200 : beats[^1].Time;
        var part = 0;
        for (var startMs = fromMs; startMs < toMs; startMs += Width / zoom - 300)
        {
            var rc = Context(t, open, startMs, zoom);
            var pixels = gpu.Render(rc, HeadlessVulkanTimelineRenderer.DefaultLayers());
            var geometry = t.Editor.TempoLane.Geometry;
            Assert.True(geometry.Height > 0, "the tempo lane took no height");
            if (open) Assert.True(geometry.CurveCount > 1, "the tempo lane drew no curve");
            HeadlessHighwayRenderer.SavePng(pixels, Width, Height, Path.Combine(folder, $"{name}_{++part}.png"));
            if (firstOnly) break;
        }
    }

    private static ChartRenderContext Context(LinkedMeasuresHarness t, bool open, double startMs, double zoom)
    {
        var project = t.Links.Project;
        var arrangement = t.Links.Lead;
        var level = LinkHarness.Hardest(arrangement);
        var endMs = startMs + Width / zoom;
        var ctx = new SnapshotUpdateContext
        {
            ActiveBeats = project.Beats,
            ActiveNotes = level.Notes,
            ActiveChords = level.Chords,
            ActiveAnchors = level.Anchors,
            ActiveHandShapes = level.HandShapes,
            ActiveTemplates = arrangement.ChordTemplates
        };
        var snapshot = new FrameSnapshot { StringCount = arrangement.StringCount };
        FrameSnapshot.BuildSnapshot(startMs, endMs, startMs, snapshot, ctx, []);
        var ribbon = RibbonLaneRules.Compose(new RibbonVisibility { ShowTempoLane = open },
            new RibbonContent(1, project.Arrangements[0].EventPoints.Count > 0, true, false));
        var layout = TimelineGutterLayout.For(Height, ribbon, arrangement.StringCount, false, 30f);
        return new ChartRenderContext
        {
            Width = Width,
            Height = Height,
            CurrentZoom = zoom,
            ViewStartMs = startMs,
            ViewEndMs = endMs,
            TopMargin = layout.TopMargin,
            BottomMargin = layout.BottomMargin,
            LaneAreaHeight = layout.LaneAreaHeight,
            LaneHeight = layout.LaneHeight,
            FhpY = layout.TopMargin + layout.LaneAreaHeight + ChartEditorConstants.RenderMetrics.FhpYOffset,
            StringCount = arrangement.StringCount,
            CurrentTimeMs = startMs + 900 / zoom,
            DrawLabels = true,
            Snapshot = snapshot,
            Editor = t.Editor,
            Transport = t.Transport,
            Project = project,
            Arrangement = arrangement,
            Ribbon = ribbon,
            RendererPixelsPerMs = zoom
        };
    }
}
