using Avalonia;
using DotCharter.Rendering.Timeline2D;
using DotCharter.Services.Editing.Selection;
using DotCharter.Services.Editing.Tracks;
using DotCharter.UI.Controls.Layers;
using DotCharter.UI.Editing.Tempo;
using DotCharter.UI.Editing.Tracks;
using DotCharter.UI.ViewModels.Editor;
using DotCharter.Services.Editing.ChordShapes;

namespace DotCharter.Tests.UI.Editing.Tempo;

/// <summary>
///     #1507: the tempo lane's layout, on a tempo map shaped like the one the owner reported (a fast count-in bar, 165 BPM
///     with 167.16 in bar 7 and 164.46 in bar 8, a drop to 145 later). Each fact is one fault the first version shipped:
///     bars 7 and 8 drawn at the same height, a missing dot, the chip and the labels on the bar row or on the line, the
///     scale moving while scrolling, and lane drawing over the highway.
/// </summary>
public sealed class TempoLaneGeometryTests
{
    private const double Zoom = 0.1;
    private const float Width = 1600;
    private const int BeatsPerBar = 4;

    private static readonly RibbonLayout Open = new(RibbonLanes.All | RibbonLanes.Tempo | RibbonLanes.TempoOpen);
    private static readonly RibbonLayout Closed = new(RibbonLanes.All | RibbonLanes.Tempo);

    [Fact]
    public void Bar_7_at_167_16_is_drawn_higher_than_bar_8_at_164_46_by_their_tempo_difference()
    {
        var beats = Song();
        var g = Build(beats, Bar(beats, 5));

        var y7 = CurveYAt(g, MidBar(beats, 7));
        var y8 = CurveYAt(g, MidBar(beats, 8));

        Assert.Equal(g.YOf(167.16), y7, 1);
        Assert.Equal(g.YOf(164.46), y8, 1);
        var pixelsPerBpm = (g.PlotBottom - g.PlotTop) / (g.Range.High - g.Range.Low);
        Assert.Equal((167.16 - 164.46) * pixelsPerBpm, y8 - y7, 1);
        Assert.True(y8 - y7 >= 2, $"bars 7 and 8 are only {y8 - y7:0.##} px apart");
    }

    [Fact]
    public void Every_tempo_change_on_screen_has_exactly_one_dot_and_the_song_start_has_one()
    {
        var beats = Song();
        foreach (var startBar in new[] { 1, 5, 54 })
        {
            var start = Bar(beats, startBar);
            var g = Build(beats, start);
            var expected = TempoPoints.Find(beats)
                .Select(p => p.Beat)
                .Where(b => X(beats[b].Time, start) is >= 0 and <= Width)
                .ToList();
            var dots = Enumerable.Range(0, g.DotCount).Select(i => g.Dot(i).Beat).ToList();

            Assert.NotEmpty(expected);
            Assert.Equal(expected, dots);
        }

        Assert.Equal(0, Build(beats, 0).Dot(0).Beat);
    }

    [Fact]
    public void The_chip_and_the_labels_sit_inside_the_lane_clear_of_the_bar_row_the_line_the_dots_and_each_other()
    {
        var beats = Song();
        foreach (var startBar in new[] { 1, 5, 30, 54 })
        {
            var g = Build(beats, Bar(beats, startBar));
            var barRowBottom = Open.MetadataY + Open.Band;
            Assert.True(g.Top >= barRowBottom - 0.001, $"the lane starts at {g.Top}, inside the bar row ending at {barRowBottom}");
            Assert.True(g.LabelCount > 0);

            var boxes = new List<Rect> { g.Chip };
            for (var i = 0; i < g.LabelCount; i++) boxes.Add(g.Label(i).Box);
            foreach (var box in boxes)
            {
                Assert.True(box.Top >= g.Top && box.Bottom <= g.Top + g.Height, $"{box} leaves the lane");
                Assert.True(box.Top >= barRowBottom, $"{box} reaches into the bar row");
            }

            for (var i = 0; i < g.LabelCount; i++)
            {
                var box = g.Label(i).Box;
                Assert.False(g.CurveHits(box), $"label '{g.Label(i).Text}' at bar {startBar} sits on the line");
                Assert.False(box.Intersects(g.Chip), $"label '{g.Label(i).Text}' overlaps the chip");
                for (var d = 0; d < g.DotCount; d++)
                {
                    var dot = g.Dot(d);
                    var r = TempoLaneGeometry.DotRadius;
                    Assert.False(box.Intersects(new Rect(dot.X - r, dot.Y - r, r * 2, r * 2)), $"label '{g.Label(i).Text}' covers a dot");
                }

                for (var j = i + 1; j < g.LabelCount; j++)
                    Assert.False(box.Intersects(g.Label(j).Box), $"labels '{g.Label(i).Text}' and '{g.Label(j).Text}' overlap");
            }
        }
    }

    [Fact]
    public void The_curve_keeps_clear_of_the_lane_edges()
    {
        var beats = Song();
        foreach (var startBar in new[] { 1, 5, 30, 54, 70 })
        {
            var g = Build(beats, Bar(beats, startBar));
            for (var k = 0; k < g.CurveCount; k++)
                Assert.InRange(g.CurveY(k), g.Top + 6, g.Top + g.Height - 6);
        }
    }

    [Fact]
    public void One_scale_serves_the_whole_song_and_a_count_in_bar_does_not_flatten_it()
    {
        var beats = Song();
        var ranges = new[] { 1, 5, 30, 54, 70 }.Select(bar => Build(beats, Bar(beats, bar)).Range).Distinct().ToList();

        var range = Assert.Single(ranges);
        Assert.True(range.Low < 145 && range.High > 167.16, $"{range} leaves out a tempo the song plays at");
        Assert.True(range.High < 200, $"{range} stretches to the count-in bar");
    }

    [Fact]
    public void The_closed_strip_shows_the_same_chip_as_the_open_lane()
    {
        var beats = Song();
        var open = Build(beats, 0);
        var closed = Build(beats, 0, Closed);

        Assert.False(closed.IsOpen);
        Assert.Equal(open.Chip.Size, closed.Chip.Size);
        Assert.True(closed.Chip.Top >= closed.Top && closed.Chip.Bottom <= closed.Top + closed.Height);
        Assert.Equal(TempoLaneGeometry.ChipHeight, closed.Chip.Height);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Nothing_the_lane_draws_reaches_the_bar_row_or_the_highway(bool open)
    {
        var ribbon = open ? Open : Closed;
        var editor = Editor(Song());
        var batcher = new TimelineBatcher();
        var rc = new ChartRenderContext
        {
            Width = Width,
            Height = 500,
            CurrentZoom = Zoom,
            ViewStartMs = Bar(editor.Beats, 5),
            ViewEndMs = Bar(editor.Beats, 5) + Width / Zoom,
            TopMargin = ribbon.TotalHeight,
            StringCount = 6,
            DrawLabels = true,
            RendererPixelsPerMs = Zoom,
            Ribbon = ribbon,
            Editor = editor
        };

        new TempoLaneLayer().Render(batcher, rc);
        batcher.FinalizeFrame();

        Assert.True(batcher.SolidVertexCount + batcher.GeneralVertexCount > 0);
        var top = ribbon.TempoY - 0.5f;
        var bottom = ribbon.TempoY + ribbon.TempoHeight + 0.5f;
        Assert.True(bottom <= ribbon.TotalHeight, "the lane itself ends below the ribbon");
        for (var v = 0; v < batcher.SolidVertexCount; v++)
            Assert.InRange(batcher.SolidBuffer[v * 6 + 1], top, bottom);
        for (var v = 0; v < batcher.GeneralVertexCount; v++)
            Assert.InRange(batcher.GeneralBuffer[v * 9 + 1], top, bottom);
    }

    private static TempoLaneGeometry Build(List<BeatMarker> beats, double startMs, RibbonLayout? ribbon = null)
    {
        var g = new TempoLaneGeometry();
        g.Build(beats, startMs, Zoom, Width, ribbon ?? Open, text => text.Length * 7f, "Tempo", TempoLaneGeometry.SongScaleOf(beats));
        return g;
    }

    // The curve's height where it crosses x, read off its drawn segments.
    private static float CurveYAt(TempoLaneGeometry g, float x)
    {
        for (var k = 0; k + 1 < g.CurveCount; k++)
        {
            float x0 = g.CurveX(k), x1 = g.CurveX(k + 1);
            if (x1 - x0 < 0.01f || x < x0 || x > x1) continue;
            return g.CurveY(k) + (g.CurveY(k + 1) - g.CurveY(k)) * (x - x0) / (x1 - x0);
        }

        throw new InvalidOperationException($"the curve does not cross x={x}");
    }

    private static float X(double ms, double startMs) => (float)((ms - startMs) * Zoom);
    private static double Bar(IReadOnlyList<BeatMarker> beats, int bar) => beats[(bar - 1) * BeatsPerBar].Time;

    private static float MidBar(IReadOnlyList<BeatMarker> beats, int bar) =>
        X((Bar(beats, bar) + Bar(beats, bar + 1)) / 2, Bar(beats, 5));

    // Bar 1 is a count-in at 282.65; bars 2-54 at 165 except 167.16 in bar 7 and 164.46 in bar 8; 145 from bar 55 to
    // bar 71; 165 again from bar 72 to bar 80.
    private static List<BeatMarker> Song()
    {
        var beats = new List<BeatMarker>();
        var time = 0.0;
        for (var bar = 1; bar <= 80; bar++)
        {
            var bpm = bar switch
            {
                1 => 282.65,
                7 => 167.16,
                8 => 164.46,
                >= 55 and < 72 => 145.0,
                _ => 165.0
            };
            for (var b = 0; b < BeatsPerBar; b++)
            {
                beats.Add(new BeatMarker { Time = time, Bpm = bpm, BeatsInMeasure = BeatsPerBar, NoteDenominator = 4, IsMeasure = b == 0 });
                time += 60000.0 / bpm;
            }
        }

        return beats;
    }

    private static ChartEditorViewModel Editor(List<BeatMarker> beats)
    {
        var logger = new FakeAppLogger();
        var state = new ProjectState();
        var selection = new SelectionService();
        var project = new ChartProject();
        foreach (var beat in beats) project.Beats.Add(beat);
        var arrangement = new Arrangement { Name = "Lead", ArrangementType = ArrangementType.Lead };
        arrangement.Levels.Add(new ChartLevel());
        project.Arrangements.Add(arrangement);
        state.ActiveProject = project;
        state.ActiveArrangement = arrangement;
        state.ActiveLevel = arrangement.Levels[0];
        var transport = new TransportViewModel(new FakeAudioPlaybackService(), state, new FakeConfigurationService(),
            FakeLocalization.KeysOnly());
        return new ChartEditorViewModel(state, transport, new HistoryService(logger), selection, new TempoService(logger),
            new TrackContextRegistry(state, selection), FakeLocalization.English(), FixedChordNamingPolicy.Default);
    }
}
