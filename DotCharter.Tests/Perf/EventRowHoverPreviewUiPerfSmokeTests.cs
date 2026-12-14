using Avalonia;
using Avalonia.Input;
using DotCharter.Tests.UI.Input.Tools;
using DotCharter.UI;
using DotCharter.UI.Controls;
using DotCharter.UI.Editing.Tracks;
using DotCharter.UI.Input;
using DotCharter.UI.Input.Tools;
using DotCharter.UI.ViewModels.Shell;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.Tests.Perf;

/// <summary>
///     Hovering an empty spot on a timeline event row shows a ghost of what a click there would add.
///     Moves the pointer over every row through the real <see cref="ToolCoordinator" /> and
///     event tool from the booted app, then draws the preview the renderer reads through the real layer.
/// </summary>
[Collection("HeadlessUI")]
public sealed class EventRowHoverPreviewUiPerfSmokeTests
{
    private const RibbonLanes Lanes = RibbonLanes.Tones | RibbonLanes.Sections | RibbonLanes.Phrases |
                                      RibbonLanes.Lyrics | RibbonLanes.MeasureMetadata | RibbonLanes.Showlights |
                                      RibbonLanes.Links;

    [Fact]
    public Task HoveringEachRow_ThroughTheCoordinator_DrawsItsGhostOnThatRow() =>
        HeadlessSessionFixture.Dispatch(() => WithEditor(vm =>
        {
            using var scope = App.Services!.CreateScope();
            var tools = scope.ServiceProvider.GetServices<IEditorTool>().ToList();
            var history = scope.ServiceProvider.GetRequiredService<IHistoryService>();
            var viewport = new Viewport(new RibbonLayout(Lanes));
            var ribbon = viewport.TopRibbon;
            foreach (var (row, rowY) in new[]
                     {
                         (EventRow.Tone, ribbon.ToneY), (EventRow.Section, ribbon.SectionY),
                         (EventRow.Phrase, ribbon.PhraseY), (EventRow.Lyric, ribbon.LyricY),
                         (EventRow.Showlight, ribbon.ShowlightY), (EventRow.Link, ribbon.LinkY),
                         (EventRow.None, ribbon.MetadataY)
                     })
            {
                // A fresh coordinator per row: its move throttle would drop a second move this soon.
                var coordinator = new ToolCoordinator(vm, viewport, vm.ChartEditor.TrackContexts, tools, history);
                var p = new Point(200, rowY + ribbon.RowPitch / 2);
                var props = new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.Other);
                coordinator.HandlePointerMoved(new PointerEventArgs(InputElement.PointerMovedEvent, null,
                    new Pointer(1, PointerType.Mouse, true), null, p, 0, props, KeyModifiers.None), p, props);

                var previews = vm.ChartEditor.PreviewEventPoints;
                if (RowHoverGhost.LabelKey(row) is not { } key)
                {
                    // LINKS and the measures band: a click there adds nothing, so no ghost promises it.
                    Assert.Empty(previews);
                    continue;
                }

                var ghost = Assert.Single(previews);
                Assert.Equal(row, RowHoverGhost.RowOf(ghost.Events));
                Assert.Equal(vm.ChartEditor.Localization[key], ghost.Section);
                Assert.Equal(vm.ChartEditor.SnapToGrid(vm.ChartEditor.TimelineView.LastPointerTimeMs), ghost.Position);
                // Drawn at a time inside the test frame, with the tool's own row tag and label.
                var onScreen = new EventPoint
                {
                    Position = new FractionalPosition(4), Section = ghost.Section, Events = ghost.Events
                };
                Assert.Equal([row], RowHoverGhostTests.DrawnRows(ribbon, onScreen));
            }
        }), CancellationToken.None);

    private static void WithEditor(Action<MainWindowViewModel> body)
    {
        var services = App.Services!;
        var vm = services.GetRequiredService<MainWindowViewModel>();
        var state = vm.ProjectState;
        var previous = state.ActiveProject;
        var arrangement = state.ActiveArrangement;
        var level = state.ActiveLevel;
        var project = new ChartProject();
        var lead = new Arrangement { Name = "Lead", ToneBase = "Clean", Levels = { new ChartLevel() } };
        project.Arrangements.Add(lead);
        for (var i = 0; i < 32; i++) project.Beats.Add(new BeatMarker { Time = i * 500, Bpm = 120 });
        state.ActiveProject = project;
        state.ActiveArrangement = lead;
        state.ActiveLevel = lead.Levels[0];
        state.PixelsPerMs = 0.2;
        vm.ChartEditor.Selection.ClearAll();
        try { body(vm); }
        finally
        {
            vm.ChartEditor.Selection.ClearAll();
            state.ActiveProject = previous;
            state.ActiveArrangement = arrangement;
            state.ActiveLevel = level;
        }
    }

    private sealed class Viewport(RibbonLayout ribbon) : IChartViewport
    {
        public double ViewportWidth => 1200;
        public double ViewportHeight => 500;
        public double TopMargin => ribbon.TotalHeight;
        public double BottomMargin => 40;
        public bool LeftyFlip => false;
        public bool InvertStrings => false;
        public RibbonLayout TopRibbon => ribbon;
        public void RequestNextFrameRendering() { }
        public void SetMarquee(Rect? marquee) { }
        public void ShowContextMenu(IReadOnlyList<TimelineMenuItem> items) { }
    }
}
