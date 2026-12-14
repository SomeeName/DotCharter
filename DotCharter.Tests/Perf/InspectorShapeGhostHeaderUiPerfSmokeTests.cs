using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DotCharter.Presentation.Fakes.Editor.InspectorV2;
using DotCharter.Presentation.Screens.Editor.InspectorV2;
using DotCharter.UI.Views.Editor.InspectorV3;

namespace DotCharter.Tests.Perf;

/// <summary>
///     The Shape table's "Ghost note" column header must show in full in every culture: the German word is
///     wider than the 28 px ghost column, so its slot spans the finger column too. With
///     <c>DOTCHARTER_UI_SWEEP_DUMP=1</c> and <c>DOTCHARTER_GHOST_HEADER_CAPTURE_DIR</c> it saves a PNG.
/// </summary>
[Collection("HeadlessUI")]
public sealed class InspectorShapeGhostHeaderUiPerfSmokeTests
{
    [Fact]
    public async Task TheGhostHeader_FitsItsSlot_AndMeasuresNonZero() =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var view = new InspectorV3ShapeView
            {
                DataContext = new InspectorSoundViewModel(FakeInspectorSoundSource.Chord(), FakeLocalization.English(), TimeProvider.System)
            };
            var window = new Window { Width = 560, Height = 360, Content = view };
            window.Show();
            try
            {
                window.UpdateLayout();
                Capture(window);
                var header = view.GetVisualDescendants().OfType<Grid>().First(g => g.Name == "V3ShapeHeader");
                var ghost = header.Children.OfType<TextBlock>().Single(t => Grid.GetColumn(t) == 3 && Grid.GetColumnSpan(t) == 2);
                Assert.True(ghost.Bounds.Width > 1 && ghost.Bounds.Height > 1, $"the ghost header measured {ghost.Bounds}");
                Assert.True(ghost.Bounds.Width + 0.5 >= ghost.DesiredSize.Width,
                    $"the ghost header needs {ghost.DesiredSize.Width} px in a {ghost.Bounds.Width} px slot");
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);

    private static void Capture(Window window)
    {
        if (!UiSweepRunner.CaptureEnabled) return;
        var directory = Environment.GetEnvironmentVariable("DOTCHARTER_GHOST_HEADER_CAPTURE_DIR");
        if (string.IsNullOrEmpty(directory)) return;
        Directory.CreateDirectory(directory);
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        window.UpdateLayout();
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        frame.Save(Path.Combine(directory, $"shape-header-{HeadlessSessionFixture.SweptCulture}.png"), new PngBitmapEncoderOptions());
    }
}
