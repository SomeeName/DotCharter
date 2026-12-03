using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using DotCharter.UI;
using DotCharter.UI.ViewModels.Shell;
using DotCharter.UI.Views.PlayMode.Screens;
using DotCharter.UI.Views.Shell.Popovers;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.Tests.Perf;

/// <summary>
///     The "Metronome volume" and "Clap volume" sliders in the Mix popover
///     and in the in-game audio settings: each view builds, attaches and lays out
///     both sliders with a real size, and each slider is bound both ways to its own
///     level on the transport.
/// </summary>
[Collection("HeadlessUI")]
public sealed class ClickVolumeSlidersUiPerfSmokeTests
{
    private const double WindowHeight = 1100;

    [Theory]
    [InlineData("mix")]
    [InlineData("game-audio")]
    public Task BothSliders_LayOut_AndAreBoundToTheirOwnLevel(string viewName) =>
        HeadlessSessionFixture.Dispatch(() =>
        {
            var services = App.Services
                           ?? throw new InvalidOperationException("the headless app session did not boot.");
            var shell = services.GetRequiredService<MainWindowViewModel>();
            var levels = shell.Transport.ClickVolumes;

            Control view = viewName == "mix"
                ? new MixPopoverView { DataContext = shell }
                : new GameSettingsAudioView { DataContext = shell.PlayMode };
            var width = viewName == "mix" ? 400 : 1100;
            // Play Mode draws its screens over a dark backdrop; the window stands in for it.
            var window = new Window
            {
                Width = width,
                Height = WindowHeight,
                Content = view,
                DataContext = shell,
                Background = Brushes.Black
            };
            if (viewName != "mix")
            {
                foreach (var grammar in PlayModeViewGrammar)
                    window.Styles.Add(new StyleInclude(new Uri("avares://DotCharter/")) { Source = new Uri(grammar) });
            }

            window.Show();
            try
            {
                levels.MetronomeVolume = 37;
                levels.ClapVolume = 64;
                view.Measure(new Size(width, WindowHeight));
                view.Arrange(new Rect(0, 0, width, WindowHeight));
                window.UpdateLayout();
                Capture(window, viewName);

                var sliders = view.GetVisualDescendants().OfType<Slider>()
                    .Where(s => s.Maximum == 100 && s.Minimum == 0)
                    .ToList();
                Assert.True(sliders.Count == 2, $"{viewName}: expected the two click-level sliders, found {sliders.Count}");
                foreach (var slider in sliders)
                {
                    Assert.True(slider.Bounds is { Width: > 1, Height: > 1 },
                        $"{viewName}: a click-level slider laid out as {slider.Bounds}");
                }

                var metronome = Assert.Single(sliders, s => s.Value == 37);
                var clap = Assert.Single(sliders, s => s.Value == 64);

                metronome.Value = 12;
                Assert.Equal(12, levels.MetronomeVolume);
                Assert.Equal(64, levels.ClapVolume);
                clap.Value = 90;
                Assert.Equal(90, levels.ClapVolume);
                Assert.Equal(12, levels.MetronomeVolume);
            }
            finally
            {
                levels.MetronomeVolume = 100;
                levels.ClapVolume = 100;
                window.Close();
            }
        }, TestContext.Current.CancellationToken);

    /// <summary>A picture for review, only with <c>DOTCHARTER_UI_SWEEP_DUMP=1</c> (the
    /// switch that puts the headless session on Skia); taken before the asserts.</summary>
    private static void Capture(Window window, string id)
    {
        if (!UiSweepRunner.CaptureEnabled) return;

        var dir = Path.Combine(AppContext.BaseDirectory, "TestResults", "click-volume");
        Directory.CreateDirectory(dir);
        HeadlessWindowExtensions.CaptureRenderedFrame(window)?.Save(Path.Combine(dir, id + ".png"), new PngBitmapEncoderOptions());
    }

    /// <summary>What <c>PlayModeView.axaml</c>'s own <c>UserControl.Styles</c> includes.</summary>
    private static readonly string[] PlayModeViewGrammar =
    [
        "avares://DotCharter/Styles/SongListHeaderStyles.axaml",
        "avares://DotCharter/Views/PlayMode/PlayModeStyles.axaml"
    ];
}
