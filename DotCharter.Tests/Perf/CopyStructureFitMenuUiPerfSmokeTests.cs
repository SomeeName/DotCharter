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
///     Arrangements ▸ "Fit to each arrangement" sits under Copy structure as a checkable row. In the open menu
///     both rows lay out with a size, the row is bound to the menu view model's <c>FitCopiedStructure</c> and a click flips it.
///     With <c>DOTCHARTER_UI_SWEEP_DUMP=1</c> the open menu is written to <c>%TEMP%\dc-1562\copy-structure-fit-menu.png</c>.
/// </summary>
[Collection("HeadlessUI")]
public sealed class CopyStructureFitMenuUiPerfSmokeTests
{
    private static readonly Size Slot = new(1280, 900);

    [Fact]
    public Task TheFitRow_IsMeasuredUnderCopyStructure_AndFollowsTheShellFlag() =>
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

                var rows = top.Items.OfType<MenuItem>().ToList();
                var copy = rows.Single(r => r.Header?.ToString() == LocalizationService.Instance["Menu_CopyStructure"]);
                var fit = rows.Single(r => r.Header?.ToString() == LocalizationService.Instance["Menu_CopyStructureFit"]);
                Assert.True(copy.Bounds is { Width: > 1, Height: > 1 }, $"Copy structure laid out as {copy.Bounds}");
                Assert.True(fit.Bounds is { Width: > 1, Height: > 1 }, $"the fit row laid out as {fit.Bounds}");
                Assert.True(fit.Bounds.Top > copy.Bounds.Top, "the fit row is not below Copy structure");
                Assert.Equal(MenuItemToggleType.CheckBox, fit.ToggleType);
                Assert.NotNull(ToolTip.GetTip(fit));

                Assert.False(shell.Project.FitCopiedStructure);
                Assert.False(fit.IsChecked);
                shell.Project.FitCopiedStructure = true;
                HeadlessSettle.Settle(window);
                Assert.True(fit.IsChecked, "the row did not follow the shell flag");
                Capture(window, "copy-structure-fit-menu.png");
                shell.Project.FitCopiedStructure = false;
                top.Close();
                HeadlessSettle.Settle(window);
            }
            finally
            {
                shell.Project.FitCopiedStructure = false;
                window.Close();
            }
        }, CancellationToken.None);

    private static void Capture(Window window, string file)
    {
        if (!UiSweepRunner.CaptureEnabled) return;
        var dir = Path.Combine(Path.GetTempPath(), "dc-1562");
        Directory.CreateDirectory(dir);
        using var frame = window.CaptureRenderedFrame();
        Assert.True(frame is not null, "CaptureRenderedFrame returned null; DOTCHARTER_UI_SWEEP_DUMP=1 has to be set before the session starts");
        frame!.Save(Path.Combine(dir, file), new PngBitmapEncoderOptions());
    }
}
