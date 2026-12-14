using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using DotCharter.Services.Editing.ChordShapes;
using DotCharter.Services.Editing.Selection;
using DotCharter.Services.Editing.Tracks;
using DotCharter.UI.Controls;
using DotCharter.UI.Editing.StemPitch;
using DotCharter.UI.Editing.Tracks;
using DotCharter.UI.ViewModels.Editor;
using DotCharter.UI.Views.Editor;

namespace DotCharter.Tests.Perf;

/// <summary>
///     #1640: the timeline with its stem pitch lane. Built, attached to a real window and laid out: the renderer
///     measures non-zero; off by default, the lane takes no height; switched on (from the lane menu's own toggle, which
///     measures non-zero) it is its own row under the tempo lane and above the note lanes, at the height the ribbon
///     keeps; with no stem on disk it says so instead of drawing a map.
/// </summary>
[Collection("HeadlessUI")]
public sealed class StemPitchLaneConstructionUiPerfSmokeTests
{
    [Fact]
    public async Task The_lane_is_toggled_from_the_lane_menu_and_lays_out_as_its_own_row() =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var (editor, state, arrangement, transport) = CreateEditor();
            var renderer = new ChartRenderer { Editor = editor, Transport = transport, Width = 900, Height = 520, PixelsPerMs = 0.1 };
            var menu = new TimelineLaneMenuView();
            var window = new Window { Width = 900, Height = 900, Content = new StackPanel { Children = { renderer, menu } } };
            window.Show();
            try
            {
                var ribbon = editor.TrackContexts.GetOrCreate(arrangement).Ribbon;
                menu.DataContext = ribbon;
                window.UpdateLayout();
                Assert.True(renderer.Bounds is { Width: > 0, Height: > 0 });
                Assert.False(renderer.TopRibbon.ShowStemPitch, "the stem pitch lane is on by default");

                var toggle = NarrowWidthLayout.Named<ToggleButton>(menu, "LaneStemPitch");
                Assert.True(toggle.Bounds is { Width: > 0, Height: > 0 }, $"the lane toggle measured {toggle.Bounds}");
                toggle.IsChecked = true;
                window.UpdateLayout();

                Assert.True(ribbon.ShowStemPitch);
                var layout = renderer.TopRibbon;
                Assert.True(layout.ShowStemPitch);
                Assert.Equal(RibbonLayout.DefaultStemPitchHeight, layout.StemPitchHeight);
                Assert.Equal(layout.TempoY + layout.TempoHeight, layout.StemPitchY, 3);
                Assert.True(layout.StemPitchY + layout.StemPitchHeight + RibbonLayout.SeparatorHeight <= renderer.TopMargin + 0.001,
                    $"the lane ends at {layout.StemPitchY + layout.StemPitchHeight}, the note lanes start at {renderer.TopMargin}");
                Assert.True(renderer.Bounds is { Width: > 0, Height: > 0 });

                ribbon.StemPitchHeight = 220;
                window.UpdateLayout();
                Assert.Equal(220, renderer.TopRibbon.StemPitchHeight);

                var lane = editor.StemPitchLane;
                lane.Update(state.ActiveProject, arrangement, state.ActiveLevel, editor.Beats, editor.HistoryRevision, editor.ProjectPath, editor.AudioFileName);
                Assert.Equal(StemPitchLaneStatus.NoStem, lane.Status);
                Assert.Contains("guitar", lane.Message(editor.Localization));
            }
            finally
            {
                window.Content = null;
                window.Close();
            }
        }, CancellationToken.None);

    private static (ChartEditorViewModel Editor, ProjectState State, Arrangement Arrangement, TransportViewModel Transport) CreateEditor()
    {
        var logger = new FakeAppLogger();
        var state = new ProjectState();
        var selection = new SelectionService();
        var history = new HistoryService(logger);
        var config = new FakeConfigurationService();

        var project = new ChartProject();
        for (var i = 0; i < 64; i++)
            project.Beats.Add(new BeatMarker { Time = i * 500.0, Bpm = 120, BeatsInMeasure = 4, NoteDenominator = 4, IsMeasure = i % 4 == 0 });

        var arrangement = new Arrangement { Name = "Lead", ArrangementType = ArrangementType.Lead };
        arrangement.Levels.Add(new ChartLevel());
        arrangement.Levels[0].Notes.Add(new GuitarNote { Position = new FractionalPosition(4), StringIndex = 2, Fret = 5 });
        project.Arrangements.Add(arrangement);
        state.ActiveProject = project;
        state.ActiveArrangement = arrangement;
        state.ActiveLevel = arrangement.Levels[0];

        var transport = new TransportViewModel(new FakeAudioPlaybackService(), state, config, FakeLocalization.KeysOnly());
        var registry = new TrackContextRegistry(state, selection);
        var editor = new ChartEditorViewModel(state, transport, history, selection, new TempoService(logger), registry,
            FakeLocalization.English(), FixedChordNamingPolicy.Default);
        return (editor, state, arrangement, transport);
    }
}
