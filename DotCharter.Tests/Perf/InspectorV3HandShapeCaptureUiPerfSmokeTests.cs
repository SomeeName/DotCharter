using Avalonia.Headless;
using Avalonia.Media.Imaging;
using DotCharter.Services.Editing.Selection;
using DotCharter.Presentation.Screens.Editor.InspectorV2;
using DotCharter.Tests.Perf.InspectorCapture;
using DotCharter.UI.ViewModels.Editor.Inspector;
using DotCharter.UI.Views.Editor;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.Tests.Perf;

/// <summary>
///     #1651 review captures. A hand shape selected on its own (an arpeggio on three strings, frets 18, 19 and 17) shows
///     in the v3 Sound page under "Hand shape", named, with its fingers, ghosts and frets; and the Chord library lists
///     three identical templates once. Written to <c>%TEMP%\dc-1651\</c> only when <c>DOTCHARTER_UI_SWEEP_DUMP=1</c>.
/// </summary>
[Collection("HeadlessUI")]
public sealed class InspectorV3HandShapeCaptureUiPerfSmokeTests
{
    private static readonly string Output = Path.Combine(Path.GetTempPath(), "dc-1651");

    [Theory]
    [InlineData(InspectorDock.Side, 460, 795)]
    [InlineData(InspectorDock.Bottom, 1100, 524)]
    public async Task ASelectedHandShape_ShowsUnderHandShape_AndTheLibraryListsIdenticalGripsOnce(InspectorDock dock, int width, int height) =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var services = InspectorCaptureFixture.Services;
            var state = services.GetRequiredService<ProjectState>();
            var selection = services.GetRequiredService<ISelectionService>();
            var vm = InspectorCaptureFixture.Inspector;
            var layouts = vm.SoundV2.Layouts;
            var (oldProject, oldArrangement) = (state.ActiveProject, state.ActiveArrangement);
            var restoreLayouts = InspectorCaptureFixture.KeepDockLayouts(layouts);
            var level = InspectorCaptureFixture.Seed(state);
            var arrangement = state.ActiveArrangement!;
            var view = new InspectorView { DataContext = vm };
            var window = InspectorCaptureFixture.NewWindow(width, height, view);
            try
            {
                layouts.SetDock(dock);
                layouts.Selected = layouts.Options.First(o => o.Key == "A");
                window.Show();

                // An arpeggio on strings 0 to 2 (frets 18, 19, 17) held by one hand shape past the seeded chart.
                var start = level.Notes.Max(n => n.EndPosition).BeatId + 4;
                var frets = new Dictionary<int, int> { [0] = 18, [1] = 19, [2] = 17 };
                var template = new ChordTemplate { Id = arrangement.ChordTemplates.Max(t => t.Id) + 1, Name = "Arpeggio", Frets = frets };
                ChordTemplateFingerSetter.SetSuggestedFingers(template, 6);
                arrangement.ChordTemplates.Add(template);
                var shape = new HandShape { TemplateId = template.Id, Position = new FractionalPosition(start), EndPosition = new FractionalPosition(start + 3) };
                level.HandShapes.Add(shape);
                var i = 0;
                foreach (var (s, f) in frets)
                    level.Notes.Add(new GuitarNote { StringIndex = s, Fret = f, Position = new FractionalPosition(start + i++) });

                selection.ClearSelections();
                selection.SelectedHandShapes.Add(shape);
                vm.SelectedTabIndex = 0;
                vm.Queue.Refresh();
                HeadlessSettle.Settle(window);
                Save(window, $"handshape-{dock.ToString().ToLowerInvariant()}-{width}x{height}");
                Assert.Equal(SoundKind.Chord, vm.SoundV2.Sound.Kind);
                Assert.Equal("Arpeggio", vm.SoundV2.Sound.Name);
                Assert.True(view.Bounds is { Width: > 1, Height: > 1 });

                // Three identical templates, none selected: the library shows one row.
                var a5 = arrangement.ChordTemplates.First(t => t.Id != template.Id);
                var next = arrangement.ChordTemplates.Max(t => t.Id) + 1;
                for (var c = 0; c < 2; c++)
                {
                    var copy = a5.Clone();
                    copy.Id = next + c;
                    arrangement.ChordTemplates.Add(copy);
                }

                selection.ClearSelections();
                vm.Sections.ChooseCommand.Execute(SoundSection.Library);
                vm.Library.Refresh();
                HeadlessSettle.Settle(window);
                Save(window, $"library-{dock.ToString().ToLowerInvariant()}-{width}x{height}");
                Assert.Equal(1, vm.Library.Entries.Count(e => e.Name == a5.Name));
            }
            finally
            {
                window.Close();
                selection.ClearSelections();
                restoreLayouts();
                state.ActiveProject = oldProject;
                state.ActiveArrangement = oldArrangement;
            }
        }, CancellationToken.None);

    private static void Save(Avalonia.Controls.Window window, string name)
    {
        if (Environment.GetEnvironmentVariable("DOTCHARTER_UI_SWEEP_DUMP") != "1") return;
        Directory.CreateDirectory(Output);
        using var frame = window.CaptureRenderedFrame();
        frame?.Save(Path.Combine(Output, name + ".png"), new PngBitmapEncoderOptions());
    }
}
