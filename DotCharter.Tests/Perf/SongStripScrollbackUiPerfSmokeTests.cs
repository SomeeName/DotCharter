using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DotCharter.UI;
using DotCharter.UI.ViewModels.Shell;
using DotCharter.UI.Views;
using DotCharter.Presentation.Screens.Editor.InspectorV2;
using DotCharter.Tests.Perf.InspectorCapture;
using DotCharter.UI.ViewModels.Editor;
using DotCharter.UI.Views.Editor;
using DotCharter.UI.Views.Editor.InspectorV3;
using DotCharter.UI.Views.Shell;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.Tests.Perf;

/// <summary>
///     The Song page's strip stays where the user scrolled it while the app goes on working (the lists are read
///     again, the playhead moves, layout runs), in a normal and a narrow pane. Only a move to another place brings that
///     place's block back into view.
/// </summary>
[Collection("HeadlessUI")]
public sealed class SongStripScrollbackUiPerfSmokeTests
{
    [Theory]
    [InlineData(460)]
    [InlineData(300)]
    public async Task TheStrip_StaysWhereTheUserPutIt_WhileTheListsAreReadAgain(double width) =>
        await InSongPage(width, (vm, places, strip, window, state) =>
        {
            var end = strip.Extent.Width - strip.Viewport.Width;
            strip.Offset = new Vector(end, 0);
            HeadlessSettle.Settle(window);

            // What the app does while the user looks at the far end: the phrase list is read again (an edit, a
            // propagate, the Refresh button), the Song lists follow every undo step, the playhead moves.
            vm.Phrases.Refresh();
            HeadlessSettle.Settle(window);
            vm.SongOverview.Refresh();
            for (var i = 0; i < 10; i++)
            {
                state.CurrentTimeMs = 1000 + (i * 250);
                HeadlessSettle.Settle(window);
            }

            Assert.Equal(end, strip.Offset.X, 0.5);
        });

    [Theory]
    [InlineData(460)]
    [InlineData(300)]
    public async Task DraggingTheScrollbarThumb_LeavesTheStripWhereTheDragEnded(double width) =>
        await InSongPage(width, (_, _, strip, window, _) => DragThumb(window, strip));

    /// <summary>
    ///     The strip's scroll-back log is hooked up: a jump back to the start that no wheel made writes one Input line
    ///     naming the code that set it (#1821).
    /// </summary>
    [Fact]
    public async Task AJumpBackToTheStart_IsLogged_WithWhatSetIt() =>
        await InSongPage(460, (_, _, strip, _, _) =>
        {
            // The app's startup points the log at the app log; the test catches the lines itself.
            var sink = StripScrollBackLog.Sink;
            Assert.NotNull(sink);
            var lines = new List<string>();
            StripScrollBackLog.Sink = lines.Add;
            try
            {
                strip.Offset = new Vector(strip.Extent.Width - strip.Viewport.Width, 0);
                strip.Offset = default;
            }
            finally
            {
                StripScrollBackLog.Sink = sink;
            }

            var line = Assert.Single(lines);
            Assert.Contains("thumb held False", line);
            Assert.Contains(nameof(AJumpBackToTheStart_IsLogged_WithWhatSetIt), line);
        });

    /// <summary>The thumb drag in the real shell, at the interface scales a 1080 to 1440 px tall screen gets.</summary>
    [Theory]
    [InlineData(1.0)]
    [InlineData(1.25)]
    [InlineData(1.3)]
    public async Task InTheRealShell_DraggingTheScrollbarThumb_LeavesTheStripWhereTheDragEnded(double uiScale) =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var services = App.Services!;
            var vm = services.GetRequiredService<MainWindowViewModel>();
            var state = services.GetRequiredService<ProjectState>();
            var layouts = vm.Inspector.SoundV2.Layouts;
            var restoreLayouts = InspectorCaptureFixture.KeepDockLayouts(layouts);
            var (oldProject, oldArrangement) = (state.ActiveProject, state.ActiveArrangement);
            vm.Panels.IsGameplayPresentation = false;
            vm.SelectedMainTabIndex = 0;
            vm.Panels.IsInspectorVisible = true;
            InspectorCaptureFixture.Seed(state);
            var window = new MainWindow { DataContext = vm };
            window.Show();
            try
            {
                window.GetVisualDescendants().OfType<LayoutTransformControl>().First(c => c.Name == WindowUiScale.ScalerName)
                    .LayoutTransform = WindowUiScale.TransformFor(uiScale);
                layouts.SetDock(InspectorDock.Side);
                layouts.Selected = layouts.Options.First(o => o.Key == "A");
                vm.Inspector.SelectedTabIndex = 2;
                HeadlessSettle.Settle(window);
                var song = window.GetVisualDescendants().OfType<InspectorV3SongView>().Single(v => v.IsEffectivelyVisible);
                var strip = song.GetVisualDescendants().OfType<ScrollViewer>().Single(s => s.Name == "V3SongStrip");
                Assert.True(strip.Extent.Width - strip.Viewport.Width > 10, "the strip has nothing to scroll");
                DragThumb(window, strip);
            }
            finally
            {
                vm.Inspector.SelectedTabIndex = 0;
                restoreLayouts();
                state.ActiveProject = oldProject;
                state.ActiveArrangement = oldArrangement;
            }
        }, CancellationToken.None);

    /// <summary>
    ///     A real mouse drag: Windows sends a move for every pixel or two the hand travels, and a hand also wobbles up
    ///     and down. Each of those small moves must carry the strip the way the hand goes, at the interface scales a
    ///     1080 to 1440 px tall screen gets (#1821: the strip ran left on its own while the thumb was held).
    /// </summary>
    [Theory]
    [InlineData(1.0)]
    [InlineData(1.3)]
    public async Task DraggingTheThumbInSmallSteps_MovesTheStripTheWayTheHandGoes(double uiScale) =>
        await InSongPage(460, (_, _, strip, window, _) =>
        {
            // The app scales its whole interface with one transform around the window's content; do the same here.
            var content = (Control)window.Content!;
            window.Content = null;
            window.Content = new LayoutTransformControl { Child = content, LayoutTransform = WindowUiScale.TransformFor(uiScale) };
            var middle = (strip.Extent.Width - strip.Viewport.Width) / 2;
            strip.Offset = new Vector(middle, 0);
            HeadlessSettle.Settle(window);
            var thumb = strip.GetVisualDescendants().OfType<Thumb>().First(t => t.IsEffectivelyVisible && t.Bounds.Width > 0);
            var origin = thumb.TranslatePoint(new Point(thumb.Bounds.Width / 2, thumb.Bounds.Height / 2), window)!.Value;
            window.MouseMove(origin);
            window.MouseDown(origin, MouseButton.Left);
            HeadlessSettle.Settle(window);
            var start = strip.Offset.X;

            // The hand only wobbles up and down: the strip must not move at all.
            for (var step = 1; step <= 10; step++)
            {
                window.MouseMove(new Point(origin.X, origin.Y + (step % 2)));
                HeadlessSettle.Settle(window);
            }
            Assert.Equal(start, strip.Offset.X, 1.0);

            // One pixel at a time to the right: the strip goes right every time.
            var last = strip.Offset.X;
            for (var step = 1; step <= 20; step++)
            {
                window.MouseMove(new Point(origin.X + step, origin.Y));
                HeadlessSettle.Settle(window);
                Assert.True(strip.Offset.X > last, $"the strip went from {last} to {strip.Offset.X} on a 1 px move right (step {step})");
                last = strip.Offset.X;
            }
            window.MouseUp(new Point(origin.X + 20, origin.Y), MouseButton.Left);
            HeadlessSettle.Settle(window);
            Assert.Equal(last, strip.Offset.X, 0.5);
        });

    /// <summary>Presses the strip's scrollbar thumb, drags it to the right (drifting down like a hand does), lets go.</summary>
    private static void DragThumb(Window window, ScrollViewer strip)
    {
        var thumb = strip.GetVisualDescendants().OfType<Thumb>().First(t => t.IsEffectivelyVisible && t.Bounds.Width > 0);
        var origin = thumb.TranslatePoint(new Point(thumb.Bounds.Width / 2, thumb.Bounds.Height / 2), window)!.Value;
        window.MouseMove(new Point(origin.X - 30, origin.Y + 40));
        HeadlessSettle.Settle(window);
        window.MouseMove(origin);
        HeadlessSettle.Settle(window);
        window.MouseDown(origin, MouseButton.Left);
        HeadlessSettle.Settle(window);
        double last = 0;
        for (var step = 1; step <= 6; step++)
        {
            window.MouseMove(new Point(origin.X + (step * 8), origin.Y + (step * 6)));
            HeadlessSettle.Settle(window);
            Assert.True(strip.Offset.X >= last - 0.5, $"the strip went back from {last} to {strip.Offset.X} at drag step {step}");
            last = strip.Offset.X;
        }

        window.MouseUp(new Point(origin.X + 48, origin.Y + 36), MouseButton.Left);
        HeadlessSettle.Settle(window);
        Assert.True(strip.Offset.X > 10, $"the strip is at {strip.Offset.X} after the drag");
        Assert.Equal(last, strip.Offset.X, 0.5);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task DoubleClickingABlock_PutsThePlayheadAtItsStart_AndASingleClickDoesNot(int tab) =>
        await InSongPage(460, (_, places, strip, window, state) =>
        {
            places.Tab = tab;
            HeadlessSettle.Settle(window);
            var row = places.Rows.First(r => r.TimeMs > 1000);
            var block = strip.GetVisualDescendants().OfType<StackPanel>().First(b => ReferenceEquals(b.DataContext, row));
            var at = block.TranslatePoint(new Point(block.Bounds.Width / 2, 8), window)!.Value;
            state.CurrentTimeMs = 0;

            window.MouseDown(at, MouseButton.Left);
            window.MouseUp(at, MouseButton.Left);
            HeadlessSettle.Settle(window);
            Assert.Same(row, places.Current);
            Assert.Equal(0, state.CurrentTimeMs, 0.5);

            window.MouseDown(at, MouseButton.Left);
            window.MouseUp(at, MouseButton.Left);
            HeadlessSettle.Settle(window);
            Assert.Equal(row.TimeMs, state.CurrentTimeMs, 0.5);
        });

    [Theory]
    [InlineData(460)]
    [InlineData(300)]
    public async Task TheSwitchToChoice_ShowsSevenLongToneNames_WithNoLabelsOverlapping(double width) =>
        await InSongPage(width, (vm, places, strip, window, state) =>
        {
            string[] names =
            [
                "Bass Fingered Warm", "Clean Crunch Rhythm", "Clean Chorus Shimmer", "Clean Studio Direct",
                "Lead Singing Sustain", "Heavy Distortion Wall", "Overdrive Blues Solo"
            ];
            var arrangement = state.ActiveArrangement!;
            arrangement.ToneChanges.Clear();
            state.ActiveProject!.ToneDefinitions.Clear();
            foreach (var name in names) state.ActiveProject.ToneDefinitions.Add(new ToneDefinition { Key = name, Name = name });
            for (var i = 0; i < names.Length; i++)
                arrangement.ToneChanges.Add(new ToneChange { Position = new FractionalPosition(i + 1), ToneName = names[i] });
            vm.SongOverview.Refresh();
            places.Tab = 1;
            HeadlessSettle.Settle(window);
            places.Current = places.Rows.First(r => !r.IsStart);
            HeadlessSettle.Settle(window);

            var song = window.GetVisualDescendants().OfType<InspectorV3SongView>().Single(v => v.IsEffectivelyVisible);
            var list = song.Detail.GetVisualDescendants().OfType<ItemsControl>().Single(c => c.Name == "V3SongToneNames");
            var buttons = list.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible).ToList();
            Assert.Equal(names.Length, buttons.Count);
            var boxes = buttons.Select(b => new Rect(b.TranslatePoint(default, window)!.Value, b.Bounds.Size)).ToList();
            for (var i = 0; i < boxes.Count; i++)
            {
                Assert.True(boxes[i].Width > 0 && boxes[i].Height > 0, $"{names[i]} has no room");
                for (var j = i + 1; j < boxes.Count; j++)
                    Assert.False(boxes[i].Intersects(boxes[j]), $"{names[i]} ({boxes[i]}) is drawn over {names[j]} ({boxes[j]})");
            }

            foreach (var text in list.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible))
                Assert.True(text.Bounds.Width + 0.5 >= text.DesiredSize.Width - text.Margin.Left - text.Margin.Right && !text.Text!.EndsWith('\u2026'), $"{text.Text} is cut short");
        });

    [Theory]
    [InlineData(460)]
    [InlineData(300)]
    public async Task ANewPlace_IsStillBroughtIntoView_AfterTheUserScrolledAway(double width) =>
        await InSongPage(width, (_, places, strip, window, _) =>
        {
            var end = strip.Extent.Width - strip.Viewport.Width;
            strip.Offset = new Vector(end, 0);
            HeadlessSettle.Settle(window);

            places.Current = places.Rows[1];
            HeadlessSettle.Settle(window);

            Assert.True(strip.Offset.X < end - 10, $"the strip stayed at {strip.Offset.X} for the second block");
        });

    /// <summary>The real Inspector on the side dock over the seeded chart, on the Song page's Phrases list with its first line current.</summary>
    private static Task InSongPage(double width, Action<InspectorViewModel, SongPlacesViewModel, ScrollViewer, Window, ProjectState> body) =>
        HeadlessSessionFixture.Dispatch(() =>
        {
            var services = InspectorCaptureFixture.Services;
            var state = services.GetRequiredService<ProjectState>();
            var vm = InspectorCaptureFixture.Inspector;
            var layouts = vm.SoundV2.Layouts;
            var restoreLayouts = InspectorCaptureFixture.KeepDockLayouts(layouts);
            var (oldProject, oldArrangement) = (state.ActiveProject, state.ActiveArrangement);
            InspectorCaptureFixture.Seed(state);
            var view = new InspectorView { DataContext = vm };
            var window = InspectorCaptureFixture.NewWindow(width, 795, view);
            try
            {
                layouts.SetDock(InspectorDock.Side);
                layouts.Selected = layouts.Options.First(o => o.Key == "A");
                window.Show();
                HeadlessSettle.Settle(window);
                vm.SelectedTabIndex = 2;
                var places = vm.SongOverview.Places;
                places.Tab = 2;
                HeadlessSettle.Settle(window);
                places.Current = places.Rows[0];
                HeadlessSettle.Settle(window);

                var song = view.GetVisualDescendants().OfType<InspectorV3SongView>().Single(v => v.IsEffectivelyVisible);
                var strip = song.GetVisualDescendants().OfType<ScrollViewer>().Single(s => s.Name == "V3SongStrip");
                Assert.True(strip.Extent.Width - strip.Viewport.Width > 10, "the strip has nothing to scroll");
                Assert.Equal(0, strip.Offset.X, 0.5);
                body(vm, places, strip, window, state);
            }
            finally
            {
                window.Close();
                vm.SelectedTabIndex = 0;
                vm.SongOverview.Places.Tab = 0;
                restoreLayouts();
                state.ActiveProject = oldProject;
                state.ActiveArrangement = oldArrangement;
            }
        }, CancellationToken.None);
}
