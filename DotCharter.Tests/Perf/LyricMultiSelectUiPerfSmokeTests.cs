using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using DotCharter.Core.Domain.Vocals;
using DotCharter.UI.Controls;
using DotCharter.UI.Input;
using DotCharter.UI.Input.Tools;
using DotCharter.UI.ViewModels.Shell;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.Tests.Perf;

/// <summary>
///     The lyric row with several syllables selected (#1446), driven by real pointer input on a laid-out
///     timeline: a click and a Shift+click select a run across a line break, Ctrl+click takes one out and
///     puts it back, and dragging one selected syllable moves the whole run as ONE undo step.
/// </summary>
[Collection("HeadlessUI")]
public sealed class LyricMultiSelectUiPerfSmokeTests
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

    private static void WithTimeline(Action<Window, ChartRenderer, MainWindowViewModel, TimelineInteractionManager> body)
    {
        var services = DotCharter.UI.App.Services!;
        var vm = services.GetRequiredService<MainWindowViewModel>();
        var state = services.GetRequiredService<ProjectState>();
        var previous = (state.ActiveProject, state.ActiveArrangement, state.ActiveLevel,
            state.TimelineFollowsPlayhead, state.TimelineViewAnchorMs, state.PixelsPerMs, vm.ChartEditor.ActiveVocalTrack,
            vm.SelectedMainTabIndex, vm.Panels.IsGameplayPresentation);
        foreach (var dialog in vm.Dialogs.AllDialogs)
            if (dialog.IsOpen) dialog.RequestClose();
        vm.CommandPalette.Close();
        vm.SelectedMainTabIndex = 0;
        vm.Panels.IsGameplayPresentation = false;
        var project = new ChartProject();
        var arrangement = new Arrangement();
        arrangement.Levels.Add(new ChartLevel());
        project.Arrangements.Add(arrangement);
        for (var i = 0; i < 16; i++) project.Beats.Add(new BeatMarker { Time = i * 500, Bpm = 120 });
        vm.ChartEditor.ApplyProject(project, true);
        state.TimelineFollowsPlayhead = false;
        state.TimelineViewAnchorMs = 0;
        state.PixelsPerMs = 0.2;
        var renderer = new ChartRenderer { Editor = vm.ChartEditor, PixelsPerMs = state.PixelsPerMs, Focusable = true };
        renderer.CurrentRibbon!.ShowLyrics = true;
        var panel = new Panel();
        panel.Children.Add(renderer);
        var window = NarrowWidthLayout.NewWindow(900, 360, panel);
        using var manager = vm.InteractionFactory.CreateManager(vm, renderer);
        window.Show();
        try
        {
            HeadlessSettle.Settle(window);
            body(window, renderer, vm, manager);
        }
        finally
        {
            vm.ChartEditor.Selection.ClearSelections();
            vm.InteractionFactory.History.Clear();
            window.Close();
            state.ActiveProject = previous.ActiveProject;
            state.ActiveArrangement = previous.ActiveArrangement;
            state.ActiveLevel = previous.ActiveLevel;
            state.TimelineFollowsPlayhead = previous.TimelineFollowsPlayhead;
            state.TimelineViewAnchorMs = previous.TimelineViewAnchorMs;
            state.PixelsPerMs = previous.PixelsPerMs;
            vm.ChartEditor.ActiveVocalTrack = previous.ActiveVocalTrack;
            vm.SelectedMainTabIndex = previous.SelectedMainTabIndex;
            vm.Panels.IsGameplayPresentation = previous.IsGameplayPresentation;
        }
    }

    private static LyricEvent At(int beat, string text, bool phraseEnd = false) => new()
    {
        Position = new FractionalPosition(beat), EndPosition = new FractionalPosition(beat + 1), Text = text,
        IsPhraseEnd = phraseEnd
    };

    [Fact]
    public Task SelectedSyllablesAcrossALineBreakMoveTogetherInOneUndoStep() =>
        HeadlessSessionFixture.Dispatch(() => WithTimeline((window, renderer, vm, manager) =>
        {
            Assert.True(renderer.Bounds is { Width: > 1, Height: > 1 });
            Assert.True(renderer.TopRibbon.ShowLyrics);
            var fair = At(2, "fair");
            var y = At(3, "y", phraseEnd: true);
            var tale = At(6, "tale");
            var ends = At(7, "ends");
            var here = At(10, "here", phraseEnd: true);
            var track = new VocalTrack
            {
                Phrases =
                [
                    new LyricPhrase { Position = new(2), EndPosition = new(4), Lyrics = [fair, y] },
                    new LyricPhrase { Position = new(6), EndPosition = new(11), Lyrics = [tale, ends, here] }
                ]
            };
            vm.ProjectState.ActiveProject!.VocalTracks.Add(track);
            vm.ChartEditor.ActiveVocalTrack = track;
            // The anchor sits mid-view: this shows 750 ms to 5,250 ms, every syllable.
            vm.ProjectState.TimelineViewAnchorMs = 3000;
            HeadlessSettle.Settle(window);
            var selection = vm.ChartEditor.Selection;
            var history = vm.InteractionFactory.History;
            history.Clear();

            Click(window, At(renderer, vm, 1750));
            Click(window, At(renderer, vm, 3750), RawInputModifiers.Shift);
            Assert.Equal([y, tale, ends], selection.SelectedLyrics);

            Click(window, At(renderer, vm, 1750), RawInputModifiers.Control);
            Assert.Equal([tale, ends], selection.SelectedLyrics);
            Click(window, At(renderer, vm, 1750), RawInputModifiers.Control);
            Assert.Equal([tale, ends, y], selection.SelectedLyrics);
            LyricTimelineCapture.Capture(window, renderer, vm, "1446-multiselect-before", expectedPhraseCount: 2, expectedWordCount: 5);

            // Grab "tale" and drag one beat (500 ms = 100 px) later: it lands where "ends" was, which
            // a single drag could never pass.
            var grab = At(renderer, vm, 3250);
            window.MouseDown(grab, MouseButton.Left);
            Move(window, manager, grab + new Vector(50, 0));
            Move(window, manager, grab + new Vector(100, 0));
            window.MouseUp(grab + new Vector(100, 0), MouseButton.Left);
            HeadlessSettle.Settle(window);
            LyricTimelineCapture.Capture(window, renderer, vm, "1446-multiselect-after", expectedPhraseCount: 2, expectedWordCount: 5);

            Assert.Equal(new FractionalPosition(4), y.Position);
            Assert.Equal(new FractionalPosition(7), tale.Position);
            Assert.Equal(new FractionalPosition(8), ends.Position);
            Assert.Equal(new FractionalPosition(2), fair.Position);
            Assert.Equal(new FractionalPosition(10), here.Position);
            Assert.Equal(new FractionalPosition(5), track.Phrases[0].EndPosition);
            Assert.Equal(new FractionalPosition(7), track.Phrases[1].Position);
            Assert.Equal(3, selection.SelectedLyrics.Count);
            Assert.Single(history.GetUndoSteps());

            history.Undo();
            Assert.Equal(
                [new FractionalPosition(2), new FractionalPosition(3), new FractionalPosition(6), new FractionalPosition(7), new FractionalPosition(10)],
                track.Phrases.SelectMany(p => p.Lyrics).Select(l => l.Position));
            Assert.Equal(new FractionalPosition(4), track.Phrases[0].EndPosition);
            Assert.Equal(new FractionalPosition(6), track.Phrases[1].Position);

            // Ctrl+Shift+click takes the whole line.
            Click(window, At(renderer, vm, 3750), RawInputModifiers.Control | RawInputModifiers.Shift);
            Assert.Equal([tale, ends, here], selection.SelectedLyrics);

            // A box dragged from the empty spot between the lines back over the first line takes both its syllables.
            var empty = At(renderer, vm, 2500);
            window.MouseDown(empty, MouseButton.Left);
            Move(window, manager, empty - new Vector(100, 0));
            Move(window, manager, empty - new Vector(260, 0));
            Assert.NotNull(renderer.MarqueeRect);
            window.MouseUp(empty - new Vector(260, 0), MouseButton.Left);
            Assert.Equal([fair, y], selection.SelectedLyrics);
            Assert.Null(renderer.MarqueeRect);
        }), CancellationToken.None);

    /// <summary>A held-button move the tool coordinator's 60 Hz throttle cannot swallow.</summary>
    private static void Move(Window window, TimelineInteractionManager manager, Point point)
    {
        var coordinator = typeof(TimelineInteractionManager).GetField("_coordinator", PrivateInstance)!.GetValue(manager)!;
        typeof(ToolCoordinator).GetField("_lastMoveTicks", PrivateInstance)!.SetValue(coordinator, 0L);
        window.MouseMove(point, RawInputModifiers.LeftMouseButton);
    }

    private static void Click(Window window, Point point, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.MouseDown(point, MouseButton.Left, modifiers);
        window.MouseUp(point, MouseButton.Left, modifiers);
        HeadlessSettle.Settle(window);
    }

    private static Point At(ChartRenderer renderer, MainWindowViewModel vm, double timeMs)
    {
        var state = vm.ProjectState;
        var bounds = ChartHitTester.GetViewportBounds(state.TimelineViewAnchorEffectiveMs, state.PixelsPerMs, renderer.Bounds.Width);
        return renderer.TranslatePoint(new Point((timeMs - bounds.StartMs) * state.PixelsPerMs,
            renderer.TopRibbon.LyricY + 4), TopLevel.GetTopLevel(renderer)!)!.Value;
    }
}
