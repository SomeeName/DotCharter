using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using DotCharter.Services.Editing.Selection;
using DotCharter.UI;
using DotCharter.UI.Controls.InspectorV3;
using DotCharter.UI.ViewModels.Editor;
using DotCharter.UI.ViewModels.Shell;
using DotCharter.UI.Views.Editor.InspectorV3;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.Tests.Perf;

/// <summary>
///     The v3 bodies shown with nothing selected (Next up, Export readiness, Chord library) on the app's own inspector
///     view model and a seeded chart: each builds, attaches and lays out with its parts measured, the readiness rows
///     carry the queue's counts, and the library lists the arrangement's templates and draws the picked one.
/// </summary>
[Collection("HeadlessUI")]
public sealed class InspectorV3NothingSelectedUiPerfSmokeTests
{
    [Fact]
    public async Task NextUpReadinessAndLibrary_MeasureOnTheInspectorsViewModel() =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var services = App.Services ?? throw new InvalidOperationException("The headless app did not boot.");
            UiSweepDataContexts.Build(services);
            var shell = services.GetRequiredService<MainWindowViewModel>();
            var inspector = services.GetRequiredService<InspectorViewModel>();
            services.GetRequiredService<ISelectionService>().ClearSelections();
            InspectorCapture.InspectorCaptureFixture.Seed(shell.ProjectState);
            inspector.Queue.Refresh();

            var next = new InspectorV3NextUpView { DataContext = inspector };
            var readiness = new InspectorV3ReadinessView { DataContext = inspector };
            var library = new InspectorV3LibraryView { DataContext = inspector };
            var section = new InspectorV3Section { Title = "library", Body = library };
            var window = new Window
            {
                Width = 460, Height = 900,
                Content = new StackPanel { Spacing = 8, Children = { next, readiness, section } }
            };
            window.Show();
            try
            {
                window.UpdateLayout();
                Named(next, "V3NextUpTitle", "the task headline");
                Named(next, "V3NextUpShow", "Show first problem");
                Named(readiness, "V3ReadinessNote", "the readiness note");
                // A count line shows only while it counts something (review finding 19: no "Fingerings missing 0").
                var queue = inspector.Queue;
                (string Row, int Count)[] rows =
                    [("V3ReadinessBlockers", queue.BlocksExportCount), ("V3ReadinessFingerings", queue.MissingFingeringCount), ("V3ReadinessUnnamed", queue.UnnamedChordCount)];
                Assert.Contains(rows, r => r.Count > 0);
                foreach (var (row, count) in rows)
                {
                    if (count > 0) Named(readiness, row, row);
                    else Assert.False(readiness.GetVisualDescendants().OfType<Control>().Single(c => c.Name == row).IsEffectivelyVisible, $"{row} shows a count of 0");
                }

                var counts = readiness.GetVisualDescendants().OfType<TextBlock>()
                    .Where(t => t.IsEffectivelyVisible && t.FindAncestorOfType<Border>()?.Classes.Contains("V3Tag") == true)
                    .Select(t => t.Text).ToList();
                Assert.Equal(rows.Where(r => r.Count > 0).Select(r => r.Count.ToString()), counts);

                Named(library, "V3LibrarySearch", "the search box");
                Assert.NotEmpty(inspector.Library.Entries);
                inspector.Library.Selected = inspector.Library.Entries[0];
                window.UpdateLayout();
                var board = library.GetVisualDescendants().OfType<InspectorV3Board>().Single();
                Assert.True(board.State is not null && board.Bounds is { Width: > 1, Height: > 1 }, $"the picked template's board measured {board.Bounds}");
                Assert.Contains(inspector.Library.Entries[0].Name, inspector.Library.SelectedSummary);
            }
            finally
            {
                window.Close();
                inspector.Library.Selected = null;
            }
        }, CancellationToken.None);

    private static void Named(Control root, string name, string what)
    {
        var control = root.GetVisualDescendants().OfType<Control>().Single(c => c.Name == name);
        Assert.True(control.IsEffectivelyVisible && control.Bounds is { Width: > 1, Height: > 1 }, $"{what} measured {control.Bounds}");
    }

    /// <summary>
    ///     Review finding 19: in the real Inspector on a 524 px bottom dock, the Chord library's New template and Edit
    ///     template stay above the fold with a template picked (the board gives up height first), and an unnamed template
    ///     says "unnamed" instead of repeating its frets as a name.
    /// </summary>
    [Theory]
    [InlineData(600)]
    [InlineData(1000)]
    public async Task Library_KeepsItsButtonsAboveTheFold_AndNamesNoUnnamedTemplate(int width) =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var services = InspectorCapture.InspectorCaptureFixture.Services;
            var state = services.GetRequiredService<ProjectState>();
            var vm = InspectorCapture.InspectorCaptureFixture.Inspector;
            var layouts = vm.SoundV2.Layouts;
            var (oldProject, oldArrangement) = (state.ActiveProject, state.ActiveArrangement);
            var restoreLayouts = InspectorCapture.InspectorCaptureFixture.KeepDockLayouts(layouts);
            InspectorCapture.InspectorCaptureFixture.Seed(state);
            services.GetRequiredService<ISelectionService>().ClearSelections();
            var view = new DotCharter.UI.Views.Editor.InspectorView { DataContext = vm };
            var window = InspectorCapture.InspectorCaptureFixture.NewWindow(width, 524, view);
            try
            {
                layouts.SetDock(DotCharter.Presentation.Screens.Editor.InspectorV2.InspectorDock.Bottom);
                layouts.Selected = layouts.Options.First(o => o.Key == "A");
                window.Show();
                vm.SelectedTabIndex = 0;
                HeadlessSettle.Settle(window);
                Assert.NotEmpty(vm.Library.Entries);
                vm.Library.Selected = vm.Library.Entries[0];
                HeadlessSettle.Settle(window);

                var library = view.GetVisualDescendants().OfType<InspectorV3LibraryView>().Single(l => l.IsEffectivelyVisible);
                var scroll = library.FindAncestorOfType<ScrollViewer>()!;
                // The design's body runs from the head to the panel's foot: with nothing selected it has no footer bar
                // (finding 7, fixed apart from this one), so the check gives the body that height whether or not the bar shows.
                var body = window.Bounds.Height - scroll.TranslatePoint(new Point(0, 0), window)!.Value.Y;
                foreach (var name in (string[])["V3LibraryNew", "V3LibraryEdit"])
                {
                    var button = library.GetVisualDescendants().OfType<Button>().Single(b => b.Name == name);
                    Assert.True(button.IsEffectivelyVisible && button.Bounds.Height > 1, $"{name} measured {button.Bounds}");
                    var bottom = button.TranslatePoint(new Point(0, button.Bounds.Height), scroll)!.Value.Y;
                    Assert.True(bottom <= body + 0.5, $"{name} ends at {bottom}, below the {body} px body the panel has at {width} px");
                }

                var unnamed = vm.Library.Entries.Where(e => e.IsUnnamed).Select(e => e.Name).ToHashSet();
                Assert.NotEmpty(unnamed);
                var list = library.GetVisualDescendants().OfType<ListBox>().Single(l => l.Name == "V3LibraryList");
                var shown = list.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();
                Assert.DoesNotContain(shown, text => text is not null && unnamed.Contains(text));
            }
            finally
            {
                window.Close();
                vm.Library.Selected = null;
                restoreLayouts();
                state.ActiveProject = oldProject;
                state.ActiveArrangement = oldArrangement;
            }
        }, CancellationToken.None);
}
