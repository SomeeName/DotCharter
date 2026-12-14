using DotCharter.Rendering.Data;
using DotCharter.UI.Controls.Layers;
using DotCharter.UI.Graphics.Vulkan2D;

namespace DotCharter.Tests.Rendering.Headless;

/// <summary>
///     The slide-in mark (#1423) through the REAL 2D note layer and the offscreen Vulkan renderer: the same two notes
///     rendered with the second one plain and then marked. Only the marked note changes: a short white line runs into
///     its head from the left, from below for "from below" and from above for "from above". The snapshot half (no GPU)
///     pins that the mark reaches the render data. <c>DOTCHARTER_GPU_DUMP=1</c> writes the frames (the PR's
///     before/after). GPU-gated: <c>DOTCHARTER_GPU_TESTS=1</c>.
/// </summary>
[Collection("HeadlessGpu")]
public class HeadlessSlideInTimelineTests
{
    private const int Width = 800;
    private const int Height = 420;
    private const double Zoom = 0.1;
    private const double BeatMs = 500;

    [Fact]
    public void TheSnapshot_CarriesTheSlideIn_OfANoteAndOfAChordString()
    {
        var note = Note(4);
        note.SlideIn = SlideInDirection.FromBelow;
        var chord = new Chord { Position = new FractionalPosition(8) };
        chord.ChordNotes.Add(new ChordNote { StringIndex = 1, Fret = 5, SlideIn = SlideInDirection.FromAbove });
        chord.ChordNotes.Add(new ChordNote { StringIndex = 2, Fret = 5 });

        var snapshot = Snapshot([note], [chord]);

        Assert.Equal((byte)SlideInDirection.FromBelow, snapshot.Notes[0].SlideIn);
        Assert.Equal((byte)SlideInDirection.FromAbove, snapshot.ChordNotes[0].SlideIn);
        Assert.Equal(0, snapshot.ChordNotes[1].SlideIn);
    }

    [Theory]
    [InlineData(SlideInDirection.FromBelow, "tl_slidein_below")]
    [InlineData(SlideInDirection.FromAbove, "tl_slidein_above")]
    public void ASlideInNote_DrawsALineIntoItsHead_FromTheMarkedSide(SlideInDirection direction, string dumpName)
    {
        Assert.SkipWhen(!GoldenFrame.GpuTestsEnabled, "GPU headless test — set DOTCHARTER_GPU_TESTS=1 to run.");

        var plain = Note(4);
        var marked = Note(8);
        using var r = new HeadlessVulkanTimelineRenderer(Width, Height);
        var noMarkedNote = r.Render(Context([plain]), Layers());
        var before = r.Render(Context([plain, marked]), Layers());
        marked.SlideIn = direction;
        var after = r.Render(Context([plain, marked]), Layers());
        GoldenFrame.Dump(before, Width, Height, "tl_slidein_before");
        GoldenFrame.Dump(after, Width, Height, dumpName);

        var plainX = X(plain);
        var markedX = X(marked);
        var head = GoldenFrame.DifferenceBounds(noMarkedNote, before, Width, Height)
                   ?? throw new Xunit.Sdk.XunitException("the second note drew nothing");
        var ramp = GoldenFrame.DifferenceBounds(before, after, Width, Height)
                   ?? throw new Xunit.Sdk.XunitException("marking the slide-in changed no pixel");

        // Only the marked note's left side changes: nothing near the plain note, nothing right of the head's centre.
        Assert.True(ramp.X0 > plainX + 40, $"the change starts at x={ramp.X0}, near the plain note at x={plainX}");
        Assert.True(ramp.X1 <= markedX, $"the change reaches x={ramp.X1}, past the head's centre at x={markedX}");
        Assert.True(ramp.X0 < head.X0, $"the line starts at x={ramp.X0}, inside the head from x={head.X0}");

        // The line's far end sits below the head's centre for "from below", above it for "from above".
        var centreY = (head.Y0 + head.Y1) / 2;
        var (y0, y1) = direction == SlideInDirection.FromBelow ? (centreY + 3, centreY + 12) : (centreY - 12, centreY - 3);
        var (x0, x1) = (ramp.X0, ramp.X0 + 4);
        Assert.True(WhitePixels(after, x0, x1, y0, y1) >= 2, $"no white line end in x {x0}-{x1}, rows {y0}-{y1}");
        Assert.Equal(0, WhitePixels(before, x0, x1, y0, y1));
    }

    private static ITimelineRenderLayer[] Layers() => [new LaneLayer(), new NoteLayer()];

    private static GuitarNote Note(int beat) =>
        new() { Position = new FractionalPosition(beat), StringIndex = 2, Fret = 5 };

    private static int X(GuitarNote n) => (int)(n.Position.GetPositionMs(Beats()) * Zoom);

    /// <summary>Near-white pixels in the box (inclusive) — BGRA8, top row first.</summary>
    private static int WhitePixels(byte[] bgra, int x0, int x1, int y0, int y1)
    {
        var n = 0;
        for (var y = Math.Max(0, y0); y <= Math.Min(Height - 1, y1); y++)
        {
            for (var x = Math.Max(0, x0); x <= Math.Min(Width - 1, x1); x++)
            {
                var i = (y * Width + x) * 4;
                if (bgra[i] > 200 && bgra[i + 1] > 200 && bgra[i + 2] > 200) n++;
            }
        }

        return n;
    }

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

    private static ChartRenderContext Context(List<GuitarNote> notes)
    {
        var snapshot = Snapshot(notes, []);
        return new ChartRenderContext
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
            Snapshot = snapshot
        };
    }
}
