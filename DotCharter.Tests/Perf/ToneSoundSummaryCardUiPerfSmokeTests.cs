using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DotCharter.Presentation.Fakes.Dialogs;
using DotCharter.UI.Controls;
using DotCharter.UI.Views.Dialogs;
using DotCharter.UI.Views.Shell;

namespace DotCharter.Tests.Perf;

/// <summary>
///     The Tone designer's sound card (#1603), built inside the production dialog host on the gallery's fake screen
///     (a measured crunch tone): the card, its EQ curve and its four rows must all measure non-zero, and the curve
///     must hold the screen's values. A card whose binding to <c>SoundSummary</c> missed still arranges, empty.
/// </summary>
[Collection("HeadlessUI")]
public sealed class ToneSoundSummaryCardUiPerfSmokeTests
{
    [Fact]
    public async Task The_sound_card_lays_out_its_curve_and_rows() =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var screen = FakeToneDesignerScreen.Default();
            var dialog = new ToneDesignerDialogView { DataContext = screen };
            var host = new DialogContainerView();
            host.DialogPanel.Children.Clear();
            host.DialogPanel.Children.Add(dialog);
            var window = new Window { Width = 1280, Height = 900, Content = host };
            window.Show();
            try
            {
                host.Measure(new Size(1280, 900));
                host.Arrange(new Rect(0, 0, 1280, 900));
                window.UpdateLayout();

                Control Named(string name)
                {
                    var control = dialog.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c.Name == name);
                    Assert.True(control is not null, $"the Tone designer has no {name}");
                    Assert.True(control!.Bounds.Width > 1 && control.Bounds.Height > 1, $"{name} laid out {control.Bounds}");
                    return control;
                }

                Named("SoundSummaryCard");
                Capture(window, dialog);
                var curve = Assert.IsType<SoundSummaryCurve>(Named("SoundSummaryCurve"));
                Named("SoundSummaryRows");
                Assert.Same(screen.SoundSummary.EqCurveDb, curve.Values);
                var texts = dialog.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
                Assert.Contains(screen.SoundSummary.DriveText, texts);
                Assert.Contains(screen.SoundSummary.GainText, texts);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);

    /// <summary>Opt-in review captures: <c>DOTCHARTER_UI_SWEEP_DUMP=1</c> plus a folder in <c>DOTCHARTER_SOUND_CARD_CAPTURE_DIR</c>; the card hidden (before) and shown (after).</summary>
    private static void Capture(Window window, Control dialog)
    {
        if (!UiSweepRunner.CaptureEnabled) return;
        var directory = Environment.GetEnvironmentVariable("DOTCHARTER_SOUND_CARD_CAPTURE_DIR");
        if (string.IsNullOrEmpty(directory)) return;
        Directory.CreateDirectory(directory);
        var card = dialog.GetVisualDescendants().OfType<Control>().First(c => c.Name == "SoundSummaryCard");
        foreach (var (name, visible) in new[] { ("before", false), ("after", true) })
        {
            card.IsVisible = visible;
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            window.UpdateLayout();
            using var frame = window.CaptureRenderedFrame();
            Assert.NotNull(frame);
            frame.Save(Path.Combine(directory, $"tone-designer-{name}.png"), new PngBitmapEncoderOptions());
        }

        card.IsVisible = true;
    }
}
