using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DotCharter.Services.Editing.Selection;
using DotCharter.UI;
using DotCharter.UI.Constants;
using DotCharter.UI.ViewModels.Shell;
using DotCharter.UI.Views;
using DotCharter.UI.Views.Editor;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.Tests.Perf;

/// <summary>
///     View ▸ Inspector at the side on the real shell: the one Inspector moves into the
///     full-height side host and back, measures non-zero in every mode, and the chart is
///     narrower only while the panel is pinned. Unpinned, a selected note slides it in over the
///     chart without taking focus, the chart pans so the note stays clear of it, and Esc slides
///     it out again.
/// </summary>
[Collection("HeadlessUI")]
public sealed class SideInspectorLayoutUiPerfSmokeTests
{
    [Fact]
    public Task BottomPinnedAndUnpinned_LayOutTheInspector_AndOnlyPinnedNarrowsTheChart() =>
        HeadlessSessionFixture.Dispatch(() => WithShell((window, vm, selection) =>
        {
            var outer = NarrowWidthLayout.Named<Grid>(window, "EditorSideSplitGrid");
            var chart = NarrowWidthLayout.Named<Grid>(window, "MainSplitGrid");
            var host = NarrowWidthLayout.Named<Border>(window, "SideInspectorHost");
            var bottom = NarrowWidthLayout.Named<Grid>(window, "InspectorSplitGrid");

            // Bottom (the default): the Inspector is in the bottom split, the chart has the full width.
            var inspector = Inspector(window);
            Assert.True(bottom.IsVisualAncestorOf(inspector), "the Inspector left the bottom dock by default");
            AssertMeasured(inspector, "bottom");
            Assert.False(host.IsVisible);
            Assert.Equal(outer.Bounds.Width, chart.Bounds.Width, 1);
            var bottomHeight = inspector.Bounds.Height;
            NarrowWidthLayout.Capture(window, "side-inspector-1-bottom");

            // Side, pinned: a docked full-height column; the chart narrows and the preview takes the bottom row.
            vm.Panels.SideInspector.ShowAtSideCommand.Execute(null);
            HeadlessSettle.Settle(window);
            inspector = Inspector(window);
            Assert.True(host.IsVisualAncestorOf(inspector), "the Inspector did not move into the side host");
            AssertMeasured(inspector, "side pinned");
            Assert.True(host.IsEffectivelyVisible);
            Assert.True(inspector.Bounds.Height > bottomHeight,
                $"the side Inspector is {inspector.Bounds.Height:0} px tall, the bottom one was {bottomHeight:0}");
            Assert.True(chart.Bounds.Width < outer.Bounds.Width - 300,
                $"a pinned side Inspector left the chart {chart.Bounds.Width:0} of {outer.Bounds.Width:0} px");
            Assert.Equal(3, vm.Panels.PreviewColumnSpan);
            AssertMeasured(NarrowWidthLayout.Named<Button>(host, "SideInspectorPinButton"), "the pin button");
            NarrowWidthLayout.Report($"side pinned: chart {chart.Bounds.Width:0}, inspector {inspector.Bounds.Width:0}x{inspector.Bounds.Height:0}");
            NarrowWidthLayout.Capture(window, "side-inspector-2-pinned");

            // Side, unpinned: hidden, and the chart has the full width again.
            vm.Panels.SideInspector.TogglePinCommand.Execute(null);
            HeadlessSettle.Settle(window);
            // The slide-out hides the host from a dispatcher timer after the slide; headless timers
            // are not reliable, so the case reads the state the timer acts on.
            Assert.False(vm.Panels.SideInspector.IsOverlayOpen, "unpinning left the overlay open");
            Assert.False(vm.Panels.SideInspector.IsDocked);
            Assert.Equal(outer.Bounds.Width, chart.Bounds.Width, 1);

            // Selecting a note slides it in over the chart: the chart stays full width, focus stays put.
            var renderer = NarrowWidthLayout.Named<Control>(window, "MainChartRenderer");
            renderer.Focus();
            var note = PlaceNoteUnderThePanel(vm, renderer);
            selection.SelectedNotes.Add(note);
            HeadlessSettle.Settle(window);
            Assert.True(vm.Panels.SideInspector.IsOverlayOpen, "selecting a note did not open the overlay");
            Assert.True(host.IsEffectivelyVisible);
            inspector = Inspector(window);
            AssertMeasured(inspector, "side unpinned, slid in");
            Assert.Equal(outer.Bounds.Width, chart.Bounds.Width, 1);
            Assert.True(renderer.IsFocused, "opening the overlay took focus from the chart");

            // …and the chart panned so the note is left of the panel.
            var state = vm.ProjectState;
            var noteX = ChartEditorConstants.PlayheadX +
                        (note.Position.GetPositionMs(vm.ChartEditor.Beats) - state.TimelineViewAnchorEffectiveMs) * state.PixelsPerMs;
            var panelLeft = outer.Bounds.Width - host.Bounds.Width - renderer.TranslatePoint(default, outer)!.Value.X;
            Assert.True(noteX < panelLeft, $"the selected note sits at {noteX:0} px, under the panel from {panelLeft:0} px");

            if (host.RenderTransform is TranslateTransform slide)
            {
                slide.Transitions = null;
                slide.X = 0;
            }
            NarrowWidthLayout.Capture(window, "side-inspector-3-unpinned-open");

            // Esc slides it out and keeps the selection.
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Assert.False(vm.Panels.SideInspector.IsOverlayOpen, "Esc did not slide the overlay out");
            Assert.NotEmpty(selection.SelectedNotes);

            // Back at the bottom the Inspector returns to the bottom dock.
            vm.Panels.SideInspector.ShowAtBottomCommand.Execute(null);
            HeadlessSettle.Settle(window);
            Assert.True(bottom.IsVisualAncestorOf(Inspector(window)), "the Inspector did not return to the bottom dock");
            AssertMeasured(Inspector(window), "back at the bottom");
        }), CancellationToken.None);

    private static InspectorView Inspector(Window window) =>
        window.GetVisualDescendants().OfType<InspectorView>().Single();

    private static void AssertMeasured(Control control, string mode) =>
        Assert.True(control.Bounds is { Width: > 1, Height: > 1 }, $"the Inspector measured {control.Bounds} ({mode})");

    // Pans the chart so the third note sits 100 px from the renderer's right edge, under the overlay.
    private static GuitarNote PlaceNoteUnderThePanel(MainWindowViewModel vm, Control renderer)
    {
        var state = vm.ProjectState;
        var note = state.ActiveArrangement!.Levels[0].Notes[2];
        var noteMs = note.Position.GetPositionMs(vm.ChartEditor.Beats);
        state.TimelineFollowsPlayhead = false;
        state.TimelineViewAnchorMs = noteMs - (renderer.Bounds.Width - 100 - ChartEditorConstants.PlayheadX) / state.PixelsPerMs;
        return note;
    }

    private static void WithShell(Action<MainWindow, MainWindowViewModel, ISelectionService> body)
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
        vm.Panels.SideInspector.ShowAtBottomCommand.Execute(null);
        if (!vm.Panels.SideInspector.IsPinned) vm.Panels.SideInspector.TogglePinCommand.Execute(null);
        cfg.WindowWidth = 1600;
        cfg.WindowHeight = 900;
        var previous = (state.ActiveProject, state.ActiveArrangement, state.TimelineFollowsPlayhead);
        NarrowWidthLayout.SeedSong(state);

        var window = new MainWindow { DataContext = vm };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Background);
            HeadlessSettle.Settle(window);
            body(window, vm, selection);
        }
        finally
        {
            selection.ClearSelections();
            vm.Panels.SideInspector.ShowAtBottomCommand.Execute(null);
            if (!vm.Panels.SideInspector.IsPinned) vm.Panels.SideInspector.TogglePinCommand.Execute(null);
            (cfg.WindowWidth, cfg.WindowHeight, cfg.InspectorAtSide, cfg.SideInspectorPinned, cfg.SideInspectorWidth, cfg.DockLayout) = saved;
            (state.ActiveProject, state.ActiveArrangement, state.TimelineFollowsPlayhead) = previous;
        }
    }
}
