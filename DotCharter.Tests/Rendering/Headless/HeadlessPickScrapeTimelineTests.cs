using DotCharter.Rendering.Data;
using DotCharter.Rendering.Data.Render;
using DotCharter.UI.Controls.Layers;
using DotCharter.UI.Graphics.Vulkan2D;

namespace DotCharter.Tests.Rendering.Headless;

/// <summary>
///     The pick-scrape mark (#1424) through the REAL 2D note layer and the offscreen Vulkan renderer. Before the
///     mark, an imported scrape sat in the chart as Rocksmith spells it (tap, tremolo, an unpitched slide, ignore)
///     and the timeline drew a tapped tremolo note. With the mark it draws an amber zigzag above the head and no
///     tap or tremolo. The snapshot still hands the 3D preview the Rocksmith view. <c>DOTCHARTER_GPU_DUMP=1</c>
///     writes the frames (the PR's before/after). GPU-gated: <c>DOTCHARTER_GPU_TESTS=1</c>.
/// </summary>
[Collection("HeadlessGpu")]
public class HeadlessPickScrapeTimelineTests
{
    private const int Width = 800;
    private const int Height = 420;
    private const double Zoom = 0.1;
    private const double BeatMs = 500;

    [Fact]
    public void AMarkedScrape_DrawsAnAmberZigzagAboveItsHead_WhereTheOldSpellingDrewNone()
    {
        Assert.SkipWhen(!GoldenFrame.GpuTestsEnabled, "GPU headless test — set DOTCHARTER_GPU_TESTS=1 to run.");

        var old = OldSpelling(8);
        var marked = Marked(8);
        using var r = new HeadlessVulkanTimelineRenderer(Width, Height);
        var empty = r.Render(Context([]), Layers());
        var before = r.Render(Context([old]), Layers());
        var after = r.Render(Context([marked]), Layers());
        GoldenFrame.Dump(before, Width, Height, "tl_pickscrape_before");
        GoldenFrame.Dump(after, Width, Height, "tl_pickscrape_after");

        var x = X(marked);
        var head = GoldenFrame.DifferenceBounds(empty, after, Width, Height)
                   ?? throw new Xunit.Sdk.XunitException("the scrape drew nothing");
        Assert.NotNull(GoldenFrame.DifferenceBounds(before, after, Width, Height));

        // The zigzag sits in the band just above the head.
        var (top, bottom) = (head.Y0 - 4, head.Y0 + 24);
        Assert.True(AmberPixels(after, x - 9, x + 9, top, bottom) >= 6, $"no amber zigzag above the head in rows {top}-{bottom}");
        Assert.Equal(0, AmberPixels(before, x - 9, x + 9, top, bottom));
    }

    [Fact]
    public void TheSnapshot_GivesTheThreeDPreviewTheRocksmithView_AndTheTimelineTheMark()
    {
        var snapshot = Snapshot([Marked(4), OldSpelling(8)]);

        Assert.Equal(2, snapshot.NoteCount);
        var (marked, old) = (snapshot.Notes[0], snapshot.Notes[1]);
        Assert.True(marked.Flags.HasFlag(NoteFlags.PickScrape));
        Assert.False(old.Flags.HasFlag(NoteFlags.PickScrape));
        foreach (var n in new[] { marked, old })
        {
            Assert.Equal((byte)HopoType.Tap, n.Hopo);
            Assert.True(n.Flags.HasFlag(NoteFlags.Tremolo));
            Assert.True(n.Flags.HasFlag(NoteFlags.UnpitchedSlide));
            Assert.Equal(12, n.SlideTo);
            Assert.Equal((byte)MuteType.None, n.Mute);
        }
    }

    private static ITimelineRenderLayer[] Layers() => [new LaneLayer(), new NoteLayer()];

    /// <summary>A scrape from 24 to 12 with the mark: nothing else set.</summary>
    private static GuitarNote Marked(int beat) => new()
    {
        Position = new FractionalPosition(beat), StringIndex = 0, Fret = 24, SlideTo = 12, UnpitchedSlide = true,
        Sustain = new FractionalPosition(1), PickScrape = true
    };

    /// <summary>The same scrape as imports spelled it before the mark existed.</summary>
    private static GuitarNote OldSpelling(int beat) => new()
    {
        Position = new FractionalPosition(beat), StringIndex = 0, Fret = 24, SlideTo = 12, UnpitchedSlide = true,
        Sustain = new FractionalPosition(1), Hopo = HopoType.Tap, Tremolo = true, Ignore = true
    };

    private static int X(GuitarNote n) => (int)(n.Position.GetPositionMs(Beats()) * Zoom);

    /// <summary>Amber pixels (the theme's #F59E0B, give or take blending) in the box (inclusive) — BGRA8.</summary>
    private static int AmberPixels(byte[] bgra, int x0, int x1, int y0, int y1)
    {
        var n = 0;
        for (var y = Math.Max(0, y0); y <= Math.Min(Height - 1, y1); y++)
        {
            for (var x = Math.Max(0, x0); x <= Math.Min(Width - 1, x1); x++)
            {
                var i = (y * Width + x) * 4;
                if (bgra[i] < 80 && bgra[i + 1] is > 110 and < 200 && bgra[i + 2] > 200) n++;
            }
        }

        return n;
    }

    private static List<BeatMarker> Beats() =>
        [.. Enumerable.Range(0, 32).Select(i => new BeatMarker { Time = i * BeatMs, Bpm = 120 })];

    private static FrameSnapshot Snapshot(List<GuitarNote> notes)
    {
        var ctx = new SnapshotUpdateContext
        {
            ActiveBeats = Beats(),
            ActiveNotes = notes,
            ActiveChords = [],
            ActiveAnchors = [],
            ActiveHandShapes = [],
            ActiveTemplates = []
        };
        var snapshot = new FrameSnapshot { StringCount = 6 };
        FrameSnapshot.BuildSnapshot(0, Width / Zoom, 0, snapshot, ctx, []);
        return snapshot;
    }

    private static ChartRenderContext Context(List<GuitarNote> notes) => new()
    {
        Width = Width,
        Height = Height,
        CurrentZoom = Zoom,
        ViewStartMs = 0,
        ViewEndMs = Width / Zoom,
        TopMargin = 30f,
        BottomMargin = 30f,
        LaneAreaHeight = 360f,
        LaneHeight = 60f,
        StringCount = 6,
        DrawLabels = true,
        Snapshot = Snapshot(notes)
    };
}
