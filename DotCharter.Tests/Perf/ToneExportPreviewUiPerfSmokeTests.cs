using System.Globalization;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DotCharter.Localization;
using DotCharter.Presentation.Fakes.Dialogs;
using DotCharter.UI.Views.Dialogs;
using DotCharter.UI.Views.Shell;

namespace DotCharter.Tests.Perf;

/// <summary>
///     The Tone designer's "In the game" section, attached to a real window and laid out in English, German
///     and Japanese: with listed tones the section, its button and every row measure non-zero; with no chart the
///     button is greyed and its reason shows and measures.
/// </summary>
[Collection("HeadlessUI")]
public sealed class ToneExportPreviewUiPerfSmokeTests
{
    [Fact]
    public async Task Section_MeasuresWithRows_AndShowsItsReasonWhenDisabled_InEveryCulture()
    {
        var problems = new List<string>();
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var restore = LocalizationService.Instance.ConfiguredCulture;
            try
            {
                foreach (var culture in new[] { "en-US", "de-DE", "ja-JP" })
                {
                    LocalizationService.Instance.SetConfiguredCulture(culture);
                    CultureInfo.CurrentUICulture = LocalizationService.Instance.Culture;
                    Check(culture, FakeToneDesignerScreen.Default(), listed: true, problems);
                    Check(culture, FakeToneDesignerScreen.Default().WithToneExportUnavailable(), listed: false, problems);
                }
            }
            finally
            {
                LocalizationService.Instance.SetConfiguredCulture(restore);
                CultureInfo.CurrentUICulture = LocalizationService.Instance.Culture;
            }
        }, CancellationToken.None);
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    /// <summary>
    ///     With <see cref="UiSweepRunner.CaptureEnabled" /> and <c>DOTCHARTER_RIG_CAPTURE_DIR</c> set, the PR's images:
    ///     the dialog with the section scrolled into view, then with the section taken out of the tree.
    /// </summary>
    private static void CaptureBeforeAndAfter(Window window, StackPanel section)
    {
        var dir = Environment.GetEnvironmentVariable("DOTCHARTER_RIG_CAPTURE_DIR");
        if (!UiSweepRunner.CaptureEnabled || string.IsNullOrWhiteSpace(dir)) return;
        Directory.CreateDirectory(dir);
        void Save(string file)
        {
            window.UpdateLayout();
            using var frame = window.CaptureRenderedFrame();
            Assert.NotNull(frame);
            frame.Save(Path.Combine(dir, file), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        }

        section.BringIntoView();
        Save("tone-export-preview-after.png");
        var parent = (Panel)section.Parent!;
        var index = parent.Children.IndexOf(section);
        parent.Children.Remove(section);
        Save("tone-export-preview-before.png");
        parent.Children.Insert(index, section);
    }

    private static void Check(string culture, FakeToneDesignerScreen screen, bool listed, List<string> problems)
    {
        var view = new ToneDesignerDialogView { DataContext = screen };
        var window = new Window { Width = 1400, Height = 1000, Content = DialogHost.Preview(view) };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var where = $"{culture} {(listed ? "listed" : "no chart")}";
            T Named<T>(string name) where T : Control => view.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);
            void Measured(Control c)
            {
                if (!c.IsEffectivelyVisible || c.Bounds.Width < 1 || c.Bounds.Height < 1)
                    problems.Add($"{where}: {c.Name ?? c.GetType().Name} is {c.Bounds}, visible={c.IsEffectivelyVisible}");
            }

            Measured(Named<StackPanel>("ToneExportSection"));
            var button = Named<Button>("ToneExportListButton");
            Measured(button);
            if (button.IsEffectivelyEnabled != listed) problems.Add($"{where}: List enabled={button.IsEffectivelyEnabled}");
            if (listed)
            {
                Measured(Named<Border>("ToneExportFrame"));
                Measured(Named<TextBlock>("ToneExportSummary"));
                var rows = Named<ItemsControl>("ToneExportList").GetVisualDescendants().OfType<TextBlock>().ToList();
                if (rows.Count != screen.ToneExport.Rows.Count * 2) problems.Add($"{where}: {rows.Count} row texts");
                rows.ForEach(Measured);
            }
            else
            {
                Measured(Named<TextBlock>("ToneExportUnavailable"));
                if (Named<Border>("ToneExportFrame").IsVisible) problems.Add($"{where}: the empty list shows");
            }

            if (listed && culture == "en-US") CaptureBeforeAndAfter(window, Named<StackPanel>("ToneExportSection"));
        }
        finally
        {
            window.Close();
        }
    }
}
