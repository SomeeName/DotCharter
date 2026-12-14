using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DotCharter.Presentation.Screens.Editor.InspectorV2;
using DotCharter.Services.Editing.Selection;
using DotCharter.Tests.Perf.InspectorCapture;
using DotCharter.UI.ViewModels.Editor;
using DotCharter.UI.Views.Editor;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.Tests.Perf;

/// <summary>
///     Every Inspector tab scrolls when its content is taller than the panel, in every layout of the
///     bottom and the side dock. For each tab the shown content holds an up-and-down scroller whose content is
///     taller than its view, and a wheel notch over it moves it.
/// </summary>
[Collection("HeadlessUI")]
public sealed class InspectorTabScrollUiPerfSmokeTests
{
    /// <summary>The rail's tabs, by index (InspectorViewModel's tab constants; 5 is Annotations).</summary>
    internal static readonly (int Index, string Name)[] Tabs =
    [
        (InspectorViewModel.SoundTabIndex, "Sound"),
        (InspectorViewModel.ChordShapesTabIndex, "Chord"),
        (InspectorViewModel.SongTabIndex, "Song"),
        (InspectorViewModel.LyricsTabIndex, "Lyrics"),
        (InspectorViewModel.IssuesTabIndex, "Issues"),
        (5, "Annot."),
        (InspectorViewModel.RiffLibraryTabIndex, "Riff"),
        (InspectorViewModel.MixerTabIndex, "Mixer")
    ];

    public static TheoryData<InspectorDock, int> Cases()
    {
        var cases = new TheoryData<InspectorDock, int>();
        foreach (var dock in (InspectorDock[])[InspectorDock.Bottom, InspectorDock.Side])
        {
            foreach (var (index, _) in Tabs) cases.Add(dock, index);
        }
        return cases;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public Task EveryLayout_ScrollsTheTab_WhenItsContentIsTallerThanThePanel(InspectorDock dock, int tab) =>
        WithInspector(dock, (window, view, vm) =>
        {
            var layouts = vm.SoundV2.Layouts;
            var failures = new List<string>();
            foreach (var option in layouts.Options.ToList())
            {
                layouts.Selected = option;
                vm.SelectedTabIndex = tab;
                HeadlessSettle.Settle(window);
                if (Check(window, view) is { } failure) failures.Add($"{option.Key}: {failure}");
                // The Issues list in a lettered layout is the one the wheel could not move: keep a picture of it scrolled.
                if (tab == InspectorViewModel.IssuesTabIndex && option.Key == "B")
                    InspectorPutBackUiPerfSmokeTests.UiDump(window, $"issues-B-{dock.ToString().ToLowerInvariant()}-scrolled");
            }
            Assert.True(failures.Count == 0, $"{dock} dock, tab {Name(tab)}:\n" + string.Join("\n", failures));
        });

    internal static string Name(int tab) => Tabs.First(t => t.Index == tab).Name;

    /// <summary>
    ///     Null when the shown tab has an up-and-down scroller with more content than room and a wheel notch over it
    ///     moves it; else what is wrong.
    /// </summary>
    internal static string? Check(TopLevel window, InspectorView view)
    {
        var panels = NarrowWidthLayout.Named<Panel>(view, "InspectorTabPanels");
        // A paged-away card (ColumnFlowPanel) stays visible but is arranged far off the panel: only what is on it counts.
        var shown = panels.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible && OnPanel(c, panels)).ToList();
        var scrollers = shown.OfType<ScrollViewer>()
            .Where(s => s.TemplatedParent is not TextBox && s.VerticalScrollBarVisibility != ScrollBarVisibility.Disabled
                        && s.Viewport.Height > 1)
            .ToList();
        var overflowing = scrollers.Where(s => s.Extent.Height > s.Viewport.Height + 4).ToList();
        if (overflowing.Count == 0)
        {
            // Nothing to scroll is fine only when everything fits: no text or button runs past the panel's bottom.
            var cut = shown.Where(c => c is TextBlock or Button && c.Bounds.Height > 1
                                       && c.TranslatePoint(new Point(0, c.Bounds.Height), panels) is { } end
                                       && end.Y > panels.Bounds.Height + 2).ToList();
            if (cut.Count == 0) return null;
            var desc = string.Join(", ", scrollers.Select(s => $"{s.Name ?? "?"} {s.Extent.Height:0}/{s.Viewport.Height:0}"));
            return $"{cut.Count} controls run past the bottom ({string.Join(", ", cut.Take(3).Select(c => c.Name ?? c.GetType().Name))}) but no scroller has more content than room (panel {panels.Bounds.Height:0} high; scrollers: {(desc.Length == 0 ? "none" : desc)})";
        }

        // Start at the top: an earlier layout or tab may have left a shared scroller at its end.
        foreach (var s in overflowing) s.Offset = s.Offset.WithY(0);
        if (window is Window top) HeadlessSettle.Settle(top);
        var scroller = overflowing.OrderByDescending(s => s.Extent.Height - s.Viewport.Height).First();
        var before = scroller.Offset.Y;
        var at = scroller.TranslatePoint(new Point(scroller.Bounds.Width / 2, Math.Min(scroller.Bounds.Height / 2, 40)), window)
                 ?? throw new Xunit.Sdk.XunitException("the scroller is not in the window");
        // A sideways-only strip takes the wheel for itself: aim at a spot of the page that is not over one.
        for (var y = 40.0; y < scroller.Bounds.Height && OverSidewaysStrip(window, at); y += 24)
        {
            at = scroller.TranslatePoint(new Point(scroller.Bounds.Width / 2, y), window) ?? at;
        }

        var offsetsBefore = overflowing.Select(s => s.Offset.Y).ToList();
        for (var i = 0; i < 3; i++) window.MouseWheel(at, new Vector(0, -1));
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        if (window is Window w) HeadlessSettle.Settle(w);
        var moved = overflowing.Select((s, i) => Math.Abs(s.Offset.Y - offsetsBefore[i]) > 0.5).Any(m => m);
        return moved
            ? null
            : $"{scroller.Name ?? "?"} overflows ({scroller.Extent.Height:0}/{scroller.Viewport.Height:0}) but the wheel did not move it (offset {before:0}; vis {scroller.IsEffectivelyVisible} hit {scroller.IsHitTestVisible} root {TopLevel.GetTopLevel(scroller)?.GetType().Name}; under the pointer: {Chain(window, at)})";
    }

    private static bool OverSidewaysStrip(TopLevel window, Point at) =>
        (window as IInputElement)?.InputHitTest(at) is Visual hit
        && hit.GetVisualAncestors().OfType<ScrollViewer>()
            .Any(s => s.VerticalScrollBarVisibility == ScrollBarVisibility.Disabled && s.Extent.Width > s.Viewport.Width + 0.5);

    /// <summary>True when the middle of <paramref name="c" /> lies across the panel's width.</summary>
    private static bool OnPanel(Control c, Control panels) =>
        c.TranslatePoint(new Point(c.Bounds.Width / 2, 0), panels) is { } p && p.X >= -2 && p.X <= panels.Bounds.Width + 2;

    private static string Chain(TopLevel window, Point at)
    {
        var hit = (window as IInputElement)?.InputHitTest(at) as Visual;
        var names = new List<string>();
        for (var v = hit; v is not null && names.Count < 14; v = v.GetVisualParent())
            names.Add(v.GetType().Name + (v is Control { Name: { } n } ? "#" + n : ""));
        return $"at {at} in {window.ClientSize}: " + string.Join(" < ", names);
    }

    /// <summary>The real Inspector on <paramref name="dock" /> over the seeded chart (a chord selected), in a short window.</summary>
    internal static Task WithInspector(InspectorDock dock, Action<Window, InspectorView, InspectorViewModel> body) =>
        HeadlessSessionFixture.Dispatch(() =>
        {
            var services = InspectorCaptureFixture.Services;
            var state = services.GetRequiredService<ProjectState>();
            var selection = services.GetRequiredService<ISelectionService>();
            var vm = InspectorCaptureFixture.Inspector;
            var layouts = vm.SoundV2.Layouts;
            var (oldProject, oldArrangement) = (state.ActiveProject, state.ActiveArrangement);
            var restoreLayouts = InspectorCaptureFixture.KeepDockLayouts(layouts);
            var level = InspectorCaptureFixture.Seed(state);
            InspectorCaptureFixture.SeedRiffs(vm, selection, level);
            vm.Lyrics.RawLyrics = InspectorCaptureFixture.RawLyrics;
            HeadlessIssuePass.Refresh(vm);
            InspectorCaptureFixture.Select(selection, level.Chords[0]);
            var view = new InspectorView { DataContext = vm };
            var (width, height) = dock == InspectorDock.Bottom ? (720.0, 300.0) : (420.0, 360.0);
            var window = InspectorCaptureFixture.NewWindow(width, height, view);
            try
            {
                layouts.SetDock(dock);
                window.Show();
                HeadlessSettle.Settle(window);
                body(window, view, vm);
            }
            finally
            {
                window.Close();
                selection.ClearSelections();
                vm.SelectedTabIndex = 0;
                restoreLayouts();
                state.ActiveProject = oldProject;
                state.ActiveArrangement = oldArrangement;
            }
        }, CancellationToken.None);
}
