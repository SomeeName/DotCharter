using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DotCharter.Services.Editing.Selection;
using DotCharter.UI;
using DotCharter.UI.ViewModels.Shell;
using DotCharter.UI.Views;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.Tests.Perf;

/// <summary>
///     The editor's splitters the owner could not see (#559) — the Inspector / 3D preview one and
///     the timeline / dock one — are drawn, thick enough to grab, and the pointer finds them over
///     their centre, in the real shell at 1920x1080. These cases lived in the AI chat dock tests
///     until the chat pane left the editor (#1106). With <c>DOTCHARTER_UI_SWEEP_DUMP=1</c> the
///     shell is captured.
/// </summary>
[Collection("HeadlessUI")]
public sealed class EditorSplitterSeamUiPerfSmokeTests
{
    [Theory]
    [InlineData("InspectorPreviewSplitter")]
    [InlineData("DockRowSplitter")]
    public Task EveryEditorSplitter_IsADrawnSeam_ThatThePointerFinds(string name) =>
        HeadlessSessionFixture.Dispatch(() => WithShell(window =>
        {
            window.Width = 1920;
            window.Height = 1080;
            HeadlessSettle.Settle(window);
            NarrowWidthLayout.Capture(window, $"editor-shell-1920x1080-{name}");
            var splitter = NarrowWidthLayout.Named<GridSplitter>(window, name);
            Assert.True(splitter.IsEffectivelyVisible, $"{name} is hidden");
            Assert.True(Math.Min(splitter.Bounds.Width, splitter.Bounds.Height) >= 5, $"{name} is {splitter.Bounds}, too thin to grab");
            var brush = Assert.IsAssignableFrom<ISolidColorBrush>(splitter.Background);
            Assert.True(brush.Color.A * brush.Opacity > 100, $"{name} is drawn in {brush.Color} at {brush.Opacity}: nothing to see");

            var centre = splitter.TranslatePoint(new Point(splitter.Bounds.Width / 2, splitter.Bounds.Height / 2), window)!.Value;
            var hit = window.InputHitTest(centre) as Visual;
            Assert.True(hit is not null && (ReferenceEquals(hit, splitter) || hit.GetVisualAncestors().Contains(splitter)),
                $"the pointer over {name}'s centre finds {hit?.GetType().Name ?? "nothing"}");
        }), CancellationToken.None);

    private static void WithShell(Action<MainWindow> body)
    {
        var services = App.Services ?? throw new InvalidOperationException("the headless app session did not boot.");
        var vm = services.GetRequiredService<MainWindowViewModel>();
        var state = services.GetRequiredService<ProjectState>();
        var selection = services.GetRequiredService<ISelectionService>();
        foreach (var dialog in vm.Dialogs.AllDialogs)
        {
            if (dialog.IsOpen) dialog.RequestClose();
        }

        vm.CommandPalette.Close();
        vm.Panels.IsGameplayPresentation = false;
        vm.SelectedMainTabIndex = 0;
        vm.Panels.IsInspectorVisible = true;
        vm.Panels.IsPreviewVisible = true;
        vm.Panels.IsSheetMusicVisible = false;
        var previous = (state.ActiveProject, state.ActiveArrangement);
        NarrowWidthLayout.SeedSong(state);
        selection.ClearSelections();

        // No window.Close(): closing the SHELL runs the app's shutdown path (see EditorShortWindowUiPerfSmokeTests).
        var window = new MainWindow { DataContext = vm };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Background);
            body(window);
        }
        finally
        {
            state.ActiveProject = previous.ActiveProject;
            state.ActiveArrangement = previous.ActiveArrangement;
        }
    }
}
