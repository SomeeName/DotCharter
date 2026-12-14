using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DotCharter.Presentation.Screens.Editor.InspectorV2;
using DotCharter.UI.Controls;
using DotCharter.UI.ViewModels.Editor;

namespace DotCharter.Tests.Perf;

/// <summary>
///     A wheel over a scroll area nested inside another (the Lyrics tab's multi-line raw text box) moves only
///     the inner area while it can still move; the outer page stays put.
/// </summary>
[Collection("HeadlessUI")]
public sealed class NestedScrollWheelUiPerfSmokeTests
{
    public static TheoryData<InspectorDock> Docks() => [InspectorDock.Bottom, InspectorDock.Side];

    [Theory]
    [MemberData(nameof(Docks))]
    public Task WheelInsideTheLyricsRawBox_ScrollsOnlyTheBox_InEveryLayout(InspectorDock dock) =>
        InspectorTabScrollUiPerfSmokeTests.WithInspector(dock, (window, _, vm) =>
        {
            var layouts = vm.SoundV2.Layouts;
            var failures = new List<string>();
            vm.Lyrics.RawLyrics = string.Join('\n', Enumerable.Range(1, 60).Select(i => $"Line number {i} of the long song"));
            var checkedBoxes = 0;
            foreach (var option in layouts.Options.ToList())
            {
                layouts.Selected = option;
                vm.SelectedTabIndex = InspectorViewModel.LyricsTabIndex;
                Perf.HeadlessSettle.Settle(window);
                foreach (var box in window.GetVisualDescendants().OfType<TextBox>()
                             .Where(t => t.Name is "LyricsRawBox" or "V3LyricsRawText" && t.IsEffectivelyVisible))
                {
                    var inner = box.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault(s => s.TemplatedParent == box);
                    if (inner is null || inner.Extent.Height <= inner.Viewport.Height + 4)
                    {
                        failures.Add($"{option.Key}/{box.Name}: no overflow ({inner?.Extent.Height}/{inner?.Viewport.Height}, box {box.Bounds.Height})");
                        continue;
                    }
                    checkedBoxes++;
                    var outers = box.GetVisualAncestors().OfType<ScrollViewer>().Where(s => s.Extent.Height > s.Viewport.Height + 4).ToList();
                    // A paged flow parks the cards that do not fit far off to the side: turn to the one holding the box.
                    if (box.GetVisualAncestors().OfType<ColumnFlowCard>().FirstOrDefault() is { } card
                        && card.GetVisualAncestors().OfType<ColumnFlowPanel>().FirstOrDefault() is { } flow)
                    {
                        flow.ShowPage(card);
                    }
                    box.BringIntoView();
                    Perf.HeadlessSettle.Settle(window);
                    inner.Offset = inner.Offset.WithY(0);
                    var before = outers.Select(s => s.Offset.Y).ToList();
                    var at = box.TranslatePoint(new Point(box.Bounds.Width / 2, Math.Min(box.Bounds.Height / 2, 30)), window)
                             ?? throw new Xunit.Sdk.XunitException("the box is not in the window");
                    box.Focus();
                    for (var i = 0; i < 3; i++)
                    {
                        window.MouseWheel(at, new Vector(0, -1));
                    }

                    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                    var moved = outers.Where((s, i) => Math.Abs(s.Offset.Y - before[i]) > 0.5).Select(s => s.Name ?? s.GetType().Name).ToList();
                    if (moved.Count > 0) failures.Add($"{option.Key}/{box.Name}: the wheel also moved {string.Join(", ", moved)}");
                    if (inner.Offset.Y <= 0.5) failures.Add($"{option.Key}/{box.Name}: the box itself did not scroll; hit " + string.Join(" < ", Chain(window, at)) + $"; at {at} win {window.ClientSize} box {box.Bounds}; extent {inner.Extent.Height} viewport {inner.Viewport.Height} outers {outers.Count}");
                    // Past the box's end: the rest of the flick must not carry over to the page.
                    inner.Offset = inner.Offset.WithY(inner.Extent.Height - inner.Viewport.Height);
                    before = outers.Select(s => s.Offset.Y).ToList();
                    for (var i = 0; i < 3; i++)
                    {
                        window.MouseWheel(at, new Vector(0, -1));
                    }

                    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                    moved = outers.Where((s, i) => Math.Abs(s.Offset.Y - before[i]) > 0.5).Select(s => s.Name ?? s.GetType().Name).ToList();
                    if (moved.Count > 0) failures.Add($"{option.Key}/{box.Name}: the wheel past the box's end moved {string.Join(", ", moved)}");
                }
            }
            Assert.True(checkedBoxes > 0, "no overflowing raw text box was found on the Lyrics tab: " + string.Join("; ", failures) + " boxes=" + string.Join(",", window.GetVisualDescendants().OfType<TextBox>().Select(t => t.Name + ":" + t.IsEffectivelyVisible)));
            Assert.True(failures.Count == 0, $"{dock} dock:\n" + string.Join("\n", failures));
        });

    private static IEnumerable<string> Chain(Window window, Point at)
    {
        for (var v = window.InputHitTest(at) as Visual; v is not null; v = v.GetVisualParent())
            yield return v.GetType().Name + (v is Control { Name: { } n } ? "#" + n : "");
    }

    /// <summary>
    ///     Every tab, every layout: each scroll area that sits inside another and can move gets a wheel notch at its
    ///     centre, and no outer area may move with it. A new nested scroller that ignores the shared rule fails here.
    /// </summary>
    [Theory]
    [MemberData(nameof(Docks))]
    public Task EveryNestedScroller_OnEveryInspectorPage_MovesAlone(InspectorDock dock) =>
        InspectorTabScrollUiPerfSmokeTests.WithInspector(dock, (window, _, vm) =>
        {
            var layouts = vm.SoundV2.Layouts;
            var failures = new List<string>();
            var probed = new List<string>();
            vm.Lyrics.RawLyrics = string.Join('\n', Enumerable.Range(1, 60).Select(i => $"Line number {i} of the long song"));
            foreach (var option in layouts.Options.ToList())
            {
                layouts.Selected = option;
                foreach (var (tab, name) in InspectorTabScrollUiPerfSmokeTests.Tabs)
                {
                    vm.SelectedTabIndex = tab;
                    Perf.HeadlessSettle.Settle(window);
                    var nested = window.GetVisualDescendants().OfType<ScrollViewer>()
                        .Where(s => s.IsEffectivelyVisible && s.Viewport.Height > 20 && s.Extent.Height > s.Viewport.Height + 4
                                    && s.GetVisualAncestors().OfType<ScrollViewer>().Any(o => o.Extent.Height > o.Viewport.Height + 4))
                        .ToList();
                    foreach (var scroller in nested)
                    {
                        var outers = scroller.GetVisualAncestors().OfType<ScrollViewer>().ToList();
                        if (scroller.TranslatePoint(new Point(scroller.Bounds.Width / 2, scroller.Bounds.Height / 2), window) is not { } at
                            || at.X < 0 || at.Y < 0 || at.X > window.ClientSize.Width || at.Y > window.ClientSize.Height
                            || window.InputHitTest(at) is not Visual hit || !hit.GetVisualAncestors().Contains(scroller))
                        {
                            continue;
                        }

                        probed.Add($"{option.Key}/{name}/{scroller.Name ?? scroller.GetType().Name}");
                        scroller.Offset = scroller.Offset.WithY(scroller.Extent.Height - scroller.Viewport.Height);  // at its end: the rest must not chain
                        var before = outers.Select(o => o.Offset.Y).ToList();
                        window.MouseWheel(at, new Vector(0, -1));
                        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                        var moved = outers.Where((o, i) => Math.Abs(o.Offset.Y - before[i]) > 0.5).Select(o => o.Name ?? o.GetType().Name).ToList();
                        if (moved.Count > 0) failures.Add($"{option.Key}/{name}: wheel inside {scroller.Name ?? scroller.GetType().Name} also moved {string.Join(", ", moved)}");
                    }
                }
            }

            Assert.True(probed.Count > 0, "no nested scroll area overflowed on any Inspector page");
            Assert.True(failures.Count == 0, $"{dock} dock:\n" + string.Join("\n", failures));
        });
}
