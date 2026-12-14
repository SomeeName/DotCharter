using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Dock.Avalonia.Controls;
using Dock.Model;
using Dock.Model.Core;
using DotCharter.Presentation.Screens.Editor.InspectorV2;
using DotCharter.Services.Editing.Selection;
using DotCharter.UI;
using DotCharter.UI.Docking;
using DotCharter.UI.ViewModels.Shell;
using DotCharter.UI.Views;
using DotCharter.UI.Views.Editor;
using DotCharter.UI.Views.Shell.Menus;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.Tests.Perf;

/// <summary>
///     #1509 on the real shell: after every dock operation (side and bottom, float and dock
///     home, close and reopen through the View menu, the shortcut and the pane's own close
///     button, a drop onto an edge of the dock, and each kind of saved layout at start-up) the
///     Inspector is on screen: its header tabs and the selected note's content are attached and
///     measured, and it fills its dock (no empty panel beside it).
/// </summary>
[Collection("HeadlessUI")]
public sealed class InspectorDockOperationsUiPerfSmokeTests
{
    [Fact]
    public Task MovedToTheSide_AndBackToTheBottom() =>
        HeadlessSessionFixture.Dispatch(() => WithShell((window, vm) =>
        {
            AssertShown(window, "start");
            vm.Panels.SideInspector.ShowAtSideCommand.Execute(null);
            HeadlessSettle.Settle(window);
            AssertShown(window, "moved to the side");
            NarrowWidthLayout.Capture(window, "inspector-dock-side");
            vm.Panels.SideInspector.ShowAtBottomCommand.Execute(null);
            HeadlessSettle.Settle(window);
            AssertShown(window, "moved back to the bottom");
            NarrowWidthLayout.Capture(window, "inspector-dock-bottom");
        }), CancellationToken.None);

    [Fact]
    public Task Floated_AndDockedHome() =>
        HeadlessSessionFixture.Dispatch(() => WithShell((window, vm) =>
        {
            var dock = Controller(window);
            dock.FloatPane("Inspector", 100, 100, 600, 420);
            HeadlessSettle.Settle(window);
            Assert.True(vm.Panels.IsInspectorFloating, "floating did not reach the shell");
            var floatWindow = Assert.Single(window.OwnedWindows);
            AssertShown(floatWindow, "floating");
            NarrowWidthLayout.Capture(floatWindow, "inspector-dock-float");

            Assert.True(dock.DockPaneHome("Inspector"));
            HeadlessSettle.Settle(window);
            AssertShown(window, "docked home");
        }), CancellationToken.None);

    [Fact]
    public Task ClosedAndReopened_ThroughTheViewMenu() =>
        HeadlessSessionFixture.Dispatch(() => WithShell((window, vm) =>
        {
            foreach (var side in new[] { false, true })
            {
                if (side) vm.Panels.SideInspector.ShowAtSideCommand.Execute(null);
                // The View menu item is a check box bound two-way to this flag.
                vm.Panels.IsInspectorVisible = false;
                HeadlessSettle.Settle(window);
                Assert.Empty(Inspectors(window));
                vm.Panels.IsInspectorVisible = true;
                HeadlessSettle.Settle(window);
                AssertShown(window, side ? "reopened at the side" : "reopened at the bottom");
            }
            NarrowWidthLayout.Capture(window, "inspector-dock-reopened-view-menu");
        }), CancellationToken.None);

    [Fact]
    public Task ClosedAndReopened_ThroughTheShortcut() =>
        HeadlessSessionFixture.Dispatch(() => WithShell((window, vm) =>
        {
            NarrowWidthLayout.Named<Control>(window, "MainChartRenderer").Focus();
            window.KeyPress(Key.F9, RawInputModifiers.None, PhysicalKey.F9, null);
            window.KeyRelease(Key.F9, RawInputModifiers.None, PhysicalKey.F9, null);
            HeadlessSettle.Settle(window);
            Assert.False(vm.Panels.IsInspectorVisible, "F9 did not close the Inspector");
            NarrowWidthLayout.Named<Control>(window, "MainChartRenderer").Focus();
            window.KeyPress(Key.F9, RawInputModifiers.None, PhysicalKey.F9, null);
            window.KeyRelease(Key.F9, RawInputModifiers.None, PhysicalKey.F9, null);
            HeadlessSettle.Settle(window);
            Assert.True(vm.Panels.IsInspectorVisible, "F9 did not reopen the Inspector");
            AssertShown(window, "reopened with F9");
        }), CancellationToken.None);

    [Fact]
    public Task ClosedFromItsOwnCloseButton_AndReopened() =>
        HeadlessSessionFixture.Dispatch(() => WithShell((window, vm) =>
        {
            var dock = Controller(window);
            dock.Factory!.CloseDockable(dock.FindPane("Inspector")!);
            HeadlessSettle.Settle(window);
            Assert.False(vm.Panels.IsInspectorVisible, "closing the pane left the View menu checked");
            vm.Panels.IsInspectorVisible = true;
            HeadlessSettle.Settle(window);
            AssertShown(window, "reopened after the pane's close button");
        }), CancellationToken.None);

    /// <summary>
    ///     Dropping the floated Inspector on an EDGE of its dock: Dock splits the host, puts the
    ///     Inspector in a new half-size dock and leaves the original dock, which never collapses,
    ///     as an empty dark panel beside it. The host has one pane, so the Inspector must come
    ///     back filling the dock.
    /// </summary>
    [Theory]
    [InlineData(DockOperation.Left)]
    [InlineData(DockOperation.Right)]
    [InlineData(DockOperation.Top)]
    [InlineData(DockOperation.Bottom)]
    public Task DroppedOnAnEdgeOfItsDock_FillsTheDock(DockOperation edge) =>
        HeadlessSessionFixture.Dispatch(() => WithShell((window, vm) =>
        {
            var dock = Controller(window);
            dock.FloatPane("Inspector", 100, 100, 600, 420);
            HeadlessSettle.Settle(window);
            var source = dock.GetFloatWindow("Inspector")!.Layout!.ActiveDockable!;
            var target = dock.Layout!.VisibleDockables![0];
            // What Dock's HostWindowState runs when a float window is dropped on a dock target.
            Assert.True(new DockManager(new DockService()).ValidateDockable(source, target, DragAction.Move, edge, true));
            HeadlessSettle.Settle(window);
            Assert.False(vm.Panels.IsInspectorFloating);
            AssertShown(window, $"dropped on the {edge} edge");
            NarrowWidthLayout.Capture(window, $"inspector-dock-dropped-{edge}");
        }), CancellationToken.None);

    /// <summary>Each kind of saved layout at start-up, at the bottom and at the side: shown, or
    /// (pinned or closed) shown again by the View menu.</summary>
    [Theory]
    [InlineData("Docked", false)]
    [InlineData("Floating", false)]
    [InlineData("Pinned", false)]
    [InlineData("Closed", false)]
    [InlineData("Docked", true)]
    [InlineData("Floating", true)]
    [InlineData("Pinned", true)]
    [InlineData("Closed", true)]
    public Task ASavedLayout_IsRestoredWithTheInspectorOnScreen(string mode, bool side) =>
        HeadlessSessionFixture.Dispatch(() => WithShell((window, vm) =>
        {
            switch (mode)
            {
                case "Docked":
                    AssertShown(window, "restored docked");
                    break;
                case "Floating":
                    Assert.True(vm.Panels.IsInspectorFloating);
                    AssertShown(Assert.Single(window.OwnedWindows), "restored floating");
                    break;
                case "Pinned" when side:
                    // At the side Dock's auto-hide is off (the side Inspector has its own pin): it comes back docked.
                    AssertShown(window, "restored pinned at the side");
                    break;
                default:
                    Assert.Empty(Inspectors(window));
                    if (vm.Panels.IsInspectorVisible)
                    {
                        vm.Panels.IsInspectorVisible = false;
                        HeadlessSettle.Settle(window);
                    }
                    vm.Panels.IsInspectorVisible = true;
                    HeadlessSettle.Settle(window);
                    AssertShown(window, $"restored {mode}, then opened from the View menu");
                    break;
            }
        }, cfg => cfg.DockLayout = Snapshot(new DockPaneState { Mode = mode, FloatX = 80, FloatY = 80, FloatWidth = 560, FloatHeight = 420 }),
            side), CancellationToken.None);

    /// <summary>A broken or empty saved layout starts on the default: the Inspector docked and on screen.</summary>
    [Theory]
    [InlineData("empty")]
    [InlineData("null-entry")]
    [InlineData("unknown-mode")]
    [InlineData("other-version")]
    [InlineData("unusable-float")]
    public Task ABrokenSavedLayout_FallsBackToTheDefault(string kind) =>
        HeadlessSessionFixture.Dispatch(() => WithShell((window, vm) =>
        {
            Assert.True(vm.Panels.IsInspectorVisible);
            if (vm.Panels.IsInspectorFloating) AssertShown(Assert.Single(window.OwnedWindows), kind);
            else AssertShown(window, kind);
        }, cfg => cfg.DockLayout = kind switch
        {
            "empty" => new DockLayoutState(),
            "null-entry" => new DockLayoutState { Panes = { ["Inspector"] = null! } },
            "unknown-mode" => Snapshot(new DockPaneState { Mode = "Sideways" }),
            "other-version" => new DockLayoutState { Version = 99, Panes = { ["Inspector"] = new DockPaneState { Mode = "Closed" } } },
            _ => Snapshot(new DockPaneState { Mode = "Floating", FloatX = double.NaN, FloatY = double.PositiveInfinity, FloatWidth = double.NaN, FloatHeight = -5 })
        }), CancellationToken.None);

    /// <summary>
    ///     In Classic the header combo is hidden (the tab captions keep their room), so the layout
    ///     choice lives in the menu behind the arrow in the pane's title row, next to pin and close.
    ///     The test clicks that arrow as a user would, finds Classic plus the dock's layouts, picks
    ///     one, and checks the layout changed. Bottom and side have different layout lists.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task TheTitleRowMenu_OpensWithEveryLayout_AndPicksOne(bool side) =>
        HeadlessSessionFixture.Dispatch(() => WithShell((window, vm) =>
        {
            var layouts = vm.Inspector.SoundV2.Layouts;
            var before = layouts.Selected;
            try
            {
                layouts.Selected = layouts.Options.First(o => o.Key == InspectorLayoutKeys.Classic);
                HeadlessSettle.Settle(window);
                var view = Assert.Single(window.GetVisualDescendants().OfType<InspectorView>());
                Assert.False(NarrowWidthLayout.Named<ComboBox>(view, "InspectorLayoutPicker").IsEffectivelyVisible,
                    "the header combo shows in Classic and takes the tab captions' room");
                var chrome = view.FindAncestorOfType<ToolChromeControl>()
                             ?? throw new Xunit.Sdk.XunitException("the Inspector has no title row");
                var arrow = chrome.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "PART_MenuButton");
                Assert.True(arrow.IsEffectivelyVisible && arrow.Bounds.Width > 1, "the title row's menu arrow is not shown");
                Click(window, arrow);
                var menu = Assert.IsType<MenuFlyout>(arrow.Flyout);
                Assert.True(menu.IsOpen, "clicking the title row's arrow opened no menu");
                var group = menu.Items.OfType<MenuItem>().SingleOrDefault(m => m.Name == "InspectorChromeLayoutMenu")
                            ?? throw new Xunit.Sdk.XunitException("the title row's menu has no layout entry");
                var rows = group.Items.OfType<MenuItem>().ToList();
                Assert.Equal(layouts.Options.Select(o => o.Caption), rows.Select(r => (string)r.Header!));
                Assert.Contains(rows, r => r.Header as string == layouts.Options.First(o => o.Key == InspectorLayoutKeys.Classic).Caption);
                Assert.True(rows.Count >= 5, $"only {rows.Count} layouts are offered");
                Assert.True(rows[0].IsChecked, "Classic is not checked while it is the layout");
                NarrowWidthLayout.Capture(window, side ? "inspector-title-menu-side" : "inspector-title-menu-bottom");

                rows[2].Command!.Execute(rows[2].CommandParameter);
                menu.Hide();
                HeadlessSettle.Settle(window);
                Assert.Equal(layouts.Options[2], layouts.Selected);
                AssertShown(window, "a layout picked from the title row");
            }
            finally
            {
                layouts.Selected = before;
            }
        }, side: side), CancellationToken.None);

    /// <summary>View > Inspector layout offers the same choice, filled when the View menu opens.</summary>
    [Fact]
    public Task TheViewMenu_OffersEveryLayout_AndPicksOne() =>
        HeadlessSessionFixture.Dispatch(() => WithShell((window, vm) =>
        {
            var layouts = vm.Inspector.SoundV2.Layouts;
            var before = layouts.Selected;
            var viewMenu = window.GetVisualDescendants().OfType<ViewMenu>().FirstOrDefault()
                           ?? window.GetLogicalDescendants().OfType<ViewMenu>().First();
            try
            {
                layouts.Selected = layouts.Options.First(o => o.Key == InspectorLayoutKeys.Classic);
                viewMenu.IsSubMenuOpen = true;
                HeadlessSettle.Settle(window);
                Assert.NotNull(viewMenu.LayoutMenu());
                var rows = viewMenu.LayoutRows();
                Assert.Equal(layouts.Options.Select(o => o.Caption), rows.Select(r => (string)r.Header!));
                Assert.True(rows[0].IsChecked, "Classic is not checked while it is the layout");
                rows[1].Command!.Execute(rows[1].CommandParameter);
                Assert.Equal(layouts.Options[1], layouts.Selected);
            }
            finally
            {
                viewMenu.IsSubMenuOpen = false;
                layouts.Selected = before;
            }
        }), CancellationToken.None);

    internal static void Click(Window window, Control target)
    {
        var at = target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), window)
                 ?? throw new Xunit.Sdk.XunitException($"{target.Name} is not in the window");
        window.MouseDown(at, MouseButton.Left);
        window.MouseUp(at, MouseButton.Left);
        HeadlessSettle.Settle(window);
    }

    private static DockLayoutState Snapshot(DockPaneState inspector) => new() { Panes = { ["Inspector"] = inspector } };

    private static List<InspectorView> Inspectors(Window window) =>
    [
        .. window.GetVisualDescendants().OfType<InspectorView>(),
        .. window.OwnedWindows.SelectMany(w => w.GetVisualDescendants().OfType<InspectorView>())
    ];

    /// <summary>One Inspector in <paramref name="top" />: its tab row and the selected note's
    /// content measured non-zero, and as big as the dock it sits in.</summary>
    internal static void AssertShown(Window top, string when)
    {
        var view = Assert.Single(top.GetVisualDescendants().OfType<InspectorView>());
        Assert.True(view.IsEffectivelyVisible, $"the Inspector is hidden ({when})");
        var tabs = NarrowWidthLayout.Named<Control>(view, "InspectorTabRow");
        Assert.True(tabs.Bounds is { Width: > 1, Height: > 1 }, $"the Inspector's tabs measured {tabs.Bounds} ({when})");
        var note = NarrowWidthLayout.Named<Panel>(view, "SoundTabPanel");
        var content = note.Children.FirstOrDefault(c => c.IsVisible);
        Assert.True(note.IsEffectivelyVisible && content is { Bounds: { Width: > 1, Height: > 1 } },
            $"the selected note's content measured {content?.Bounds} ({when})");
        var host = view.FindAncestorOfType<DockControl>()
                   ?? throw new Xunit.Sdk.XunitException($"the Inspector is not in a dock ({when})");
        Assert.True(view.Bounds.Width >= host.Bounds.Width - 8 && view.Bounds.Height >= host.Bounds.Height - 40,
            $"the Inspector is {view.Bounds.Width:0}x{view.Bounds.Height:0} in a {host.Bounds.Width:0}x{host.Bounds.Height:0} dock ({when})");
    }

    internal static DockLayoutController Controller(MainWindow window)
    {
        var field = typeof(MainWindow).GetField("_dockController", BindingFlags.NonPublic | BindingFlags.Instance)
            ?? throw new InvalidOperationException("MainWindow._dockController has moved: repoint this test.");
        return (DockLayoutController)field.GetValue(window)!;
    }

    internal static void WithShell(Action<MainWindow, MainWindowViewModel> body, Action<AppConfig>? configure = null, bool side = false)
    {
        var services = App.Services ?? throw new InvalidOperationException("the headless app session did not boot.");
        var vm = services.GetRequiredService<MainWindowViewModel>();
        var state = services.GetRequiredService<ProjectState>();
        var selection = services.GetRequiredService<ISelectionService>();
        selection.ClearSelections();
        var cfg = vm.AppConfig;
        var saved = (cfg.WindowWidth, cfg.WindowHeight, cfg.InspectorAtSide, cfg.SideInspectorPinned, cfg.SideInspectorWidth, cfg.DockLayout);
        vm.Panels.IsGameplayPresentation = false;
        vm.SelectedMainTabIndex = 0;
        vm.Panels.IsInspectorVisible = true;
        vm.Panels.IsPreviewVisible = true;
        vm.Panels.IsSheetMusicVisible = false;
        vm.Inspector.SelectedTabIndex = 0;
        if (side) vm.Panels.SideInspector.ShowAtSideCommand.Execute(null);
        else vm.Panels.SideInspector.ShowAtBottomCommand.Execute(null);
        if (!vm.Panels.SideInspector.IsPinned) vm.Panels.SideInspector.TogglePinCommand.Execute(null);
        cfg.WindowWidth = 1600;
        cfg.WindowHeight = 900;
        var previous = (state.ActiveProject, state.ActiveArrangement, state.TimelineFollowsPlayhead);
        NarrowWidthLayout.SeedSong(state);
        // A fresh saved layout per test: the window writes its dock state back into this object.
        cfg.DockLayout = new DockLayoutState();
        configure?.Invoke(cfg);

        var window = new MainWindow { DataContext = vm };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Background);
            HeadlessSettle.Settle(window);
            selection.SelectedNotes.Add(state.ActiveArrangement!.Levels[0].Notes[2]);
            HeadlessSettle.Settle(window);
            body(window, vm);
        }
        finally
        {
            selection.ClearSelections();
            vm.Panels.IsInspectorVisible = true;
            vm.Panels.SideInspector.ShowAtBottomCommand.Execute(null);
            if (!vm.Panels.SideInspector.IsPinned) vm.Panels.SideInspector.TogglePinCommand.Execute(null);
            (cfg.WindowWidth, cfg.WindowHeight, cfg.InspectorAtSide, cfg.SideInspectorPinned, cfg.SideInspectorWidth, cfg.DockLayout) = saved;
            (state.ActiveProject, state.ActiveArrangement, state.TimelineFollowsPlayhead) = previous;
        }
    }
}
