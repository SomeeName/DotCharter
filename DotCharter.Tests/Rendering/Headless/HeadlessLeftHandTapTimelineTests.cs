using DotCharter.Rendering.Data;
using DotCharter.Rendering.Data.Render;
using DotCharter.UI.Controls.Layers;
using DotCharter.UI.Graphics.Vulkan2D;

namespace DotCharter.Tests.Rendering.Headless;

/// <summary>
///     #1425: the 2D timeline draws the left-hand tap mark as written (its own ring above the head), while the frame
///     snapshot hands the 3D preview the hammer-on Rocksmith gets for it.
/// </summary>
[Collection("HeadlessGpu")]
public class HeadlessLeftHandTapTimelineTests
{
    private const int Width = 800;
    private const int Height = 420;
    private const double Zoom = 0.1;
    private const double BeatMs = 500;

    [Fact]
    public void ALeftHandTap_DrawsItsOwnMarkAboveTheHead_NotTheHammerOnTriangle()
    {
        Assert.SkipWhen(!GoldenFrame.GpuTestsEnabled, "GPU headless test — set DOTCHARTER_GPU_TESTS=1 to run.");

        var plain = Note(4);
        var marked = Note(8);
        using var r = new HeadlessVulkanTimelineRenderer(Width, Height);
        var unmarked = r.Render(Context([plain, marked]), Layers());
        marked.Hopo = HopoType.HammerOn;
        var hammerOn = r.Render(Context([plain, marked]), Layers());
        marked.Hopo = HopoType.None;
        marked.LeftHandTap = true;
        var tapped = r.Render(Context([plain, marked]), Layers());
        GoldenFrame.Dump(hammerOn, Width, Height, "tl_lefthandtap_before");
        GoldenFrame.Dump(tapped, Width, Height, "tl_lefthandtap_after");

        var markedX = X(marked);
        var mark = GoldenFrame.DifferenceBounds(unmarked, tapped, Width, Height)
                   ?? throw new Xunit.Sdk.XunitException("marking the note a left-hand tap changed no pixel");
        Assert.True(Math.Abs((mark.X0 + mark.X1) / 2 - markedX) <= 3, $"the mark is centred at x={(mark.X0 + mark.X1) / 2}, the note at x={markedX}");
        Assert.True(Differing(hammerOn, tapped, mark.X0, mark.X1, mark.Y0, mark.Y1) > 0, "the left-hand tap looks like the hammer-on");
        Assert.True(SkyBluePixels(tapped, mark.X0, mark.X1, mark.Y0, mark.Y1) > 0, "no sky-blue dot in the mark");
    }

    [Fact]
    public void TheSnapshot_GivesTheThreeDPreviewAHammerOn_AndTheTimelineTheWrittenMark()
    {
        var note = Note(4);
        note.LeftHandTap = true;
        var chord = new Chord
        {
            Position = new FractionalPosition(12),
            ChordNotes = [new ChordNote { StringIndex = 1, Fret = 3, LeftHandTap = true }]
        };
        var snapshot = Snapshot([note], [chord]);

        Assert.Equal((byte)HopoType.HammerOn, snapshot.Notes[0].Hopo);
        Assert.True(snapshot.Notes[0].Flags.HasFlag(NoteFlags.LeftHandTap));
        Assert.Equal((byte)HopoType.HammerOn, snapshot.ChordNotes[0].Hopo);
        Assert.True(snapshot.ChordNotes[0].Flags.HasFlag(NoteFlags.LeftHandTap));
    }

    private static int Differing(byte[] a, byte[] b, int x0, int x1, int y0, int y1)
    {
        var n = 0;
        for (var y = Math.Max(0, y0); y <= Math.Min(Height - 1, y1); y++)
        {
            for (var x = Math.Max(0, x0); x <= Math.Min(Width - 1, x1); x++)
            {
                var i = (y * Width + x) * 4;
                if (a[i] != b[i] || a[i + 1] != b[i + 1] || a[i + 2] != b[i + 2]) n++;
            }
        }

        return n;
    }

    /// <summary>Pixels clearly bluer than red (BGRA): the sky-blue dot.</summary>
    private static int SkyBluePixels(byte[] bgra, int x0, int x1, int y0, int y1)
    {
        var n = 0;
        for (var y = Math.Max(0, y0); y <= Math.Min(Height - 1, y1); y++)
        {
            for (var x = Math.Max(0, x0); x <= Math.Min(Width - 1, x1); x++)
            {
                var i = (y * Width + x) * 4;
                if (bgra[i] > 150 && bgra[i] > bgra[i + 2] + 60) n++;
            }
        }

        return n;
    }

    private static ITimelineRenderLayer[] Layers() => [new LaneLayer(), new NoteLayer()];

    private static GuitarNote Note(int beat) =>
        new() { Position = new FractionalPosition(beat), StringIndex = 2, Fret = 5 };

    private static int X(GuitarNote n) => (int)(n.Position.GetPositionMs(Beats()) * Zoom);

    private static List<BeatMarker> Beats() =>
        [.. Enumerable.Range(0, 32).Select(i => new BeatMarker { Time = i * BeatMs, Bpm = 120 })];

    private static FrameSnapshot Snapshot(List<GuitarNote> notes, List<Chord> chords)
    {
        var ctx = new SnapshotUpdateContext
        {
            ActiveBeats = Beats(),
            ActiveNotes = notes,
            ActiveChords = chords,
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
        Snapshot = Snapshot(notes, [])
    };
}
