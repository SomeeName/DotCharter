using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Dock.Avalonia.Controls;
using DotCharter.UI.ViewModels.Shell;
using DotCharter.UI.Views.Editor;
using static DotCharter.Tests.Perf.InspectorDockOperationsUiPerfSmokeTests;

namespace DotCharter.Tests.Perf;

/// <summary>
///     The Inspector docked at the right side. Its content fits the dock (nothing paints past the
///     window's edge), the splitter makes it wider and narrower within its limits and the width is
///     kept, and its title row has ONE pin: the side Inspector's own, which docks it. Dock's
///     auto-hide pin left the pane clipped and without a splitter, so it is not offered there.
///     Width-shaped, so the release runs this class in de-DE and ja-JP too.
/// </summary>
[Collection("HeadlessUI")]
public sealed class SideInspectorDockFitUiPerfSmokeTests
{
    [Fact]
    public Task AtItsDefaultWidth_NothingPaintsPastTheDock() =>
        HeadlessSessionFixture.Dispatch(() => WithShell((window, vm) =>
        {
            vm.AppConfig.SideInspectorWidth = null;
            vm.Panels.SideInspector.ShowAtBottomCommand.Execute(null);
            vm.Panels.SideInspector.ShowAtSideCommand.Execute(null);
            HeadlessSettle.Settle(window);
            Assert.True(vm.Panels.SideInspector.IsDocked, "the side Inspector is not docked");
            AssertFits(window, "default width");
            NarrowWidthLayout.Capture(window, "side-inspector-default");
        }, side: true), CancellationToken.None);

    [Fact]
    public Task TheSplitter_MakesItWiderAndNarrower_WithinItsLimits_AndKeepsTheWidth() =>
        HeadlessSessionFixture.Dispatch(() => WithShell((window, vm) =>
        {
            var start = HostWidth(window);
            Drag(window, -120);
            var wider = HostWidth(window);
            Assert.True(wider > start + 100, $"dragging the splitter 120 px left took the dock from {start:0} to {wider:0} px");
            Assert.Equal(Math.Round(wider), vm.AppConfig.SideInspectorWidth ?? 0, 1.0);
            AssertFits(window, "widened");

            Drag(window, 80);
            var narrower = HostWidth(window);
            Assert.True(narrower < wider - 60, $"dragging the splitter 80 px right took the dock from {wider:0} to {narrower:0} px");
            Assert.Equal(Math.Round(narrower), vm.AppConfig.SideInspectorWidth ?? 0, 1.0);

            Drag(window, 2000);
            Assert.True(HostWidth(window) >= SideInspectorViewModel.MinWidthPx - 1,
                $"the dock went under its {SideInspectorViewModel.MinWidthPx} px floor: {HostWidth(window):0} px");
            AssertFits(window, "narrowest");

            Drag(window, -4000);
            var chart = window.FindControl<Grid>("EditorSideSplitGrid")!.ColumnDefinitions[0].ActualWidth;
            Assert.True(chart >= 399, $"the chart kept only {chart:0} px beside the widest dock");
            AssertFits(window, "widest");
        }, side: true), CancellationToken.None);

    [Fact]
    public Task ItsTitleRow_HasOnePin_AndPinningThenResizingKeepsItFitting() =>
        HeadlessSessionFixture.Dispatch(() => WithShell((window, vm) =>
        {
            var host = window.FindControl<Border>("SideInspectorHost")!;
            var pins = Pins(host);
            Assert.True(pins.Count == 1 && pins[0].Name == "SideInspectorPinButton",
                $"the side title row shows {pins.Count} pin buttons: {string.Join(", ", pins.Select(p => p.Name))}");

            Click(window, pins[0]);
            Assert.False(vm.Panels.SideInspector.IsPinned, "the pin did not unpin the side Inspector");
            // Unpinned, the panel slides out of reach of a click; its pin is the same button.
            pins[0].Command!.Execute(null);
            HeadlessSettle.Settle(window);
            Assert.True(vm.Panels.SideInspector.IsPinned && vm.Panels.SideInspector.IsDocked, "the pin did not dock the side Inspector");
            Drag(window, -100);
            Drag(window, 40);
            AssertShown(window, "pinned and resized");
            AssertFits(window, "pinned and resized");

            vm.Panels.SideInspector.ShowAtBottomCommand.Execute(null);
            HeadlessSettle.Settle(window);
            Assert.Contains(Pins(window.FindControl<Control>("BottomDock")!), p => p.Name == "PART_PinButton");
        }, side: true), CancellationToken.None);

    /// <summary>A saved layout with the Inspector auto-hidden comes back docked when it opens at the side.</summary>
    [Fact]
    public Task AnAutoHiddenInspector_MovedToTheSide_IsDockedAndFits() =>
        HeadlessSessionFixture.Dispatch(() => WithShell((window, vm) =>
        {
            var dock = Controller(window);
            dock.PinPane("Inspector");
            HeadlessSettle.Settle(window);
            Assert.True(dock.IsPanePinned("Inspector"), "the bottom Inspector did not auto-hide");
            vm.Panels.SideInspector.ShowAtSideCommand.Execute(null);
            HeadlessSettle.Settle(window);
            Assert.False(dock.IsPanePinned("Inspector"), "the side Inspector is still auto-hidden");
            AssertShown(window, "auto-hidden, then moved to the side");
            AssertFits(window, "auto-hidden, then moved to the side");
        }), CancellationToken.None);

    private static List<Button> Pins(Control root) =>
    [
        .. root.GetVisualDescendants().OfType<Button>()
            .Where(b => b.Name is "SideInspectorPinButton" or "PART_PinButton" && b.IsEffectivelyVisible && b.Bounds.Width > 1)
    ];

    private static double HostWidth(Window window) => window.FindControl<Border>("SideInspectorHost")!.Bounds.Width;

    private static void Drag(Window window, double dx)
    {
        var splitter = window.FindControl<GridSplitter>("SideInspectorSplitter")!;
        Assert.True(splitter.IsEffectivelyVisible, "the side splitter is not shown");
        var at = splitter.TranslatePoint(new Point(splitter.Bounds.Width / 2, splitter.Bounds.Height / 2), window)!.Value;
        window.MouseDown(at, MouseButton.Left);
        for (var i = 1; i <= 4; i++) window.MouseMove(at + new Vector(dx * i / 4, 0));
        window.MouseUp(at + new Vector(dx, 0), MouseButton.Left);
        HeadlessSettle.Settle(window);
    }

    /// <summary>
    ///     No shown control's visible part reaches past the side dock. A control inside an ancestor
    ///     that clips (a scroll viewer, a trimmed row) counts only up to that ancestor's edge.
    /// </summary>
    private static void AssertFits(Window window, string when)
    {
        var host = window.FindControl<Border>("SideInspectorHost")!;
        var dock = host.GetVisualDescendants().OfType<DockControl>().First();
        Assert.Single(dock.GetVisualDescendants().OfType<InspectorView>());
        var edge = new Rect(dock.Bounds.Size);
        var outside = new List<string>();
        foreach (var control in dock.GetVisualDescendants().OfType<Control>())
        {
            if (!control.IsEffectivelyVisible || control.Bounds.Width < 1 || control.Bounds.Height < 1) continue;
            if (control.TransformToVisual(dock) is not { } toDock) continue;
            var seen = new Rect(control.Bounds.Size).TransformToAABB(toDock);
            for (var up = control.GetVisualParent(); up != null && !ReferenceEquals(up, dock); up = up.GetVisualParent())
            {
                if (!up.ClipToBounds || up.TransformToVisual(dock) is not { } m) continue;
                seen = seen.Intersect(new Rect(up.Bounds.Size).TransformToAABB(m));
            }
            if (seen.Width < 1 || seen.Height < 1) continue;
            if (seen.Right > edge.Right + 1 || seen.X < edge.X - 1)
                outside.Add($"{control.GetType().Name}{(string.IsNullOrEmpty(control.Name) ? "" : "#" + control.Name)} {seen.X:0}..{seen.Right:0}");
        }
        Assert.True(outside.Count == 0,
            $"in a {edge.Width:0} px side dock ({when}) these paint past its edge: {string.Join("; ", outside.Take(12))}");
    }
}
