using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;
using DotCharter.Presentation.Shared;
using DotCharter.UI;
using DotCharter.UI.Services;
using DotCharter.UI.ViewModels.Shell;
using DotCharter.UI.Views;
using DotCharter.UI.Views.Shell;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.Tests.Perf;

/// <summary>
///     The title bar with the app's places in it, laid out at a small and a normal window
///     width: the places pill and the Settings gear measure non-zero, nothing touches the menu,
///     "Go to anything" or the window buttons, the pill is centred where there is room and
///     slides next to the menu (then drops its labels) where there is not, and the window has
///     no rail column left. Text-shaped, so it is in the release's de-DE / ja-JP layout filter;
///     run it with <c>DOTCHARTER_HEADLESS_CULTURE=de-DE</c> or <c>ja-JP</c> to check those.
/// </summary>
[Collection("HeadlessUI")]
public sealed class TitleBarPlacesUiPerfSmokeTests
{
    [Theory]
    [InlineData(1920)]
    [InlineData(1440)]
    [InlineData(1280)]
    [InlineData(1152)]
    [InlineData(1024)]
    public Task ThePlaces_FitBetweenTheMenuAndTheRightCluster(int width) =>
        HeadlessSessionFixture.Dispatch(() =>
        {
            var vm = EditorShell();
            var view = new WindowChromeView { DataContext = vm };
            var window = NarrowWidthLayout.NewWindow(width, 38, view);
            // The breakpoint class the app's main window wears at this width.
            UiBreakpointController.Apply(window, UiBreakpointController.For(width));
            window.Show();
            try
            {
                HeadlessSettle.Settle(window);
                NarrowWidthLayout.Capture(window, $"titlebar-places-{width}");

                var row = NarrowWidthLayout.Named<Grid>(view, "TitleBarRow");
                Assert.True(row.IsVisible && row.Bounds is { Width: > 0, Height: > 0 }, $"TitleBarRow laid out as {row.Bounds}");

                var places = NarrowWidthLayout.Named<TitleBarPlacesView>(view, "TitleBarPlaces");
                var pill = NarrowWidthLayout.Named<Border>(places, "PlacesPill");
                var menu = NarrowWidthLayout.Named<ContentControl>(view, "MainMenuBarHost");
                var palette = NarrowWidthLayout.Named<Button>(view, "TitleGoToAnything");
                var gear = NarrowWidthLayout.Named<RadioButton>(view, "TitleSettings");
                var buttons = row.Children.OfType<StackPanel>().Single(p => Grid.GetColumn(p) == 4);

                var (pillLeft, pillRight) = NarrowWidthLayout.Span(pill, row);
                var (_, menuRight) = NarrowWidthLayout.Span(menu, row);
                var (paletteLeft, paletteRight) = NarrowWidthLayout.Span(palette, row);
                var (gearLeft, gearRight) = NarrowWidthLayout.Span(gear, row);
                var (buttonsLeft, buttonsRight) = NarrowWidthLayout.Span(buttons, row);
                NarrowWidthLayout.Report($"[title-bar] @{width}: mode {places.Mode}, menu ends {menuRight:0.#}, "
                                         + $"pill {pillLeft:0.#}–{pillRight:0.#}, palette {paletteLeft:0.#}–{paletteRight:0.#}, "
                                         + $"gear {gearLeft:0.#}–{gearRight:0.#}, buttons {buttonsLeft:0.#}–{buttonsRight:0.#}");

                Assert.True(menu.Bounds.Width > 100, $"the menu laid out {menu.Bounds.Width:0.#} px wide");
                Assert.True(pill.Bounds is { Width: > 60, Height: > 15 }, $"the places pill laid out as {pill.Bounds}");
                Assert.True(gear.Bounds is { Width: > 15, Height: > 15 }, $"the Settings gear laid out as {gear.Bounds}");
                foreach (var place in pill.GetVisualDescendants().OfType<ToggleButton>())
                {
                    Assert.True(place.Bounds is { Width: > 15, Height: > 15 },
                        $"the place '{place.Name}' laid out as {place.Bounds}");
                }

                // Nothing overlaps: menu | places | Go to anything | gear | window buttons.
                Assert.True(pillLeft >= menuRight, $"at {width} px the places start at {pillLeft:0.#}, under the menu (ends {menuRight:0.#})");
                Assert.True(pillRight <= paletteLeft - 4, $"at {width} px the places end at {pillRight:0.#}, over \"Go to anything\" ({paletteLeft:0.#})");
                Assert.True(paletteRight <= gearLeft, "\"Go to anything\" runs into the Settings gear");
                Assert.True(gearRight <= buttonsLeft, "the Settings gear runs into the window buttons");
                Assert.True(buttonsRight <= width + 0.5, $"the window buttons end at {buttonsRight:0.#}, past the {width} px window");

                // Centred in the whole bar when there is room; otherwise next to the menu with
                // a divider, then icons only.
                var divider = NarrowWidthLayout.Named<Border>(places, "PlacesDivider");
                var captions = places.Captions;
                if (places.Mode == TitleBarPlacesMode.Centred)
                {
                    Assert.True(Math.Abs((pillLeft + pillRight) / 2 - width / 2.0) < 1,
                        $"at {width} px the places are 'centred' at {(pillLeft + pillRight) / 2:0.#}, not {width / 2.0:0.#}");
                    Assert.False(divider.IsVisible, "a centred switcher shows the divider meant for the beside-the-menu spot");
                }
                else
                {
                    Assert.True(divider.IsVisible && divider.Bounds.Height > 0, "the switcher sits next to the menu with no divider");
                    Assert.True(pillLeft - menuRight < 40, $"the switcher is not next to the menu ({pillLeft - menuRight:0.#} px away)");
                }

                Assert.All(captions, c => Assert.Equal(places.ShowsLabels, c.IsVisible));
                Assert.Equal(places.Mode != TitleBarPlacesMode.IconsAndShortSearch,
                    NarrowWidthLayout.Named<TextBlock>(view, "TitleGoToAnythingText").IsVisible);
                if (width >= 1920)
                    Assert.Equal(TitleBarPlacesMode.Centred, places.Mode);
                if (width <= 1024)
                    Assert.NotEqual(TitleBarPlacesMode.Centred, places.Mode);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);

    /// <summary>The real window: the title bar holds the places and there is no rail column, so
    /// the title bar and the screens below it start at the window's left edge.</summary>
    [Fact]
    public Task TheWindow_HasNoRailColumn() =>
        HeadlessSessionFixture.Dispatch(() =>
        {
            var vm = EditorShell();
            var window = new MainWindow { DataContext = vm, Width = 1280, Height = 800 };
            window.Show();
            // Not closed here: closing the shell runs its shutdown, which this harness cannot
            // host. The dispatch closes every window it opened when it ends.
            HeadlessSettle.Settle(window);
            var grid = NarrowWidthLayout.Named<Grid>(window, "TitleContentGrid");
            Assert.True(grid.ColumnDefinitions.Count <= 1, $"TitleContentGrid has {grid.ColumnDefinitions.Count} columns — a rail column is back");
            Assert.DoesNotContain(window.GetVisualDescendants(), v => v.GetType().Name == "ActivityRailView");

            var chrome = window.WindowChrome;
            Assert.Equal(0, NarrowWidthLayout.Span(chrome, window).Left, 1);
            Assert.Equal(window.Bounds.Width, chrome.Bounds.Width, 1);
            var places = NarrowWidthLayout.Named<TitleBarPlacesView>(chrome, "TitleBarPlaces");
            Assert.True(places.IsEffectivelyVisible && places.Bounds.Width > 60, $"the editor's title bar shows no places ({places.Bounds})");
        }, CancellationToken.None);

    private static MainWindowViewModel EditorShell()
    {
        var vm = App.Services?.GetRequiredService<MainWindowViewModel>()
                 ?? throw new InvalidOperationException("the headless app session did not boot.");
        foreach (var dialog in vm.Dialogs.AllDialogs)
        {
            if (dialog.IsOpen)
                dialog.RequestClose();
        }

        vm.CommandPalette.Close();
        vm.ToneRig.IsPedalboardOpen = false;
        vm.Panels.IsGameplayPresentation = false;
        vm.SelectedMainTabIndex = 0;
        return vm;
    }
}
