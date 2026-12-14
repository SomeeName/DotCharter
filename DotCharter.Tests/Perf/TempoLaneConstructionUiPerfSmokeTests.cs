using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using DotCharter.Services.Editing.Selection;
using DotCharter.Services.Editing.Tracks;
using DotCharter.UI.Controls;
using DotCharter.UI.Editing.Tracks;
using DotCharter.UI.ViewModels.Editor;
using DotCharter.Tests.Perf.Guide;
using DotCharter.Services.Editing.ChordShapes;

namespace DotCharter.Tests.Perf;

/// <summary>
///     #1488, #1507: the timeline with its tempo lane open and closed. Built, attached to a real window and laid out: the
///     renderer measures non-zero, the lane takes its open and closed heights as its own row between the measure band
///     and the note lanes, and the note lanes start under it. With <c>DOTCHARTER_UI_SWEEP_DUMP=1</c> the timeline is
///     drawn offscreen by the real layers and both states are captured.
/// </summary>
[Collection("HeadlessUI")]
public sealed class TempoLaneConstructionUiPerfSmokeTests
{
    [Fact]
    public async Task The_lane_opens_and_closes_as_its_own_row_over_the_note_lanes()
    {
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var (editor, state, arrangement, transport) = CreateEditor();
            var renderer = new ChartRenderer { Editor = editor, Transport = transport, Width = 900, Height = 360, PixelsPerMs = 0.035 };
            var window = new Window { Width = 900, Height = 360, Content = renderer };
            window.Show();
            try
            {
                var ribbon = editor.TrackContexts.GetOrCreate(arrangement).Ribbon;
                window.UpdateLayout();
                Assert.True(renderer.Bounds is { Width: > 0, Height: > 0 });
                Assert.True(renderer.TopRibbon.TempoLaneOpen);
                Assert.Equal(RibbonLayout.TempoLaneHeight, renderer.TopRibbon.TempoHeight);
                AssertOwnRow(renderer.TopRibbon, renderer.TopMargin);
                Capture(window, renderer, "1507-tempo-lane-open");

                ribbon.ShowTempoLane = false;
                window.UpdateLayout();
                Assert.False(renderer.TopRibbon.TempoLaneOpen);
                Assert.Equal(RibbonLayout.TempoStripHeight, renderer.TopRibbon.TempoHeight);
                AssertOwnRow(renderer.TopRibbon, renderer.TopMargin);
                Assert.True(renderer.Bounds is { Width: > 0, Height: > 0 });
                Capture(window, renderer, "1507-tempo-lane-closed");
            }
            finally
            {
                window.Content = null;
                window.Close();
            }
        }, CancellationToken.None);
    }

    // The lane starts where the measure band ends and ends above the separator over the note lanes.
    private static void AssertOwnRow(RibbonLayout ribbon, double topMargin)
    {
        Assert.Equal(ribbon.MetadataY + ribbon.Band, ribbon.TempoY, 3);
        Assert.True(ribbon.TempoY + ribbon.TempoHeight + RibbonLayout.SeparatorHeight <= topMargin + 0.001,
            $"the lane ends at {ribbon.TempoY + ribbon.TempoHeight}, the note lanes start at {topMargin}");
    }

    private static void Capture(Window window, ChartRenderer renderer, string name)
    {
        if (!UiSweepRunner.CaptureEnabled) return;
        var width = (int)renderer.Bounds.Width;
        var height = (int)renderer.Bounds.Height;
        var pixels = GuideChartFrames.Timeline(renderer, width, height, 0, message =>
        {
            Directory.CreateDirectory(NarrowWidthLayout.ArtifactDirectory);
            File.AppendAllText(Path.Combine(NarrowWidthLayout.ArtifactDirectory, "capture.log"), message + Environment.NewLine);
        });
        if (pixels == null) return;
        using var bitmap = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Bgra8888,
            AlphaFormat.Opaque);
        using (var buffer = bitmap.Lock()) Marshal.Copy(pixels, 0, buffer.Address, pixels.Length);
        var previous = renderer.Child;
        try
        {
            renderer.Child = new Image { Source = bitmap, IsHitTestVisible = false };
            HeadlessSettle.Settle(window);
            NarrowWidthLayout.Capture(window, name);
        }
        finally
        {
            renderer.Child = previous;
        }
    }

    /// <summary>Sixteen 4/4 bars: 120 BPM, a step to 150 at bar 5, then a ramp down to 110 across bars 9 and 10.</summary>
    private static (ChartEditorViewModel Editor, ProjectState State, Arrangement Arrangement, TransportViewModel Transport) CreateEditor()
    {
        var logger = new FakeAppLogger();
        var state = new ProjectState();
        var selection = new SelectionService();
        var history = new HistoryService(logger);
        var config = new FakeConfigurationService();

        var project = new ChartProject();
        var time = 0.0;
        for (var i = 0; i < 64; i++)
        {
            var bpm = i switch
            {
                < 16 => 120.0,
                < 32 => 150.0,
                < 40 => 150.0 - (i - 31) * 5,
                _ => 110.0
            };
            project.Beats.Add(new BeatMarker
            {
                Time = time, Bpm = bpm, BeatsInMeasure = 4, NoteDenominator = 4, IsMeasure = i % 4 == 0
            });
            time += 60000.0 / bpm;
        }

        var arrangement = new Arrangement { Name = "Lead", ArrangementType = ArrangementType.Lead };
        arrangement.Levels.Add(new ChartLevel());
        project.Arrangements.Add(arrangement);
        state.ActiveProject = project;
        state.ActiveArrangement = arrangement;
        state.ActiveLevel = arrangement.Levels[0];

        var transport = new TransportViewModel(new FakeAudioPlaybackService(), state, config, FakeLocalization.KeysOnly());
        var registry = new TrackContextRegistry(state, selection);
        var editor = new ChartEditorViewModel(state, transport, history, selection, new TempoService(logger), registry,
            FakeLocalization.English(), FixedChordNamingPolicy.Default);
        return (editor, state, arrangement, transport);
    }
}
