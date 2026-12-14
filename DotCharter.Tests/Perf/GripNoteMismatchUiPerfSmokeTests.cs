using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DotCharter.Services.Editing.Selection;
using DotCharter.UI;
using DotCharter.UI.ViewModels.Editor;
using DotCharter.UI.ViewModels.Editor.Inspector;
using DotCharter.UI.Views.Editor;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.Tests.Perf;

/// <summary>
///     #1324: the Shape page's line naming the strings where the grip and the notes differ, in the REAL
///     <see cref="InspectorView" /> at the primary 530 x 370. Hidden while they agree and after a board click (which
///     moves both); a Grip cell edit alone shows it, measured non-zero and wrapping rather than cutting its text.
/// </summary>
[Collection("HeadlessUI")]
public sealed class GripNoteMismatchUiPerfSmokeTests
{
    [Fact]
    public async Task TheMismatchLine_ShowsOnlyWhileGripAndNotesDiffer_AndLaysOut() =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var services = App.Services ?? throw new InvalidOperationException("the headless app session did not boot.");
            var state = services.GetRequiredService<ProjectState>();
            var selection = services.GetRequiredService<ISelectionService>();
            var vm = services.GetRequiredService<InspectorViewModel>();
            var (project, arrangement, level, tab) = (state.ActiveProject, state.ActiveArrangement, state.ActiveLevel, vm.SelectedTabIndex);
            Window? window = null;
            try
            {
                var lead = new Arrangement { Name = "Lead", ArrangementType = ArrangementType.Lead };
                var chart = new ChartLevel();
                lead.Levels.Add(chart);
                var frets = new Dictionary<int, int> { [0] = 2, [1] = 4, [2] = 5, [3] = 5 };
                lead.ChordTemplates.Add(new ChordTemplate { Id = 0, Name = "", Frets = new(frets) });
                var chord = new Chord { Position = new(0), TemplateId = 0 };
                foreach (var (s, fret) in frets) chord.ChordNotes.Add(new ChordNote { StringIndex = s, Fret = fret });
                chart.Chords.Add(chord);
                var shape = new HandShape { TemplateId = 0, Position = new(0), EndPosition = new(2) };
                chart.HandShapes.Add(shape);
                var song = new ChartProject();
                for (var i = 0; i < 16; i++) song.Beats.Add(new BeatMarker { Time = i * 500.0, Bpm = 120, IsMeasure = i % 4 == 0 });
                song.Arrangements.Add(lead);
                state.ActiveProject = song;
                state.ActiveArrangement = lead;
                state.ActiveLevel = chart;
                vm.SelectedTabIndex = 0;

                var view = new InspectorView { DataContext = vm };
                window = new Window { Width = 530, Height = 370, Content = view };
                window.Show();
                HeadlessSettle.Settle(window);
                selection.ClearSelections();
                selection.SelectedHandShapes.Add(shape);
                HeadlessSettle.Settle(window);
                vm.Sections.ChooseCommand.Execute(SoundSection.Shape);
                HeadlessSettle.Settle(window);
                var line = Named(view, "SoundShapeGripNoteMismatch");
                Assert.False(line.IsEffectivelyVisible, "the line is hidden while grip and notes agree");

                vm.GripInspector.SetBoardString(2, 4);
                HeadlessSettle.Settle(window);
                Assert.False(line.IsEffectivelyVisible, "a board click moves note and grip together");

                vm.GripInspector.SetGripFret(1, 3);
                line.BringIntoView();
                HeadlessSettle.Settle(window);

                var at = $"530x370 ({HeadlessSessionFixture.SweptCulture})";
                Assert.True(line.IsEffectivelyVisible, $"{at}: the line shows after a grip-only edit");
                Assert.True(line.Bounds is { Width: > 1, Height: > 1 }, $"{at}: the line laid out as {line.Bounds}");
                var text = (TextBlock)Named(view, "SoundShapeGripNoteMismatchText");
                Assert.True(text.Bounds is { Width: > 1, Height: > 1 }, $"{at}: the text laid out as {text.Bounds}");
                Assert.Equal(Avalonia.Media.TextWrapping.Wrap, text.TextWrapping);
            }
            finally
            {
                selection.ClearSelections();
                vm.SelectedTabIndex = tab;
                window?.Close();
                state.ActiveProject = project;
                state.ActiveArrangement = arrangement;
                state.ActiveLevel = level;
                Dispatcher.UIThread.RunJobs();
            }
        }, CancellationToken.None);

    private static Control Named(Control root, string name) =>
        root.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c.Name == name)
        ?? throw new Xunit.Sdk.XunitException($"no control named '{name}' — repoint this test.");
}
