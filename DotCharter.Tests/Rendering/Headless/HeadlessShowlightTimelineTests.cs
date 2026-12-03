using DotCharter.Rendering.Data;
using DotCharter.Services.Editing.Showlights;
using DotCharter.Services.Editing.Tracks;
using DotCharter.Tests.UI.Linking;
using DotCharter.UI.Constants;
using DotCharter.UI.Controls.Layers;
using DotCharter.UI.Editing.Tracks;
using DotCharter.UI.Graphics.Vulkan2D;
using static DotCharter.Tests.Core.Linking.LinkFixture;

namespace DotCharter.Tests.Rendering.Headless;

/// <summary>
///     The SHOWLIGHTS row (#1065) through the real 2D layers and the offscreen Vulkan renderer: each
///     cue is a block in its stage colour at its time, and a selected cue wears the lifted ring.
///     <c>DOTCHARTER_GPU_DUMP=1</c> writes the frame without the row (before) and with it (after).
///     GPU-gated: <c>DOTCHARTER_GPU_TESTS=1</c>.
/// </summary>
[Collection("HeadlessGpu")]
public class HeadlessShowlightTimelineTests
{
    private const int Width = 1600;
    private const int Height = 420;

    [Fact]
    public void Each_cue_is_a_block_in_its_colour_at_its_time()
    {
        Assert.SkipWhen(!GoldenFrame.GpuTestsEnabled, "GPU headless test — set DOTCHARTER_GPU_TESTS=1 to run.");

        var t = LinkedMeasuresHarness.WithRhythm();
        var lights = t.Links.Project.Showlights;
        foreach (var (measure, type) in new[]
                 {
                     (1, "FOG_GREEN"), (1, "BEAMS_BLUE"), (1, "LASERS_OFF"), (3, "BEAMS_RED_PLUS"), (5, "FOG_PURPLE"),
                     (5, "LASERS_ON"), (7, "FOG_ORANGE"), (7, "BEAMS_OFF"), (9, "BEAMS_YELLOW")
                 })
        {
            lights.Add(ShowlightEdits.Create(At(measure, 0), type)!);
        }

        t.Editor.Selection.SelectedShowlights.Add(lights[4]);

        using var r = new HeadlessVulkanTimelineRenderer(Width, Height);
        var before = r.Render(Context(t, withRow: false), [new BackgroundLayer { IncludeBeatGrid = false }, new BeatGridLayer(),
            new LaneLayer(), new NoteLayer()]);
        var rc = Context(t, withRow: true);
        var after = r.Render(rc, [new BackgroundLayer { IncludeBeatGrid = false }, new BeatGridLayer(), new LaneLayer(),
            new NoteLayer(), new ShowlightLayer()]);
        GoldenFrame.Dump(before, Width, Height, "tl_showlights_before");
        GoldenFrame.Dump(after, Width, Height, "tl_showlights_after");

        var mid = (int)(rc.Ribbon.BarTop(rc.Ribbon.ShowlightY) + rc.Ribbon.Bar * 0.5f);
        foreach (var (light, i) in lights.Select((l, i) => (l, i)))
        {
            var x = (int)((light.GetTimeMs(t.Links.Project.Beats) - rc.ViewStartMs) * rc.CurrentZoom +
                          t.Editor.ShowlightRow.Layout.Offset(i));
            Assert.True(Count(after, ShowlightLayer.Fill(light), x + 1, x + 4, mid - 6, mid + 6) > 4,
                $"no {light.Type} block at its time");
        }
    }

    /// <summary>
    ///     Scrolled half a measure past a cue (#1078): its block stays at the left edge in full, like the
    ///     section and phrase chips. <c>DOTCHARTER_GPU_DUMP=1</c> writes the frame as
    ///     <c>tl_showlights_pinned</c>.
    /// </summary>
    [Fact]
    public void A_cue_scrolled_past_keeps_its_block_pinned_at_the_left_edge()
    {
        Assert.SkipWhen(!GoldenFrame.GpuTestsEnabled, "GPU headless test — set DOTCHARTER_GPU_TESTS=1 to run.");

        var t = LinkedMeasuresHarness.WithRhythm();
        var lights = t.Links.Project.Showlights;
        foreach (var (measure, type) in new[] { (1, "FOG_PURPLE"), (1, "BEAMS_RED_PLUS"), (4, "FOG_GREEN"), (6, "BEAMS_BLUE") })
            lights.Add(ShowlightEdits.Create(At(measure, 0), type)!);

        var startMs = At(1, 2).GetPositionMs(t.Links.Project.Beats);
        var rc = Context(t, withRow: true, startMs);
        using var r = new HeadlessVulkanTimelineRenderer(Width, Height);
        var frame = r.Render(rc, [new BackgroundLayer { IncludeBeatGrid = false }, new BeatGridLayer(), new LaneLayer(),
            new NoteLayer(), new ShowlightLayer()]);
        GoldenFrame.Dump(frame, Width, Height, "tl_showlights_pinned");

        var mid = (int)(rc.Ribbon.BarTop(rc.Ribbon.ShowlightY) + rc.Ribbon.Bar * 0.5f);
        var x = (int)ChartEditorConstants.RenderMetrics.ActiveLabelFixedX;
        Assert.True(Count(frame, ShowlightLayer.Fill(lights[0]), x + 1, x + 4, mid - 6, mid + 6) > 4,
            "the fog cue in effect is not pinned at the left edge");
    }

    /// <summary>Pixels within a few levels of <paramref name="c" /> in the box — BGRA8, top row first.</summary>
    private static int Count(byte[] bgra, Avalonia.Media.Color c, int x0, int x1, int y0, int y1)
    {
        var n = 0;
        for (var y = Math.Max(0, y0); y < Math.Min(Height, y1); y++)
        {
            for (var x = Math.Max(0, x0); x < Math.Min(Width, x1); x++)
            {
                var i = (y * Width + x) * 4;
                if (Math.Abs(bgra[i] - c.B) < 24 && Math.Abs(bgra[i + 1] - c.G) < 24 && Math.Abs(bgra[i + 2] - c.R) < 24)
                    n++;
            }
        }

        return n;
    }

    private static ChartRenderContext Context(LinkedMeasuresHarness t, bool withRow, double startMs = 0)
    {
        var project = t.Links.Project;
        var arrangement = t.Links.Lead;
        var level = DotCharter.Tests.Services.State.Linking.LinkHarness.Hardest(arrangement);
        var endMs = At(10, 0).GetPositionMs(project.Beats);
        var zoom = Width / endMs;
        endMs += startMs;
        var ctx = new SnapshotUpdateContext
        {
            ActiveBeats = project.Beats,
            ActiveNotes = level.Notes,
            ActiveChords = level.Chords,
            ActiveAnchors = level.Anchors,
            ActiveHandShapes = level.HandShapes,
            ActiveTemplates = arrangement.ChordTemplates
        };
        var snapshot = new FrameSnapshot { StringCount = 6 };
        FrameSnapshot.BuildSnapshot(startMs, endMs, startMs, snapshot, ctx, []);
        var ribbon = RibbonLaneRules.Compose(new RibbonVisibility { ShowShowlights = withRow },
            new RibbonContent(0, false, false, false, HasShowlights: withRow));
        return new ChartRenderContext
        {
            Width = Width,
            Height = Height,
            CurrentZoom = zoom,
            ViewStartMs = startMs,
            ViewEndMs = endMs,
            TopMargin = ribbon.TotalHeight + 6f,
            BottomMargin = 30f,
            LaneAreaHeight = 300f,
            LaneHeight = 50f,
            StringCount = 6,
            DrawLabels = true,
            Snapshot = snapshot,
            Editor = t.Editor,
            Transport = t.Transport,
            Project = project,
            Arrangement = arrangement,
            Ribbon = ribbon
        };
    }
}
