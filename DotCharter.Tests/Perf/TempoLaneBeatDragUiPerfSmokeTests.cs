using Avalonia;
using Avalonia.Input;
using DotCharter.UI;
using DotCharter.UI.Controls;
using DotCharter.UI.Editing.Tracks;
using DotCharter.UI.Input;
using DotCharter.UI.Input.Tools;
using DotCharter.UI.ViewModels.Shell;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.Tests.Perf;

/// <summary>
///     #1507: with the tempo lane open, the pointer in the ribbon still does what it did before the lane. A beat line is
///     dragged on the bar row (the measure band) and on the lane alike; only a press on a tempo dot drags the tempo. Runs
///     the real <see cref="EventInteractionTool" /> from the app's services.
/// </summary>
[Collection("HeadlessUI")]
public sealed class TempoLaneBeatDragUiPerfSmokeTests
{
    private const double Ppm = 0.1;

    private static readonly RibbonLayout Ribbon =
        new(RibbonLanes.All | RibbonLanes.Tempo | RibbonLanes.TempoOpen);

    [Fact]
    public Task A_beat_drag_on_the_bar_row_moves_the_beat_with_the_lane_open() =>
        HeadlessSessionFixture.Dispatch(() => WithEditor((vm, tool, context, history) =>
        {
            Assert.True(Ribbon.TempoLaneOpen);
            var beats = vm.ProjectState.ActiveProject!.Beats;
            var start = beats[8].Time;
            var barRowY = Ribbon.MetadataY + Ribbon.Band / 2;
            Assert.False(Ribbon.IsInTempoLane(barRowY));

            Drag(tool, context, start, barRowY, start + 40, barRowY);

            Assert.Equal(start + 40, beats[8].Time, 3);
            Assert.Equal(150, beats[16].Bpm, 3);
            Assert.True(history.CanUndo);
            history.Undo();
            Assert.Equal(start, beats[8].Time, 3);
        }), CancellationToken.None);

    [Fact]
    public Task A_press_on_the_lane_away_from_a_dot_drags_the_beat_line_and_a_press_on_a_dot_drags_the_tempo() =>
        HeadlessSessionFixture.Dispatch(() => WithEditor((vm, tool, context, history) =>
        {
            var beats = vm.ProjectState.ActiveProject!.Beats;
            var lane = vm.ChartEditor.TempoLane;
            lane.Geometry.Build(beats, 0, Ppm, 1600, Ribbon, text => text.Length * 7f, "Tempo",
                lane.SongRange(beats, 0));

            var start = beats[8].Time;
            var laneY = Ribbon.TempoY + Ribbon.TempoHeight - 4;
            Assert.True(Ribbon.IsInTempoLane(laneY));
            Assert.Equal(-1, lane.DotAt(new Point(start * Ppm, laneY)));
            Drag(tool, context, start, laneY, start + 40, laneY);
            Assert.Equal(start + 40, beats[8].Time, 3);
            history.Undo();

            var dotY = lane.Geometry.YOf(150);
            var dotMs = beats[16].Time;
            Assert.Equal(16, lane.DotAt(new Point(dotMs * Ppm, dotY)));
            Drag(tool, context, dotMs, dotY, dotMs, dotY - 10);
            Assert.True(beats[16].Bpm > 150.5, $"the dot drag left {beats[16].Bpm} BPM");
            Assert.Equal(start, beats[8].Time, 3);
            history.Undo();
            Assert.Equal(150, beats[16].Bpm, 3);
        }), CancellationToken.None);

    /// <summary>#1513: hovering a beat line on the bar row or the lane names its tempo and time signature.</summary>
    [Fact]
    public Task Hovering_a_beat_line_names_its_tempo_and_time_signature() =>
        HeadlessSessionFixture.Dispatch(() => WithEditor((vm, tool, context, _) =>
        {
            var beats = vm.ProjectState.ActiveProject!.Beats;
            var lane = vm.ChartEditor.TempoLane;
            var none = new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.Other);
            var barRowY = Ribbon.MetadataY + Ribbon.Band / 2;

            Point(context, beats[17].Time + 30, barRowY, none);
            tool.OnPointerMoved(null!, context);
            Assert.Equal(17, lane.HoveredLine);
            Assert.Equal("M5.2 · 150 BPM · 4/4", lane.HoveredLineText);

            Point(context, beats[9].Time - 20, Ribbon.TempoY + Ribbon.TempoHeight - 4, none);
            tool.OnPointerMoved(null!, context);
            Assert.Equal(9, lane.HoveredLine);
            Assert.Equal("M3.2 · 120 BPM · 4/4", lane.HoveredLineText);

            Point(context, (beats[9].Time + beats[10].Time) / 2, barRowY, none);
            tool.OnPointerMoved(null!, context);
            Assert.Equal(-1, lane.HoveredLine);

            Point(context, beats[9].Time, barRowY, none);
            tool.OnPointerMoved(null!, context);
            tool.OnPointerExited(null!, context);
            Assert.Equal(-1, lane.HoveredLine);
        }), CancellationToken.None);

    private static void Drag(EventInteractionTool tool, ToolContext context, double fromMs, double fromY, double toMs,
        double toY)
    {
        var left = new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed);
        Point(context, fromMs, fromY, left);
        tool.OnPointerPressed(null!, context);
        Point(context, toMs, toY, new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.Other));
        tool.OnPointerMoved(null!, context);
        Point(context, toMs, toY, new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased));
        tool.OnPointerReleased(null!, context);
    }

    private static void Point(ToolContext context, double ms, double y, PointerPointProperties properties)
    {
        context.ExactTimeMs = ms;
        context.Position = new Point(ms * Ppm, y);
        context.Properties = properties;
        context.ResetSnapCache();
    }

    // 32 beats in 4/4: 120 BPM, then a step to 150 at beat 16 (bar 5).
    private static void WithEditor(Action<MainWindowViewModel, EventInteractionTool, ToolContext, IHistoryService> body)
    {
        var services = App.Services!;
        var vm = services.GetRequiredService<MainWindowViewModel>();
        var state = vm.ProjectState;
        var history = services.GetRequiredService<IHistoryService>();
        var previous = (state.ActiveProject, state.ActiveArrangement, state.ActiveLevel, state.PixelsPerMs);
        var project = new ChartProject();
        var lead = new Arrangement { Name = "Lead", Levels = { new ChartLevel() } };
        project.Arrangements.Add(lead);
        var time = 0.0;
        for (var i = 0; i < 32; i++)
        {
            var bpm = i < 16 ? 120.0 : 150.0;
            project.Beats.Add(new BeatMarker { Time = time, Bpm = bpm, BeatsInMeasure = 4, NoteDenominator = 4, IsMeasure = i % 4 == 0 });
            time += 60000.0 / bpm;
        }

        state.ActiveProject = project;
        state.ActiveArrangement = lead;
        state.ActiveLevel = lead.Levels[0];
        state.PixelsPerMs = Ppm;
        history.Clear();
        var tool = services.GetServices<IEditorTool>().OfType<EventInteractionTool>().First();
        var context = new ToolContext(vm, new Viewport(), vm.ChartEditor.TrackContexts)
        {
            Track = vm.ChartEditor.TrackContexts.GetOrCreate(lead)
        };
        try { body(vm, tool, context, history); }
        finally
        {
            history.Clear();
            vm.ChartEditor.TempoLane.HoveredBeat = -1;
            vm.ChartEditor.TempoLane.HoverLine(project.Beats, -1);
            (state.ActiveProject, state.ActiveArrangement, state.ActiveLevel, state.PixelsPerMs) = previous;
        }
    }

    private sealed class Viewport : IChartViewport
    {
        public double ViewportWidth => 1600;
        public double ViewportHeight => 400;
        public double TopMargin => Ribbon.TotalHeight;
        public double BottomMargin => 40;
        public bool LeftyFlip => false;
        public bool InvertStrings => false;
        public RibbonLayout TopRibbon => Ribbon;
        public void RequestNextFrameRendering() { }
        public void SetMarquee(Rect? marquee) { }
        public void ShowContextMenu(IReadOnlyList<TimelineMenuItem> items) { }
    }
}
