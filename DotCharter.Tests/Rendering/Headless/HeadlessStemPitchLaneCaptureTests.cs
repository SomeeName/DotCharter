using DotCharter.Analysis.Features;
using DotCharter.Rendering.Data;
using DotCharter.Services.Editing.Tracks;
using DotCharter.Tests.UI.StemPitch;
using DotCharter.UI.Constants;
using DotCharter.UI.Controls.Layers;
using DotCharter.UI.Editing.Tracks;
using DotCharter.UI.Graphics.Vulkan2D;

namespace DotCharter.Tests.Rendering.Headless;

/// <summary>
///     #1640: the stem pitch lane through the offscreen Vulkan renderer, over a synthetic stem (D3, G3, F3, A3) and a
///     chart whose third note says F#3. The lane draws the pitch map with the chart's notes over it, and the red "other
///     pitch" ring sits at the third note's start on its row and nowhere else. <c>DOTCHARTER_GPU_DUMP=1</c> writes the
///     frames (the PR's before/after). GPU-gated: <c>DOTCHARTER_GPU_TESTS=1</c>.
/// </summary>
[Collection("HeadlessGpu")]
public class HeadlessStemPitchLaneCaptureTests
{
    private const int Width = 900;
    private const int Height = 460;
    private const double Zoom = 0.3;

    [Fact]
    public async Task The_wrong_pitch_mark_is_drawn_red_at_its_note()
    {
        Assert.SkipWhen(!GoldenFrame.GpuTestsEnabled, "GPU headless test — set DOTCHARTER_GPU_TESTS=1 to run.");
        using var temp = new StemPitchLaneTests.TempFolder();
        var (lane, project, arrangement, _) = StemPitchLaneTests.Song(temp, "guitar.wav", [50, 55, 54, 57], [50, 55, 53, 57], 2);
        var level = arrangement.Levels[0];
        lane.Update(project, arrangement, level, project.Beats, 1, temp.ProjectPath, "");
        await StemPitchLaneTests.WaitForReads(lane);
        var wrong = Assert.Single(lane.Marks, m => m.Kind == StemPitchMarkKind.WrongPitch);
        var right = new StemPitchMark(StemPitchMarkKind.WrongPitch, StemNoteCheckTestsAt(1), 55, null, 1);

        using var r = new HeadlessVulkanTimelineRenderer(Width, Height);
        var before = r.Render(Context(project, arrangement, false), [new LaneLayer(), new NoteLayer()]);
        var after = r.Render(Context(project, arrangement, true), [new LaneLayer(), new NoteLayer(), new StemPitchLaneLayer(lane)]);
        GoldenFrame.Dump(before, Width, Height, "tl_stem_pitch_before");
        GoldenFrame.Dump(after, Width, Height, "tl_stem_pitch_after");

        var at = lane.Geometry.MarkCentre(wrong);
        Assert.True(lane.Geometry.Height > 0, "the lane took no height");
        Assert.True(RedPixels(after, (int)at.X - 8, (int)at.X + 8, (int)at.Y - 8, (int)at.Y + 8) >= 6,
            $"no red ring at the wrong note's mark ({at.X:0}, {at.Y:0})");
        Assert.Equal(0, RedPixels(before, (int)at.X - 8, (int)at.X + 8, (int)at.Y - 8, (int)at.Y + 8));
        var ok = lane.Geometry.MarkCentre(right);
        Assert.Equal(0, RedPixels(after, (int)ok.X - 8, (int)ok.X + 8, (int)ok.Y - 8, (int)ok.Y + 8));
        Assert.True(LitPixels(after, (int)lane.Geometry.Top, (int)(lane.Geometry.Top + lane.Geometry.Height)) > 200, "the pitch map drew nothing");
    }

    private static double StemNoteCheckTestsAt(int i) => Analysis.StemNoteCheckTests.At(i);

    private static ChartRenderContext Context(ChartProject project, Arrangement arrangement, bool lane)
    {
        var level = arrangement.Levels[0];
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
        FrameSnapshot.BuildSnapshot(0, Width / Zoom, 0, snapshot, ctx, []);
        var ribbon = RibbonLaneRules.Compose(new RibbonVisibility { ShowStemPitch = lane, StemPitchHeight = 200 }, new RibbonContent(1, false, false, false));
        var layout = TimelineGutterLayout.For(Height, ribbon, arrangement.StringCount, false, 30f);
        return new ChartRenderContext
        {
            Width = Width,
            Height = Height,
            CurrentZoom = Zoom,
            ViewStartMs = 0,
            ViewEndMs = Width / Zoom,
            TopMargin = layout.TopMargin,
            BottomMargin = layout.BottomMargin,
            LaneAreaHeight = layout.LaneAreaHeight,
            LaneHeight = layout.LaneHeight,
            FhpY = layout.TopMargin + layout.LaneAreaHeight + ChartEditorConstants.RenderMetrics.FhpYOffset,
            StringCount = arrangement.StringCount,
            Snapshot = snapshot,
            Project = project,
            Arrangement = arrangement,
            Ribbon = ribbon,
            RendererPixelsPerMs = Zoom
        };
    }

    // Strong red (the mark colour), BGRA8, top row first.
    private static int RedPixels(byte[] bgra, int x0, int x1, int y0, int y1)
    {
        var n = 0;
        for (var y = Math.Max(0, y0); y <= Math.Min(Height - 1, y1); y++)
        {
            for (var x = Math.Max(0, x0); x <= Math.Min(Width - 1, x1); x++)
            {
                var i = (y * Width + x) * 4;
                if (bgra[i + 2] > 190 && bgra[i + 1] < 110 && bgra[i] < 110) n++;
            }
        }

        return n;
    }

    private static int LitPixels(byte[] bgra, int y0, int y1)
    {
        var n = 0;
        for (var y = Math.Max(0, y0); y < Math.Min(Height, y1); y++)
        {
            for (var x = 0; x < Width; x++)
            {
                var i = (y * Width + x) * 4;
                if (bgra[i] + bgra[i + 1] + bgra[i + 2] > 240) n++;
            }
        }

        return n;
    }
}
