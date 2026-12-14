using System.Globalization;
using Avalonia;
using DotCharter.Services.Editing.Selection;
using DotCharter.Services.Editing.Tracks;
using DotCharter.Tests.Services.Editing.Maintenance;
using DotCharter.UI.Input.Tools;
using DotCharter.UI.Input.Tools.EventInteractionGestures;

namespace DotCharter.Tests.UI.Input.Tools.EventInteractionGestures;

/// <summary>
///     Shift+drag on a beat marker (#1173) moves the WHOLE grid: the live preview
///     keeps every spacing and names the dragged beat's new time, the release is one
///     undo step through the Align beat grid move (notes keep their times), and
///     nothing goes before 0:00. A plain drag still retimes one beat.
/// </summary>
public sealed class WholeGridDragTests
{
    [Fact]
    public void ShiftDrag_PreviewsTheWholeGrid_ThenCommitsOneUndoStep()
    {
        var h = MoveBeatGridTests.Build();
        var project = h.State.ActiveProject!;
        var spacing = MoveBeatGridTests.Spacing(project.Beats);
        var times = MoveBeatGridTests.NoteTimes(h);
        var (gesture, track) = Gesture(h);

        gesture.Start(track, project.Beats[4], 4, 6000, new Point(0, 0), moveWholeGrid: true);
        var context = Move(4750);
        gesture.OnMoved(context);

        Assert.Equal(2750, project.Beats[0].Time, 6);
        Assert.Equal(spacing, MoveBeatGridTests.Spacing(project.Beats), new MoveBeatGridTests.Within(1e-6));
        Assert.Contains(4.75.ToString("0.000", CultureInfo.CurrentCulture), h.State.MainDisplayMessage,
            StringComparison.Ordinal);
        Assert.False(h.History.CanUndo);

        gesture.Commit(context);

        Assert.False(gesture.IsActive);
        Assert.Equal(2750, project.Beats[0].Time, 6);
        Assert.Equal(spacing, MoveBeatGridTests.Spacing(project.Beats), new MoveBeatGridTests.Within(1e-6));
        Assert.Equal(times, MoveBeatGridTests.NoteTimes(h), new MoveBeatGridTests.Within(1.0));
        h.History.Undo();
        Assert.False(h.History.CanUndo);
        Assert.Equal(4000, h.State.ActiveProject!.Beats[0].Time, 6);
    }

    [Fact]
    public void ShiftDragPast0_StopsTheFirstBeatAt0_AndSaysSo()
    {
        var h = MoveBeatGridTests.Build();
        var project = h.State.ActiveProject!;
        var (gesture, track) = Gesture(h);

        gesture.Start(track, project.Beats[2], 2, 5000, new Point(0, 0), moveWholeGrid: true);
        var context = Move(-3000);
        gesture.OnMoved(context);

        Assert.Equal(0, project.Beats[0].Time, 6);
        Assert.Equal(1000, project.Beats[2].Time, 6);
        Assert.Equal(FakeLocalization.English().Format("Status_BeatGridDragClamped",
            1.0.ToString("0.000", CultureInfo.CurrentCulture)), h.State.MainDisplayMessage);

        gesture.Commit(context);

        Assert.Equal(0, project.Beats[0].Time, 6);
        Assert.Equal(FakeLocalization.English()["Status_BeatGridMoveClamped"], h.State.MainDisplayMessage);
        Assert.True(h.History.CanUndo);
    }

    [Fact]
    public void ShiftDrag_Cancelled_PutsEveryBeatBack()
    {
        var h = MoveBeatGridTests.Build();
        var project = h.State.ActiveProject!;
        var before = project.Beats.Select(b => b.Time).ToList();
        var (gesture, track) = Gesture(h);

        gesture.Start(track, project.Beats[0], 0, 4000, new Point(0, 0), moveWholeGrid: true);
        var context = Move(9000);
        gesture.OnMoved(context);
        gesture.Cancel(context);

        Assert.Equal(before, project.Beats.Select(b => b.Time));
        Assert.False(h.History.CanUndo);
    }

    /// <summary>Without Shift the drag still retimes only the dragged beat, so its neighbours' spacing changes.</summary>
    [Fact]
    public void APlainDrag_StillMovesOnlyTheDraggedBeat()
    {
        var h = MoveBeatGridTests.Build();
        var project = h.State.ActiveProject!;
        var (gesture, track) = Gesture(h);

        gesture.Start(track, project.Beats[4], 4, 6000, new Point(0, 0));
        gesture.OnMoved(Move(6100));

        Assert.Equal(4000, project.Beats[0].Time, 6);
        Assert.NotEqual(500, project.Beats[4].Time - project.Beats[3].Time, 3);
    }

    /// <summary>The tool hands the gesture the Shift state of the PRESS; without it the whole-grid mode is unreachable.</summary>
    [Fact]
    public void TheEventTool_PassesShiftToTheBeatDrag()
    {
        var source = UiSourceTree.ReadAllText(Path.Combine(TestPaths.RepoRoot(), "DotCharter.UI", "Input", "Tools",
            "EventInteractionTool.cs"));
        var start = source.IndexOf("_beatDrag.Start(", StringComparison.Ordinal);
        Assert.True(start >= 0, "_beatDrag.Start( has moved — repoint this test.");
        var call = source[start..source.IndexOf(';', start)];
        Assert.Contains("context.Modifiers.HasFlag(KeyModifiers.Shift)", call);
    }

    /// <summary>A whole-grid helper for gesture tests that never Shift+drag.</summary>
    internal static WholeGridDrag Unused()
    {
        var h = new ChartPowerToolsTests.Harness();
        return new WholeGridDrag(h.Maintenance, h.State, FakeLocalization.English());
    }

    private static (BeatDragGesture Gesture, TrackEditorContext Track) Gesture(ChartPowerToolsTests.Harness h)
    {
        var project = h.State.ActiveProject!;
        var track = new TrackEditorContext(project.Arrangements[0], new SelectionService()) { Project = project };
        var gesture = new BeatDragGesture(h.History, new FakeConfigurationService(), new FakeAppLogger(),
            new WholeGridDrag(h.Maintenance, h.State, FakeLocalization.English()));
        return (gesture, track);
    }

    private static ToolContext Move(double exactMs) =>
        new(null!, null!, null!) { Position = new Point(40, 0), ExactTimeMs = exactMs };
}
