using Avalonia.Controls;
using Avalonia.VisualTree;
using DotCharter.Tests.Perf.InspectorCapture;
using DotCharter.UI.ViewModels.Shell;
using DotCharter.UI.Views;
using DotCharter.UI.Views.Editor;

namespace DotCharter.Tests.Perf;

/// <summary>
///     On the real shell: float the Inspector into its own window, put it back (the "Dock it back here"
///     card, the float window's own Dock command, or the controller), then turn View ▸ Inspector off and on.
///     After each step the Inspector is attached, visible and measured non-zero, at the bottom and at the side.
/// </summary>
[Collection("HeadlessUI")]
public sealed class InspectorPutBackUiPerfSmokeTests
{
    /// <summary>
    ///     How the Inspector leaves the dock: "split" is how a restored layout floats (SplitToWindow), "tab" is the
    ///     pane's float button (FloatDockable on the tool), "chrome" is a drag of the pane's title row out of the dock
    ///     (Dock's drag hands FloatDockable the whole tool dock, not the tool), and "chrome-split" is the same drag
    ///     dropped through Dock's window operation (SplitToWindow with the tool dock). The two "chrome" ways left the
    ///     dock empty after the put-back.
    /// </summary>
    internal static readonly string[] FloatWays = ["split", "tab", "chrome", "chrome-split"];

    public static TheoryData<bool, string, string> Cases()
    {
        var cases = new TheoryData<bool, string, string>();
        foreach (var side in (bool[])[false, true])
        {
            foreach (var floatHow in FloatWays)
            {
                foreach (var how in (string[])["controller", "menu-dock"]) cases.Add(side, floatHow, how);
                if (!side) cases.Add(side, floatHow, "home-card");
            }
        }
        return cases;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public Task FloatedPutBack_ThenTheViewToggleOffAndOn_ShowsTheInspector(bool side, string floatHow, string how) =>
        HeadlessSessionFixture.Dispatch(() => InspectorDockOperationsUiPerfSmokeTests.WithShell((window, vm) =>
        {
            // The owner's layout: a v2 layout ("A") on the dock, the rail in place of the tab row.
            var layouts = vm.Inspector.SoundV2.Layouts;
            var restoreLayouts = InspectorCaptureFixture.KeepDockLayouts(layouts);
            try
            {
                layouts.Selected = layouts.Options.First(o => o.Key == "A");
                HeadlessSettle.Settle(window);
                AssertShown(window, "before floating");
                FloatPutBackAndToggle(window, vm, side, floatHow, how);
            }
            finally
            {
                restoreLayouts();
            }
        }, side: side), CancellationToken.None);

    private static void FloatPutBackAndToggle(MainWindow window, MainWindowViewModel vm, bool side, string floatHow, string how)
    {
        var dock = InspectorDockOperationsUiPerfSmokeTests.Controller(window);
        // The pane's float button runs Dock's FloatDockable; a restored layout floats through SplitToWindow.
        var pane = dock.FindPane("Inspector")!;
        switch (floatHow)
        {
            case "tab":
                dock.Factory!.FloatDockable(pane, null);
                break;
            case "chrome":
                dock.Factory!.FloatDockable(pane.Owner!, null);
                break;
            case "chrome-split":
                dock.Factory!.SplitToWindow((Dock.Model.Core.IDock)pane.Owner!.Owner!, pane.Owner!, 100, 100, 600, 420);
                break;
            default:
                dock.FloatPane("Inspector", 100, 100, 600, 420);
                break;
        }
        HeadlessSettle.Settle(window);
        Assert.True(vm.Panels.IsInspectorFloating, "floating did not reach the shell");

        switch (how)
        {
            case "controller":
                Assert.True(dock.DockPaneHome("Inspector"));
                break;
            case "menu-dock":
                // The floated pane's own title-row menu: Dock's "Dock" runs PinDockable, which takes it home.
                dock.Factory!.PinDockable(dock.FindPane("Inspector")!);
                break;
            default:
                InspectorDockOperationsUiPerfSmokeTests.Click(window,
                    NarrowWidthLayout.Named<Button>(window, "DockInspectorHomeButton"));
                break;
        }
        HeadlessSettle.Settle(window);
        Assert.True(vm.Panels.IsInspectorVisible, $"put back ({how}) but View ▸ Inspector turned off");
        Assert.False(vm.Panels.IsInspectorFloating, $"put back ({how}) but the shell still thinks it floats");
        Assert.DoesNotContain(window.OwnedWindows, w => w.IsVisible);
        AssertShown(window, "put back");
        NarrowWidthLayout.Capture(window, side ? "inspector-put-back-side" : "inspector-put-back-bottom");
        UiDump(window, $"put-back-{floatHow}-{how}-{(side ? "side" : "bottom")}");

        vm.Panels.IsInspectorVisible = false;
        HeadlessSettle.Settle(window);
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<InspectorView>(), v => v.IsEffectivelyVisible);
        vm.Panels.IsInspectorVisible = true;
        HeadlessSettle.Settle(window);
        AssertShown(window, "put back, then View ▸ Inspector off and on");
        UiDump(window, $"put-back-toggled-{floatHow}-{how}-{(side ? "side" : "bottom")}");
    }

    /// <summary>One Inspector in the window, attached, visible and measured: its rail, the shown layout of the
    ///     Sound tab with readable text in it, and as big as the dock it sits in.</summary>
    private static void AssertShown(MainWindow window, string when)
    {
        var view = Assert.Single(window.GetVisualDescendants().OfType<InspectorView>());
        Assert.True(view.IsEffectivelyVisible && view.IsAttachedToVisualTree(), $"the Inspector is hidden or detached ({when})");
        Assert.True(view.Bounds is { Width: > 1, Height: > 1 }, $"the Inspector measured {view.Bounds} ({when})");
        var rail = NarrowWidthLayout.Named<Control>(view, "InspectorV3Rail");
        Assert.True(rail.IsEffectivelyVisible && rail.Bounds is { Width: > 1, Height: > 1 }, $"the rail measured {rail.Bounds} ({when})");
        var host = NarrowWidthLayout.Named<Control>(view, "SoundV2Host");
        var shown = host.GetVisualChildren().OfType<Control>().FirstOrDefault(c => c.IsVisible);
        Assert.True(host.IsEffectivelyVisible && shown is { Bounds: { Width: > 1, Height: > 1 } },
            $"the Sound tab's layout measured {shown?.Bounds} ({when})");
        Assert.True(shown!.GetVisualDescendants().OfType<TextBlock>()
                .Any(t => t.IsEffectivelyVisible && t.Bounds.Width > 1 && !string.IsNullOrWhiteSpace(t.Text)),
            $"the Sound tab shows no text ({when})");
        var dock = view.FindAncestorOfType<Dock.Avalonia.Controls.DockControl>()
                   ?? throw new Xunit.Sdk.XunitException($"the Inspector is not in a dock ({when})");
        Assert.True(view.Bounds.Width >= dock.Bounds.Width - 8 && view.Bounds.Height >= dock.Bounds.Height - 40,
            $"the Inspector is {view.Bounds.Width:0}x{view.Bounds.Height:0} in a {dock.Bounds.Width:0}x{dock.Bounds.Height:0} dock ({when})");
    }

    /// <summary>With DOTCHARTER_UI_SWEEP_DUMP=1, writes the window to %TEMP%\dc-1614\.</summary>
    internal static void UiDump(Window window, string name)
    {
        if (Environment.GetEnvironmentVariable("DOTCHARTER_UI_SWEEP_DUMP") != "1") return;
        var dir = Path.Combine(Path.GetTempPath(), "dc-1614");
        Directory.CreateDirectory(dir);
        using var frame = Avalonia.Headless.HeadlessWindowExtensions.CaptureRenderedFrame(window);
        frame?.Save(Path.Combine(dir, name + ".png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
    }
}
