using Avalonia.Controls;
using Avalonia.VisualTree;
using DotCharter.Services.Editing.Selection;
using DotCharter.Services.Editing.Tracks;
using DotCharter.Tests.Rendering.Headless;
using DotCharter.Tone.Audio.Abstractions;
using DotCharter.UI;
using DotCharter.UI.Services;
using DotCharter.UI.ViewModels.Editor;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;
using DotCharter.Services.Editing.ChordShapes;

namespace DotCharter.Tests.Perf;

/// <summary>
///     The real pictures behind MCP <c>render_measures</c> (#1390): the Inspector's fingering board for a grip draws a
///     PNG of its laid-out size that, when the session draws for real (<c>DOTCHARTER_UI_SWEEP_DUMP=1</c>), is non-empty and
///     changes with the frets AND with the finger numbers alone; the timeline of a measure range draws
///     a PNG of exactly the asked size with chart on it (offscreen Vulkan, so GPU-gated like
///     <c>Rendering/Headless</c>: <c>DOTCHARTER_GPU_TESTS=1</c>); and neither adds anything to an open window or moves the
///     editor's view.
/// </summary>
[Collection("HeadlessUI")]
public sealed class McpChartImagesUiPerfSmokeTests
{
    [Fact]
    public async Task A_grip_draws_a_board_that_changes_with_its_frets_and_with_its_fingers() =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var (images, _, arrangement, _) = Create();
            var c5 = Grip([-1, 3, 5, 5, -1, -1], [-1, 1, 3, 4, -1, -1]);
            var g5 = Grip([3, 5, 5, -1, -1, -1], [1, 3, 4, -1, -1, -1]);
            var c5OtherFingers = Grip([-1, 3, 5, 5, -1, -1], [-1, 1, 2, 3, -1, -1]);

            var first = images.Grip(arrangement, c5);
            using var bitmap = SKBitmap.Decode(first.Bytes);

            Assert.NotNull(bitmap);
            Assert.Equal((first.Width, first.Height), (bitmap.Width, bitmap.Height));
            Assert.True(first.Width >= McpChartImages.GripWidth && first.Height > 100, $"{first.Width} x {first.Height}");
            // Pixels exist only when the session draws for real (DOTCHARTER_UI_SWEEP_DUMP=1); headless drawing paints nothing.
            if (!UiSweepRunner.CaptureEnabled) return;
            Dump("mcp_render_grip", first.Bytes);
            Assert.True(DistinctColours(bitmap) > 4, "the board is blank");
            // The same grip draws the same pixels, so a difference below is the grip's.
            Assert.Equal(Pixels(first.Bytes), Pixels(images.Grip(arrangement, c5).Bytes));
            Assert.NotEqual(Pixels(first.Bytes), Pixels(images.Grip(arrangement, g5).Bytes));
            Assert.NotEqual(Pixels(first.Bytes), Pixels(images.Grip(arrangement, c5OtherFingers).Bytes));
        }, CancellationToken.None);

    [Fact]
    public async Task Drawing_adds_nothing_to_an_open_window_and_leaves_the_editor_view_alone() =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var (images, state, arrangement, _) = Create();
            using var lease = images;
            var window = new Window { Width = 400, Height = 300, Content = new Border { Child = new TextBlock { Text = "editor" } } };
            window.Show();
            try
            {
                window.UpdateLayout();
                var before = window.GetVisualDescendants().Count();
                var (zoom, anchor) = (state.PixelsPerMs, state.EditorUi.TimelineViewAnchorMs);

                images.Grip(arrangement, Grip([-1, 3, 5, 5, -1, -1], [-1, 1, 3, 4, -1, -1]));
                if (GoldenFrame.GpuTestsEnabled) images.Timeline(arrangement, arrangement.Levels[0], 0, 4000, 720, 420);
                window.UpdateLayout();

                Assert.Equal(before, window.GetVisualDescendants().Count());
                Assert.Equal((zoom, anchor), (state.PixelsPerMs, state.EditorUi.TimelineViewAnchorMs));
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);

    [Fact]
    public async Task A_measure_range_draws_a_timeline_png_of_the_asked_size()
    {
        Assert.SkipWhen(!GoldenFrame.GpuTestsEnabled, "GPU headless test — set DOTCHARTER_GPU_TESTS=1 to run.");
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var (images, _, arrangement, other) = Create();
            using var lease = images;

            var png = images.Timeline(arrangement, arrangement.Levels[0], 2000, 8000, 1080, 420);
            using var bitmap = SKBitmap.Decode(png.Bytes);

            Assert.Equal((1080, 420), (bitmap.Width, bitmap.Height));
            Assert.Equal((1080, 420), (png.Width, png.Height));
            if (GoldenFrame.DumpFrames) Dump("mcp_render_measures", png.Bytes);
            Assert.True(DistinctColours(bitmap) > 8, "the timeline is blank");
            // Another arrangement over the same span is drawn from its own notes, not the editor's.
            Assert.NotEqual(Pixels(png.Bytes), Pixels(images.Timeline(other, other.Levels[0], 2000, 8000, 1080, 420).Bytes));
        }, CancellationToken.None);
    }

    [Fact]
    public async Task The_level_asked_for_is_drawn_for_the_active_and_for_another_arrangement()
    {
        Assert.SkipWhen(!GoldenFrame.GpuTestsEnabled, "GPU headless test — set DOTCHARTER_GPU_TESTS=1 to run.");
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var (images, _, lead, rhythm) = Create();
            using var lease = images;
            foreach (var arrangement in new[] { lead, rhythm })
            {
                // A second, easier level with one note on another string: drawing it must not draw the hardest one.
                var easy = new ChartLevel();
                easy.Notes.Add(new GuitarNote { Position = new FractionalPosition(5), StringIndex = 5, Fret = 9 });
                arrangement.Levels.Insert(0, easy);
                var hard = arrangement.Levels[1];

                var hardPixels = Pixels(images.Timeline(arrangement, hard, 2000, 8000, 1080, 420).Bytes);
                var easyPixels = Pixels(images.Timeline(arrangement, easy, 2000, 8000, 1080, 420).Bytes);

                Assert.NotEqual(hardPixels, easyPixels);
                Assert.Equal(easyPixels, Pixels(images.Timeline(arrangement, easy, 2000, 8000, 1080, 420).Bytes));
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task The_timeline_draws_the_editor_waveform()
    {
        Assert.SkipWhen(!GoldenFrame.GpuTestsEnabled, "GPU headless test — set DOTCHARTER_GPU_TESTS=1 to run.");
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var (images, state, lead, _) = Create();
            using var lease = images;
            state.ShowWaveform = true;
            state.WaveformData = null;
            var bare = Pixels(images.Timeline(lead, lead.Levels[0], 0, 4000, 720, 420).Bytes);
            var peaks = new float[1000];
            for (var i = 0; i < peaks.Length; i++) peaks[i] = 0.3f + 0.6f * MathF.Abs(MathF.Sin(i * 0.37f));
            state.WaveformData = WaveformSamples.FromBasePeaks(peaks, 10.0);

            var withWave = images.Timeline(lead, lead.Levels[0], 0, 4000, 720, 420);
            if (GoldenFrame.DumpFrames) Dump("mcp_render_measures_waveform", withWave.Bytes);

            Assert.NotEqual(bare, Pixels(withWave.Bytes));
            // The editor's waveform switch is honoured too.
            state.ShowWaveform = false;
            Assert.Equal(bare, Pixels(images.Timeline(lead, lead.Levels[0], 0, 4000, 720, 420).Bytes));
            state.ShowWaveform = true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task One_vulkan_device_made_off_the_ui_thread_serves_every_call_and_size()
    {
        Assert.SkipWhen(!GoldenFrame.GpuTestsEnabled, "GPU headless test — set DOTCHARTER_GPU_TESTS=1 to run.");
        var (images, lead) = await HeadlessSessionFixture.Dispatch(() =>
        {
            var (made, _, arrangement, _) = Create();
            return (made, arrangement);
        }, CancellationToken.None);
        using var lease = images;

        // Made here, on the test thread, not on the UI thread.
        await images.PrepareAsync();
        Assert.Equal(1, images.DevicesCreated);
        var widths = new[] { 360, 1080, 2880, 720 };
        var pngs = await HeadlessSessionFixture.Dispatch(() =>
            widths.Select(w => images.Timeline(lead, lead.Levels[0], 0, w * 4000.0 / 720, w, 420)).ToList(), CancellationToken.None);

        Assert.Equal(widths, pngs.Select(p => SKBitmap.Decode(p.Bytes).Width));
        Assert.Equal(1, images.DevicesCreated);
        // A picture larger than the device is still drawn, on a larger device made for it.
        var large = await HeadlessSessionFixture.Dispatch(() => images.Timeline(lead, lead.Levels[0], 0, 4000, 3000, 500), CancellationToken.None);
        Assert.Equal((3000, 500), (large.Width, large.Height));
        Assert.Equal(2, images.DevicesCreated);
    }

    private static (McpChartImages Images, ProjectState State, Arrangement Lead, Arrangement Rhythm) Create()
    {
        var state = App.Services!.GetRequiredService<ProjectState>();
        state.TotalAudioLengthMs = 8000;
        var project = new ChartProject();
        for (var i = 0; i < 17; i++) project.Beats.Add(new BeatMarker { Time = i * 500, Bpm = 120, IsMeasure = i % 4 == 0 });
        var lead = Arrangement("Lead", 3);
        var rhythm = Arrangement("Rhythm", 0);
        project.Arrangements.Add(lead);
        project.Arrangements.Add(rhythm);
        state.ActiveProject = project;
        state.ActiveArrangement = lead;
        state.ActiveLevel = lead.Levels[0];
        var selection = new SelectionService();
        var transport = new TransportViewModel(new FakeAudioPlaybackService(), state, new FakeConfigurationService(), FakeLocalization.KeysOnly());
        var editor = new ChartEditorViewModel(state, transport, new HistoryService(new FakeAppLogger()), selection,
            new TempoService(new FakeAppLogger()), new TrackContextRegistry(state, selection), FakeLocalization.KeysOnly(), FixedChordNamingPolicy.Default);
        return (new McpChartImages(() => editor, () => transport, state, new FakeAppLogger()), state, lead, rhythm);
    }

    private static Arrangement Arrangement(string name, int stringIndex)
    {
        var arrangement = new Arrangement { Name = name, StringCount = 6, Tuning = ["E", "A", "D", "G", "B", "e"] };
        var level = new ChartLevel();
        for (var beat = 4; beat < 11; beat++)
            level.Notes.Add(new GuitarNote { Position = new FractionalPosition(beat), StringIndex = stringIndex, Fret = beat - 2 });
        // A C5 strum held as a hand shape, and an FHP anchor: the pieces a fingering review looks at.
        var c5 = Grip([-1, 3, 5, 5, -1, -1], [-1, 1, 3, 4, -1, -1]);
        arrangement.ChordTemplates.Add(c5);
        var chord = new Chord { Position = new FractionalPosition(12), TemplateId = c5.Id };
        foreach (var (s, fret) in c5.Frets) chord.ChordNotes.Add(new ChordNote { StringIndex = s, Fret = fret });
        level.Chords.Add(chord);
        level.HandShapes.Add(new HandShape { Position = new FractionalPosition(12), EndPosition = new FractionalPosition(14), TemplateId = c5.Id });
        level.Anchors.Add(new FretAnchor(new FractionalPosition(4), 2, 4));
        arrangement.Levels.Add(level);
        return arrangement;
    }

    private static ChordTemplate Grip(int[] frets, int[] fingers)
    {
        var template = new ChordTemplate { Id = 0, Name = "grip" };
        for (var s = 0; s < frets.Length; s++)
        {
            if (frets[s] < 0) continue;
            template.Frets[s] = frets[s];
            if (fingers[s] > 0) template.Fingers[s] = fingers[s];
        }

        return template;
    }

    /// <summary>Writes a picture under <c>TestResults/headless/</c> beside the test DLL, for eyeballing and PR evidence.</summary>
    private static void Dump(string name, byte[] png)
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "TestResults", "headless");
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, name + ".png"), png);
    }

    private static byte[] Pixels(byte[] png)
    {
        using var bitmap = SKBitmap.Decode(png);
        return bitmap.Bytes;
    }

    private static int DistinctColours(SKBitmap bitmap) => bitmap.Pixels.Distinct().Count();
}
