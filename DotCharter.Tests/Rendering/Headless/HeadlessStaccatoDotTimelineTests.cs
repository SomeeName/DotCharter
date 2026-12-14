using DotCharter.Rendering.Data;
using DotCharter.Rendering.Data.Render;
using DotCharter.UI.Controls.Layers;
using DotCharter.UI.Graphics.Vulkan2D;

namespace DotCharter.Tests.Rendering.Headless;

/// <summary>
///     The staccato mark (#1422) through the REAL 2D note layer and the offscreen Vulkan
///     renderer: the same two notes rendered with the second one plain and then marked
///     staccato. Only the marked note changes, and it gains a small white dot under its
///     head. <c>DOTCHARTER_GPU_DUMP=1</c> writes the frames (the PR's before/after).
///     GPU-gated: <c>DOTCHARTER_GPU_TESTS=1</c>.
/// </summary>
[Collection("HeadlessGpu")]
public class HeadlessStaccatoDotTimelineTests
{
    private const int Width = 800;
    private const int Height = 420;
    private const double Zoom = 0.1;
    private const double BeatMs = 500;

    [Fact]
    public void AStaccatoNote_DrawsAWhiteDotUnderItsHead_AndAPlainNoteDoesNot()
    {
        Assert.SkipWhen(!GoldenFrame.GpuTestsEnabled, "GPU headless test — set DOTCHARTER_GPU_TESTS=1 to run.");

        var plain = Note(4);
        var marked = Note(8);
        using var r = new HeadlessVulkanTimelineRenderer(Width, Height);
        var noMarkedNote = r.Render(Context([plain]), Layers());
        var before = r.Render(Context([plain, marked]), Layers());
        marked.Staccato = true;
        var after = r.Render(Context([plain, marked]), Layers());
        GoldenFrame.Dump(before, Width, Height, "tl_staccato_before");
        GoldenFrame.Dump(after, Width, Height, "tl_staccato_after");

        var plainX = X(plain);
        var markedX = X(marked);
        var head = GoldenFrame.DifferenceBounds(noMarkedNote, before, Width, Height)
                   ?? throw new Xunit.Sdk.XunitException("the second note drew nothing");
        var dot = GoldenFrame.DifferenceBounds(before, after, Width, Height)
                  ?? throw new Xunit.Sdk.XunitException("marking the note staccato changed no pixel");

        // Only the marked note's column changes: nothing near the plain note.
        Assert.True(dot.X0 > plainX + 40, $"the change starts at x={dot.X0}, near the plain note at x={plainX}");
        Assert.True(Math.Abs((dot.X0 + dot.X1) / 2 - markedX) <= 3, $"the change is centred at x={(dot.X0 + dot.X1) / 2}, the note at x={markedX}");

        // A white dot just under the head (the rows below the plain head's bottom
        // edge): there under the staccato note, not under the plain one, and not
        // there before the mark.
        var (top, bottom) = (head.Y1 + 1, head.Y1 + 14);
        Assert.True(WhitePixels(after, markedX - 4, markedX + 4, top, bottom) >= 4, $"no white dot under the staccato head in rows {top}-{bottom}");
        Assert.Equal(0, WhitePixels(before, markedX - 4, markedX + 4, top, bottom));
        Assert.Equal(0, WhitePixels(after, plainX - 4, plainX + 4, top, bottom));
    }

    [Fact]
    public void TheEditorShowsTheWrittenMarks_AStaccatoOnlyNoteHasNoAccentRing_AStaccatoAccentNoteHasBoth()
    {
        Assert.SkipWhen(!GoldenFrame.GpuTestsEnabled, "GPU headless test — set DOTCHARTER_GPU_TESTS=1 to run.");

        var note = Note(8);
        using var r = new HeadlessVulkanTimelineRenderer(Width, Height);
        var empty = r.Render(Context([]), Layers());
        var plain = r.Render(Context([note]), Layers());
        note.Staccato = true;
        var staccato = r.Render(Context([note]), Layers());
        note.Accent = true;
        var both = r.Render(Context([note]), Layers());
        note.Staccato = false;
        var accent = r.Render(Context([note]), Layers());
        GoldenFrame.Dump(staccato, Width, Height, "tl_staccato_only");
        GoldenFrame.Dump(both, Width, Height, "tl_staccato_accent");

        var x = X(note);
        var head = GoldenFrame.DifferenceBounds(empty, plain, Width, Height)
                   ?? throw new Xunit.Sdk.XunitException("the note drew nothing");
        var centreY = (head.Y0 + head.Y1) / 2;

        // The accent ring shows in the head's upper half; the staccato dot sits below the head, so a staccato
        // alone leaves the upper half exactly as a plain note's.
        var (left, right, top) = (x - 30, x + 30, head.Y0 - 15);
        Assert.True(Differing(plain, accent, left, right, top, centreY) > 0, "the accent ring is not visible above the head's centre");
        Assert.Equal(0, Differing(plain, staccato, left, right, top, centreY));
        Assert.Equal(0, Differing(accent, both, left, right, top, centreY));

        // Both marks show the dot under the head.
        var (dotTop, dotBottom) = (head.Y1 + 1, head.Y1 + 14);
        Assert.True(WhitePixels(staccato, x - 4, x + 4, dotTop, dotBottom) >= 4, "no dot under the staccato-only head");
        Assert.True(WhitePixels(both, x - 4, x + 4, dotTop, dotBottom) >= 4, "no dot under the staccato + accent head");
    }

    [Fact]
    public void TheSnapshot_KeepsRocksmithsAccentForTheThreeDPreview_AndTheWrittenAccentForTheTimeline()
    {
        var staccatoNote = Note(4);
        staccatoNote.Staccato = true;
        var accentNote = Note(8);
        accentNote.Accent = true;
        var staccatoChord = new Chord
        {
            Position = new FractionalPosition(12), Staccato = true,
            ChordNotes = [new ChordNote { StringIndex = 1, Fret = 3 }]
        };
        var snapshot = Snapshot([staccatoNote, accentNote], [staccatoChord]);

        Assert.Equal(2, snapshot.NoteCount);
        var (staccato, accent) = (snapshot.Notes[0].Flags, snapshot.Notes[1].Flags);
        Assert.True(staccato.HasFlag(NoteFlags.Accent), "the 3D preview no longer shows the staccato note as accented");
        Assert.False(staccato.HasFlag(NoteFlags.WrittenAccent), "a staccato-only note claims a written accent");
        Assert.True(accent.HasFlag(NoteFlags.Accent) && accent.HasFlag(NoteFlags.WrittenAccent));

        Assert.Equal(1, snapshot.ChordCount);
        Assert.True(snapshot.Chords[0].Flags.HasFlag(ChordFlags.Accent), "the 3D preview no longer shows the staccato chord as accented");
        Assert.False(snapshot.ChordNotes[0].Flags.HasFlag(NoteFlags.WrittenAccent), "a staccato-only chord claims a written accent");
    }

    /// <summary>Pixels that differ between two frames in the box (inclusive).</summary>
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
