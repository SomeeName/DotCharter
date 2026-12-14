using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using DotCharter.Localization;
using DotCharter.UI;
using DotCharter.UI.ViewModels.Shell;
using DotCharter.UI.Views.Shell;
using DotCharter.UI.Views.Shell.Menus;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.Tests.Perf;

/// <summary>
///     Arrangements ▸ Convert tuning is a submenu with one row per target tuning, bound to
///     <c>ShellDialogsViewModel.ConvertTuning.Targets</c>. In the open menu the row and its open submenu's rows lay out with a
///     size, one row per target. With <c>DOTCHARTER_UI_SWEEP_DUMP=1</c> the open submenu is written to
///     <c>%TEMP%\dc-1586\convert-tuning-menu.png</c>.
/// </summary>
[Collection("HeadlessUI")]
public sealed class ConvertTuningMenuUiPerfSmokeTests
{
    private static readonly Size Slot = new(1280, 900);

    [Fact]
    public Task TheConvertTuningRow_OpensOneMeasuredRowPerTarget() =>
        HeadlessSessionFixture.Dispatch(() =>
        {
            var shell = (App.Services ?? throw new InvalidOperationException("the headless app session did not boot"))
                .GetRequiredService<MainWindowViewModel>();
            var view = new MainMenuView
            {
                DataContext = shell,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
            };
            var window = new Window { Width = Slot.Width, Height = Slot.Height, Content = view, Background = UiSweepRunner.ShellBackground() };
            window.Show();
            try
            {
                HeadlessSettle.Settle(window);
                var top = view.TopLevelMenus().OfType<ArrangementsMenu>().Single();
                MenuFlyoutPrewarmer.Realize(top, Slot);
                top.Open();
                HeadlessSettle.Settle(window);

                var convert = top.Items.OfType<MenuItem>().Single(r => r.Header?.ToString() == LocalizationService.Instance["Menu_ConvertTuning"]);
                Assert.True(convert.Bounds is { Width: > 1, Height: > 1 }, $"Convert tuning laid out as {convert.Bounds}");
                Assert.NotNull(ToolTip.GetTip(convert));
                Assert.NotEmpty(shell.ShellDialogs.ConvertTuning.Targets);

                convert.Open();
                HeadlessSettle.Settle(window);
                var rows = convert.GetRealizedContainers().OfType<MenuItem>().ToList();
                Assert.Equal(shell.ShellDialogs.ConvertTuning.Targets.Count, rows.Count);
                Assert.Equal(shell.ShellDialogs.ConvertTuning.Targets[0].Label, rows[0].Header?.ToString());
                Assert.All(rows, r => Assert.True(r.Bounds is { Width: > 1, Height: > 1 }, $"{r.Header} laid out as {r.Bounds}"));
                Assert.Same(shell.ShellDialogs.ConvertTuning.Targets[0].Command, rows[0].Command);
                Capture(window, "convert-tuning-menu.png");
                convert.Close();
                top.Close();
                HeadlessSettle.Settle(window);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);

    private static void Capture(Window window, string file)
    {
        if (!UiSweepRunner.CaptureEnabled) return;
        var dir = Path.Combine(Path.GetTempPath(), "dc-1586");
        Directory.CreateDirectory(dir);
        using var frame = window.CaptureRenderedFrame();
        Assert.True(frame is not null, "CaptureRenderedFrame returned null; DOTCHARTER_UI_SWEEP_DUMP=1 has to be set before the session starts");
        frame!.Save(Path.Combine(dir, file), new PngBitmapEncoderOptions());
    }
}
