using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DotCharter.Presentation.Fakes.Dialogs;
using DotCharter.UI.Views.Dialogs;
using DotCharter.UI.Views.Shell;

namespace DotCharter.Tests.Perf;

/// <summary>
///     The "At playhead" button beside the preview start in the Rocksmith export dialog: built, attached and
///     laid out, it is measured with its label whole, sits right of the box on the same row and stays inside
///     the body. Width-shaped, so it is worth running in de-DE and ja-JP too.
/// </summary>
[Collection("HeadlessUI")]
public sealed class RocksmithExportPreviewAtPlayheadUiPerfSmokeTests
{
    public static TheoryData<int, int> Sizes => new() { { 1280, 720 }, { 1920, 1080 } };

    [Theory]
    [MemberData(nameof(Sizes))]
    public async Task TheAtPlayheadButton_IsMeasured_RightOfThePreviewStartBox(int width, int height)
    {
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var view = new RocksmithExportDialogView { DataContext = FakeRocksmithExportScreen.Full() };
            var window = new Window { Width = width, Height = height, Content = DialogHost.Preview(view) };
            window.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var box = view.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "PreviewStartBox");
                var button = view.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "PreviewStartAtPlayheadButton");
                Assert.True(button.IsEffectivelyVisible, "the button is hidden");
                var boxRect = RectIn(box, view);
                var rect = RectIn(button, view);
                Assert.True(rect.Width > 20 && rect.Height > 10, $"the button measured {rect}");
                Assert.True(boxRect.Width > 100, $"the box shrank to {boxRect}");
                Assert.True(rect.Left >= boxRect.Right - 0.5, $"the button {rect} is not right of the box {boxRect}");
                Assert.True(Math.Abs(rect.Center.Y - boxRect.Center.Y) < 2, $"the button {rect} is not on the box's row {boxRect}");
                var body = RectIn(view.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.Classes.Contains("DialogBody")), view);
                Assert.True(rect.Right <= body.Right + 0.5, $"the button {rect} runs past the body {body}");
                var label = button.GetVisualDescendants().OfType<TextBlock>().First();
                Assert.True(label.DesiredSize.Width <= label.Bounds.Width + label.Margin.Left + label.Margin.Right + 0.5, "the label is cut");

                box.BringIntoView();
                Dispatcher.UIThread.RunJobs();
                Capture(window, $"preview-at-playhead-after-{width}x{height}.png");
                button.IsVisible = false;
                window.UpdateLayout();
                Capture(window, $"preview-at-playhead-before-{width}x{height}.png");
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    private static Rect RectIn(Control control, Visual root) =>
        new(control.TranslatePoint(default, root)!.Value, control.Bounds.Size);

    private static void Capture(Window window, string file)
    {
        var dir = Environment.GetEnvironmentVariable("DOTCHARTER_RIG_CAPTURE_DIR");
        if (!UiSweepRunner.CaptureEnabled || string.IsNullOrWhiteSpace(dir)) return;
        Directory.CreateDirectory(dir);
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        var culture = System.Globalization.CultureInfo.CurrentUICulture.Name;
        frame.Save(Path.Combine(dir, $"{(culture.Length == 0 ? "inv" : culture)}-{file}"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
    }
}
