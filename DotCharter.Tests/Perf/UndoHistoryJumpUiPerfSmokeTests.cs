using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DotCharter.Services.Editing;
using DotCharter.UI;
using DotCharter.UI.ViewModels.Shell;
using DotCharter.UI.Views.Shell.Popovers;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.Tests.Perf;

/// <summary>
///     The toolbar's Undo and Redo lists built for real and CLICKED: from a five-step history,
///     a click on row #N of the Undo list goes back N steps in one jump, and a click on row #N of the
///     Redo list that then shows comes all the way forward again. Before the fix the rows were plain
///     buttons with no command, so a click on any row did nothing.
/// </summary>
[Collection("HeadlessUI")]
public sealed class UndoHistoryJumpUiPerfSmokeTests
{
    private const int StepCount = 5;

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(5)]
    public Task ClickingUndoRowN_UndoesNSteps_AndRedoRowN_ComesBack(int row) =>
        HeadlessSessionFixture.Dispatch(() =>
        {
            var services = App.Services
                           ?? throw new InvalidOperationException("the headless app session did not boot.");
            var shell = services.GetRequiredService<MainWindowViewModel>();
            var history = services.GetRequiredService<IHistoryService>();
            history.Clear();
            try
            {
                var actions = Enumerable.Range(0, StepCount).Select(_ => new CountingAction()).ToArray();
                foreach (var action in actions) Assert.True(history.Do(action));
                shell.ChartEditor.RefreshHistoryPreviews();

                // Rows are numbered from the step the next Undo reverts.
                Assert.Equal(Enumerable.Range(1, StepCount), shell.ChartEditor.UndoPreview.Select(r => r.Step));

                Click(new UndoPopoverView { DataContext = shell }, row);
                Assert.Equal(StepCount - row, history.GetUndoSteps().Count);
                Assert.Equal(row, history.GetRedoSteps().Count);
                // The newest steps were reverted, the older ones were left alone.
                for (var i = 0; i < StepCount; i++)
                    Assert.Equal(i >= StepCount - row ? 1 : 0, actions[i].UndoCount);

                // The list follows the jump without waiting for the pointer to leave and come back.
                Assert.Equal(StepCount - row, shell.ChartEditor.UndoPreview.Count);
                Assert.Equal(row, shell.ChartEditor.RedoPreview.Count);

                Click(new RedoPopoverView { DataContext = shell }, row);
                Assert.Equal(StepCount, history.GetUndoSteps().Count);
                Assert.Empty(history.GetRedoSteps());
                Assert.All(actions, a => Assert.Equal(a.UndoCount + 1, a.ExecuteCount));
            }
            finally
            {
                history.Clear();
                shell.ChartEditor.RefreshHistoryPreviews();
            }
        }, CancellationToken.None);

    /// <summary>
    ///     A list opened on an empty history fills in after the first edit while it stays open,
    ///     and a closed list is left alone. An earlier guard skipped the rebuild while both lists
    ///     were empty, so an open, empty list stayed empty until it was opened again.
    /// </summary>
    [Fact]
    public Task AnOpenEmptyList_FillsInAfterTheFirstEdit() =>
        HeadlessSessionFixture.Dispatch(() =>
        {
            var services = App.Services
                           ?? throw new InvalidOperationException("the headless app session did not boot.");
            var editor = services.GetRequiredService<MainWindowViewModel>().ChartEditor;
            var history = services.GetRequiredService<IHistoryService>();
            history.Clear();
            try
            {
                editor.OpenHistoryPreviews();
                Assert.Empty(editor.UndoPreview);

                Assert.True(history.Do(new CountingAction()));
                Dispatcher.UIThread.RunJobs();
                Assert.Single(editor.UndoPreview);

                editor.CloseHistoryPreviews();
                Assert.True(history.Do(new CountingAction()));
                Dispatcher.UIThread.RunJobs();
                Assert.Single(editor.UndoPreview);
            }
            finally
            {
                editor.CloseHistoryPreviews();
                history.Clear();
                editor.RefreshHistoryPreviews();
            }
        }, CancellationToken.None);

    /// <summary>
    ///     A row built BEFORE a Ctrl+Z or Ctrl+Y (the keybind path, which does not touch the list)
    ///     still lands on the node it showed, and the open list then shows the new state. Before
    ///     the fix a row stored a step count from where the list was built, so after one Ctrl+Z,
    ///     Undo row #3 went back four steps from the build point.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public Task RowBuiltBeforeAKeybindStep_LandsOnItsOwnNode(int row) =>
        HeadlessSessionFixture.Dispatch(() =>
        {
            var services = App.Services
                           ?? throw new InvalidOperationException("the headless app session did not boot.");
            var shell = services.GetRequiredService<MainWindowViewModel>();
            var history = services.GetRequiredService<IHistoryService>();
            var keys = services.GetRequiredService<IGlobalEditingCoordinator>();
            history.Clear();
            try
            {
                var ids = new List<int> { history.CurrentNodeId };
                for (var i = 0; i < StepCount; i++)
                {
                    Assert.True(history.Do(new CountingAction()));
                    ids.Add(history.CurrentNodeId);
                }

                // Undo row #row, built at the top of the history, is the state before its step.
                // The list stays open for the rest of the case, as a hovering pointer keeps it.
                shell.ChartEditor.OpenHistoryPreviews();
                var undoRow = shell.ChartEditor.UndoPreview[row - 1];
                keys.Undo();
                Assert.Equal(ids[StepCount - 1], history.CurrentNodeId);
                undoRow.Jump.Execute(null);
                Assert.Equal(ids[StepCount - row], history.CurrentNodeId);

                // Redo row #row, built at the very start, is the state after step #row.
                Assert.True(history.NavigateTo(ids[0]));
                Dispatcher.UIThread.RunJobs();
                var redoRow = shell.ChartEditor.RedoPreview[row - 1];
                keys.Redo();
                Assert.Equal(ids[1], history.CurrentNodeId);
                redoRow.Jump.Execute(null);
                Assert.Equal(ids[row], history.CurrentNodeId);

                // After a keybind step the list catches up once the dispatcher runs.
                keys.Undo();
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(history.GetUndoSteps().Count, shell.ChartEditor.UndoPreview.Count);
                Assert.Equal(history.GetRedoSteps().Count, shell.ChartEditor.RedoPreview.Count);
            }
            finally
            {
                shell.ChartEditor.CloseHistoryPreviews();
                history.Clear();
                shell.ChartEditor.RefreshHistoryPreviews();
            }
        }, CancellationToken.None);

    /// <summary>Shows the popover inside a real flyout presenter, checks every row measured, and clicks
    /// row <paramref name="step" /> with the mouse.</summary>
    private static void Click(Control popover, int step)
    {
        var window = new Window
        {
            Width = 400,
            Height = 600,
            Content = new FlyoutPresenter { Content = popover }
        };
        window.Show();
        try
        {
            window.UpdateLayout();
            var rows = popover.GetVisualDescendants().OfType<Button>()
                .Where(b => b.Classes.Contains("FirePopoverHistoryRow"))
                .ToList();
            Assert.True(rows.Count >= step, $"expected at least {step} rows, found {rows.Count}");
            Assert.All(rows, r => Assert.True(r.Bounds.Width > 0 && r.Bounds.Height > 0, "a history row measured zero"));

            var target = rows[step - 1];
            var at = target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), window)
                     ?? throw new InvalidOperationException("the row is not in the window.");
            window.MouseDown(at, MouseButton.Left);
            window.MouseUp(at, MouseButton.Left);
            window.UpdateLayout();
        }
        finally
        {
            window.Close();
        }
    }

    private sealed class CountingAction : IChartAction
    {
        public int ExecuteCount;
        public int UndoCount;

        public void Execute() => ExecuteCount++;

        public void Undo() => UndoCount++;
    }
}
