using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using DotCharter.Presentation.Screens.Editor.InspectorV2;
using DotCharter.Tests.Perf.InspectorCapture;
using DotCharter.UI.ViewModels.Editor;
using DotCharter.UI.Views.Editor;
using DotCharter.UI.Views.Editor.Inspector;
using DotCharter.UI.Views.Editor.InspectorV2;
using DotCharter.UI.Views.Editor.InspectorV3;
using DotCharter.UI.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.Tests.Perf;

/// <summary>
///     #1683: the Inspector builds only the tree of the dock's layout choice. With Classic picked no v3 view exists
///     anywhere in the pane, with a v2 layout picked no Classic tab view exists, every tab's tree lays out with a real
///     size, and switching layouts swaps the trees both ways. The switch time is logged, never asserted.
/// </summary>
[Collection("HeadlessUI")]
public sealed class InspectorLayoutTreeUiPerfSmokeTests(ITestOutputHelper output)
{
    /// <summary>The views only the Classic layout builds.</summary>
    private static readonly Type[] ClassicTypes =
    [
        typeof(SoundInspectorView), typeof(MixerInspectorView), typeof(SongInspectorView), typeof(LyricsInspectorView),
        typeof(IssuesInspectorView), typeof(NotesInspectorView), typeof(PhraseCatalogView)
    ];

    /// <summary>The views only a v2 layout builds.</summary>
    private static readonly Type[] V3Types =
    [
        typeof(InspectorV2Host), typeof(InspectorV3RailView), typeof(InspectorV3MixerView), typeof(InspectorV3SongView),
        typeof(InspectorV3LyricsView), typeof(InspectorV3IssuesView), typeof(InspectorV3AnnotationsView),
        typeof(InspectorV3RiffsView), typeof(InspectorV3ShapesView)
    ];

    [Theory]
    [InlineData(InspectorDock.Bottom)]
    [InlineData(InspectorDock.Side)]
    public async Task OnlyTheChosenLayoutsTree_IsBuilt_AndASwitchSwapsIt(InspectorDock dock) =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var services = InspectorCaptureFixture.Services;
            var state = services.GetRequiredService<ProjectState>();
            var vm = InspectorCaptureFixture.Inspector;
            var layouts = vm.SoundV2.Layouts;
            var (oldProject, oldArrangement) = (state.ActiveProject, state.ActiveArrangement);
            var restoreLayouts = InspectorCaptureFixture.KeepDockLayouts(layouts);
            InspectorCaptureFixture.Seed(state);
            var view = new InspectorView { DataContext = vm };
            var window = InspectorCaptureFixture.NewWindow(600, 600, view);
            try
            {
                layouts.SetDock(dock);
                var classic = layouts.Options.First(o => o.Key == InspectorLayoutKeys.Classic);
                var v2 = layouts.Options.First(o => o.Key == "A");
                layouts.Selected = classic;
                window.Show();
                HeadlessSettle.Settle(window);
                // the prewarm builds every tab's tree; it must build only the chosen layout's.
                _ = view.HiddenSurfaces();
                AssertOnly(view, ClassicTypes, V3Types, "Classic");
                AssertEveryTabMeasures(view, vm, window, "Classic");

                Switch(layouts, v2, window, $"{dock} Classic -> A");
                _ = view.HiddenSurfaces();
                AssertOnly(view, V3Types, ClassicTypes, "A");
                // the v2 host builds only the layout on screen, not all eight.
                Assert.Equal(1, view.GetLogicalDescendants().OfType<InspectorV2Host>().Single().BuiltCount);
                AssertEveryTabMeasures(view, vm, window, "A");

                Switch(layouts, classic, window, $"{dock} A -> Classic");
                _ = view.HiddenSurfaces();
                AssertOnly(view, ClassicTypes, V3Types, "Classic again");
                AssertEveryTabMeasures(view, vm, window, "Classic again");
                // warm: the first round above paid the JIT and the first construction of each view type.
                Switch(layouts, v2, window, $"{dock} Classic -> A, warm");
                Switch(layouts, classic, window, $"{dock} A -> Classic, warm");
            }
            finally
            {
                window.Close();
                vm.SelectedTabIndex = 0;
                restoreLayouts();
                state.ActiveProject = oldProject;
                state.ActiveArrangement = oldArrangement;
            }
        }, CancellationToken.None);

    /// <summary>
    ///     With a v2 layout picked and another tab in front, the prewarm builds the Note tab's host and the one layout
    ///     it will show, so clicking the Note tab builds nothing.
    /// </summary>
    [Fact]
    public async Task ThePrewarm_BuildsTheUsersV2Layout_AndOnlyThatOne() =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var services = InspectorCaptureFixture.Services;
            var state = services.GetRequiredService<ProjectState>();
            var vm = InspectorCaptureFixture.Inspector;
            var layouts = vm.SoundV2.Layouts;
            var (oldProject, oldArrangement) = (state.ActiveProject, state.ActiveArrangement);
            var restoreLayouts = InspectorCaptureFixture.KeepDockLayouts(layouts);
            InspectorCaptureFixture.Seed(state);
            var view = new InspectorView { DataContext = vm };
            var window = InspectorCaptureFixture.NewWindow(600, 600, view);
            try
            {
                layouts.SetDock(InspectorDock.Bottom);
                layouts.Selected = layouts.Options.First(o => o.Key == "C");
                vm.SelectedTabIndex = 1;
                window.Show();
                HeadlessSettle.Settle(window);
                var slot = view.LayoutSlots.Single(s => s.Name == "SoundSlot");

                var clock = Stopwatch.StartNew();
                _ = view.HiddenSurfaces();
                output.WriteLine($"prewarm of the Note tab's v2 tree: {clock.Elapsed.TotalMilliseconds:0.0} ms (logged only)");
                var host = Assert.IsType<InspectorV2Host>(slot.Child);
                Assert.Equal(1, host.BuiltCount);
                Assert.NotNull(host.ViewOf(host.Shown));

                clock.Restart();
                vm.SelectedTabIndex = 0;
                window.UpdateLayout();
                output.WriteLine($"Note tab first show after the prewarm: {clock.Elapsed.TotalMilliseconds:0.0} ms (logged only)");
                Assert.Same(host, slot.Child);
                Assert.Equal(1, host.BuiltCount);
                Assert.True(host.ViewOf(host.Shown)!.Bounds is { Width: > 0, Height: > 0 });
            }
            finally
            {
                window.Close();
                vm.SelectedTabIndex = 0;
                restoreLayouts();
                state.ActiveProject = oldProject;
                state.ActiveArrangement = oldArrangement;
            }
        }, CancellationToken.None);

    private void Switch(InspectorLayoutChoice layouts, InspectorLayoutItem to, Window window, string what)
    {
        var builds = new List<string>();
        var previous = SurfaceShowTiming.DetailSink;
        SurfaceShowTiming.DetailSink = (name, ms) => builds.Add($"{name} {ms:0.0}");
        try
        {
            var clock = Stopwatch.StartNew();
            layouts.Selected = to;
            var picked = clock.Elapsed.TotalMilliseconds;
            window.UpdateLayout();
            output.WriteLine($"layout switch {what}: {clock.Elapsed.TotalMilliseconds:0.0} ms (budget 150 ms, logged only; the pick itself {picked:0.0} ms); {string.Join(", ", builds)}");
        }
        finally
        {
            SurfaceShowTiming.DetailSink = previous;
        }
    }

    private static void AssertOnly(InspectorView view, Type[] built, Type[] absent, string layout)
    {
        var realized = view.GetLogicalDescendants().Select(c => c.GetType()).ToHashSet();
        foreach (var type in built) Assert.True(realized.Contains(type), $"{layout}: {type.Name} was not built");
        foreach (var type in absent) Assert.False(realized.Contains(type), $"{layout}: {type.Name} of the other layout was built");
    }

    /// <summary>Every tab that holds a layout slot shows the slot's tree with a real size.</summary>
    private static void AssertEveryTabMeasures(InspectorView view, InspectorViewModel vm, Window window, string layout)
    {
        var measured = 0;
        for (var index = 0; index < 8; index++)
        {
            vm.SelectedTabIndex = index;
            HeadlessSettle.Settle(window);
            var panel = view.FindControl<Grid>("InspectorTabPanels")!.Children.Single(c => c.IsVisible);
            if (panel is not Panel tab || tab.Children.OfType<InspectorLayoutSlot>().SingleOrDefault() is not { } slot) continue;
            var tree = Assert.IsAssignableFrom<Control>(slot.Child);
            Assert.True(tree.Bounds.Width > 0 && tree.Bounds.Height > 0, $"{layout}, tab {index}: {tree.GetType().Name} measured {tree.Bounds}");
            measured++;
        }
        Assert.Equal(7, measured);
        vm.SelectedTabIndex = 0;
        HeadlessSettle.Settle(window);
    }
}
