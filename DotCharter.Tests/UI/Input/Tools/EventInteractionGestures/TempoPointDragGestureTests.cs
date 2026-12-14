using Avalonia;
using DotCharter.Services.Editing.Selection;
using DotCharter.Services.Editing.Tracks;
using DotCharter.UI.Editing.Tempo;
using DotCharter.UI.Editing.Tracks;
using DotCharter.UI.Input.Tools.EventInteractionGestures;

namespace DotCharter.Tests.UI.Input.Tools.EventInteractionGestures;

/// <summary>
///     #1488: the tempo lane. Its open and closed heights, where its dots are hit, and the dot drag: the tempo changes,
///     the beats move live, anchors hold, and the release is one undo step.
/// </summary>
public sealed class TempoPointDragGestureTests
{
    private static RibbonLayout Open => new(RibbonLanes.All | RibbonLanes.Tempo | RibbonLanes.TempoOpen);

    /// <summary>Eight 4/4 bars at 120 BPM, a change to 150 on beat 16, and an anchor on beat 24.</summary>
    private static (ChartProject Project, TrackEditorContext Track, HistoryService History) Rig()
    {
        var project = new ChartProject();
        var time = 0.0;
        for (var i = 0; i < 32; i++)
        {
            var bpm = i < 16 ? 120.0 : 150.0;
            project.Beats.Add(new BeatMarker
            {
                Time = time, Bpm = bpm, BeatsInMeasure = 4, NoteDenominator = 4, IsMeasure = i % 4 == 0, IsAnchor = i == 24
            });
            time += 60000.0 / bpm;
        }

        var arrangement = new Arrangement { Name = "Lead" };
        arrangement.Levels.Add(new ChartLevel { DifficultyIndex = 0 });
        project.Arrangements.Add(arrangement);
        var track = new TrackEditorContext(arrangement, new SelectionService()) { Project = project };
        return (project, track, new HistoryService(new FakeAppLogger()));
    }

    [Fact]
    public void The_lane_sits_under_the_measure_band_and_closes_to_a_strip()
    {
        var without = new RibbonLayout(RibbonLanes.All);
        var closed = new RibbonLayout(RibbonLanes.All | RibbonLanes.Tempo);

        Assert.Equal(without.MetadataY + without.Band, Open.TempoY);
        Assert.Equal(RibbonLayout.TempoLaneHeight, Open.TotalHeight - without.TotalHeight);
        Assert.Equal(RibbonLayout.TempoStripHeight, closed.TotalHeight - without.TotalHeight);
        Assert.True(Open.TempoLaneOpen);
        Assert.False(closed.TempoLaneOpen);
        Assert.True(closed.IsInTempoLane(closed.TempoY + 5));
        Assert.False(closed.IsInTempoLane(closed.TempoY + RibbonLayout.TempoStripHeight + 1));
        Assert.False(without.ShowTempoLane);
    }

    [Fact]
    public void A_press_on_a_dot_finds_its_point_and_a_press_beside_it_finds_none()
    {
        var (project, _, _) = Rig();
        var lane = new TempoLane();
        const double zoom = 0.1;
        lane.Geometry.Build(project.Beats, 0, zoom, 1600, Open, text => text.Length * 7f, "Tempo",
            lane.SongRange(project.Beats, 0));
        var g = lane.Geometry;
        var x16 = (float)(project.Beats[16].Time * zoom);

        Assert.Equal(16, lane.DotAt(new Point(x16 + 2, g.YOf(150) + 2)));
        Assert.Equal(-1, lane.DotAt(new Point(x16 + 20, g.YOf(150))));
        Assert.Equal(-1, lane.DotAt(new Point(project.Beats[8].Time * zoom, g.YOf(120))));
        Assert.True(g.YOf(150) < g.YOf(120));
    }

    [Fact]
    public void Dragging_a_dot_up_raises_its_tempo_moves_the_beats_live_holds_the_anchor_and_is_one_undo_step()
    {
        var (project, track, history) = Rig();
        var before = project.Beats.Select(b => (b.Time, b.Bpm)).ToList();
        var lane = new TempoLane();
        var gesture = new TempoPointDragGesture(history, new FakeConfigurationService(), new FakeAppLogger());

        gesture.Start(track, lane, 0, new Point(100, 40), bpmPerPixel: 1);
        Assert.Equal(0, lane.DraggedBeat);
        gesture.Preview(140);

        Assert.Equal(140, project.Beats[0].Bpm, 9);
        Assert.True(project.Beats[1].Time < before[1].Time);
        Assert.Equal(before[24].Time, project.Beats[24].Time, 9);
        for (var i = 24; i < 32; i++) Assert.Equal(before[i], (project.Beats[i].Time, project.Beats[i].Bpm));

        gesture.CommitTo(() => { });

        Assert.Equal(-1, lane.DraggedBeat);
        Assert.False(gesture.IsActive);
        Assert.Equal(140, project.Beats[0].Bpm, 9);
        history.Undo();
        Assert.Equal(before, project.Beats.Select(b => (b.Time, b.Bpm)).ToList());
    }

    [Fact]
    public void A_click_without_a_move_changes_nothing()
    {
        var (project, track, history) = Rig();
        var before = project.Beats.Select(b => (b.Time, b.Bpm)).ToList();
        var gesture = new TempoPointDragGesture(history, new FakeConfigurationService(), new FakeAppLogger());

        gesture.Start(track, new TempoLane(), 16, new Point(100, 40), bpmPerPixel: 1);
        gesture.CommitTo(() => { });

        Assert.Equal(before, project.Beats.Select(b => (b.Time, b.Bpm)).ToList());
        Assert.False(history.CanUndo);
    }
}
