using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using DotCharter.Presentation.Fakes.Settings;
using DotCharter.UI.Views.Settings;

namespace DotCharter.Tests.Perf;

/// <summary>
///     #1478: the Files tab's tab-import rows for the note marks (four switches and the three-way slide-in picker) are
///     built, attached, laid out, measured non-zero, and wired both ways to the screen's properties.
/// </summary>
[Collection("HeadlessUI")]
public sealed class TabImportMarkSettingsUiPerfSmokeTests
{
    private const double TabWidth = 960;
    private const double TabHeight = 2400;

    [Fact]
    public async Task MarkSwitches_LayOut_AndBindBothWays()
    {
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var screen = FakeFilesSettingsScreen.Default();
            WithLaidOutTab(screen, tab =>
            {
                var switches = new (string Name, Func<bool> Read)[]
                {
                    ("GpStaccatoMarkSwitch", () => screen.GpImportStaccatoMark),
                    ("GpAccentMarkSwitch", () => screen.GpImportAccentMark),
                    ("GpLeftHandTapMarkSwitch", () => screen.GpImportLeftHandTapMark),
                    ("GpPickScrapeMarkSwitch", () => screen.GpImportPickScrapeMark)
                };
                foreach (var (name, read) in switches)
                {
                    var toggle = tab.GetVisualDescendants().OfType<ToggleSwitch>().SingleOrDefault(t => t.Name == name);
                    Assert.NotNull(toggle);
                    Assert.True(toggle.IsEffectivelyVisible && toggle.Bounds is { Width: > 1, Height: > 1 },
                        $"{name} laid out as {toggle.Bounds}");
                    Assert.True(toggle.IsChecked);
                    toggle.IsChecked = false;
                    Assert.False(read(), $"{name} did not write the screen");
                }

                var picker = tab.GetVisualDescendants().OfType<ComboBox>().Single(c => c.Name == "GpSlideInsPicker");
                Assert.True(picker.IsEffectivelyVisible && picker.Bounds is { Width: > 1, Height: > 1 },
                    $"GpSlideInsPicker laid out as {picker.Bounds}");
                Assert.Equal(3, picker.ItemCount);
                Assert.Equal(0, picker.SelectedIndex);
                picker.SelectedIndex = 1;
                Assert.Equal(1, screen.GpImportSlideIns);
                screen.GpImportSlideIns = 2;
                Assert.Equal(2, picker.SelectedIndex);
            });
        }, CancellationToken.None);
    }

    private static void WithLaidOutTab(FakeFilesSettingsScreen screen, Action<Control> assert)
    {
        var tab = new FilesSettingsView { DataContext = screen };
        var window = new Window { Width = TabWidth, Height = TabHeight, Content = tab };
        window.Show();
        try
        {
            tab.Measure(new Size(TabWidth, TabHeight));
            tab.Arrange(new Rect(0, 0, TabWidth, TabHeight));
            assert(tab);
        }
        finally
        {
            window.Close();
        }
    }
}
