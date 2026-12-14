using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using DotCharter.Presentation.Screens.Editor.InspectorV2;
using DotCharter.Services.Editing.Selection;
using DotCharter.Tests.Perf.InspectorCapture;
using DotCharter.UI.Controls.InspectorV3;
using DotCharter.UI.ViewModels.Editor;
using DotCharter.UI.ViewModels.Editor.Inspector;
using DotCharter.UI.Views.Editor;
using DotCharter.UI.Views.Editor.InspectorV3;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.Tests.Perf;

/// <summary>
///     #1517, the v3 Mixer (Stems, EQ, Chart sound) and Riff library areas inside the real Inspector, on both docks over a
///     seeded chart: each shows (and the classic tab does not) while a v2 layout is picked and measures non-zero; the
///     Levels strips stand side by side on the wide bottom dock and stack on the side dock, and take the spare height
///     there; the riff detail stands beside the list on the bottom dock and under the selected line on the side dock.
/// </summary>
[Collection("HeadlessUI")]
public sealed class InspectorV3RiffMixerUiPerfSmokeTests
{
    public static TheoryData<string, InspectorDock> Areas() => new()
    {
        { "stems", InspectorDock.Bottom }, { "stems", InspectorDock.Side },
        { "eq", InspectorDock.Bottom }, { "eq", InspectorDock.Side },
        { "chart", InspectorDock.Bottom }, { "chart", InspectorDock.Side },
        { "riffs", InspectorDock.Bottom }, { "riffs", InspectorDock.Side }
    };

    [Theory]
    [MemberData(nameof(Areas))]
    public async Task EachArea_ShowsOnBothDocks_AndMeasuresNonZero(string area, InspectorDock dock) =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var services = InspectorCaptureFixture.Services;
            var state = services.GetRequiredService<ProjectState>();
            var selection = services.GetRequiredService<ISelectionService>();
            var vm = InspectorCaptureFixture.Inspector;
            var layouts = vm.SoundV2.Layouts;
            var (oldProject, oldArrangement) = (state.ActiveProject, state.ActiveArrangement);
            // Both docks' layouts come back as they were: a side layout left on A hides the classic tab row from later tests.
            var restoreLayouts = InspectorCaptureFixture.KeepDockLayouts(layouts);
            var level = InspectorCaptureFixture.Seed(state);
            var (width, height) = dock == InspectorDock.Bottom ? (600, 524) : (460, 795);
            var view = new InspectorView { DataContext = vm };
            var window = InspectorCaptureFixture.NewWindow(width, height, view);
            try
            {
                layouts.SetDock(dock);
                layouts.Selected = layouts.Options.First(o => o.Key == "A");
                window.Show();
                if (area == "riffs")
                {
                    InspectorCaptureFixture.SeedRiffs(vm, selection, level);
                    vm.SelectedTabIndex = InspectorViewModel.RiffLibraryTabIndex;
                }
                else
                {
                    vm.SelectedTabIndex = InspectorViewModel.MixerTabIndex;
                    vm.MixerSections.ChooseCommand.Execute(area switch { "stems" => MixerSection.Stems, "eq" => MixerSection.Eq, _ => MixerSection.Midi });
                }
                HeadlessSettle.Settle(window);

                var name = area == "riffs" ? "RiffsV3" : "MixerV3";
                var shown = view.GetVisualDescendants().OfType<UserControl>().Single(c => c.Name == name);
                Assert.True(shown.IsEffectivelyVisible, $"{name} is hidden on the {dock} dock");
                Assert.True(shown.Bounds is { Width: > 1, Height: > 1 }, $"{name} measured {shown.Bounds} on the {dock} dock");
                var classic = shown.GetVisualParent()!.GetVisualChildren().OfType<Control>().Where(c => !ReferenceEquals(c, shown));
                Assert.All(classic, c => Assert.False(c.IsVisible, $"the classic {c.GetType().Name} shows beside {name}"));

                if (shown is InspectorV3RiffsView riffs)
                {
                    Assert.Equal(dock == InspectorDock.Bottom, riffs.IsBeside);
                    Assert.True(riffs.Detail.IsEffectivelyVisible && riffs.Detail.Bounds is { Width: > 1, Height: > 1 },
                        $"the riff detail measured {riffs.Detail.Bounds} on the {dock} dock");
                    var preview = riffs.Detail.GetVisualDescendants().OfType<InspectorV3RiffPreview>().Single();
                    Assert.True(preview.Bounds.Height >= 92, $"the riff preview is {preview.Bounds.Height} high");
                    // The design prints the fret numbers in its muted text colour, not in each string's colour.
                    Assert.True(preview.TryFindResource("V3Muted", preview.ActualThemeVariant, out var muted));
                    Assert.Same(muted, preview.TextBrush);
                    return;
                }

                var sections = shown.GetVisualDescendants().OfType<InspectorV3Section>().Where(s => s.IsEffectivelyVisible).ToList();
                Assert.NotEmpty(sections);
                Assert.All(sections, s => Assert.True(s.Bounds is { Width: > 1, Height: > 1 }, $"{s.Name} measured {s.Bounds}"));
                if (area != "stems") return;
                // #1632: the Levels are four groups (Recording, Chart, My guitar, Master), each a head row with its fader.
                foreach (var group in new[] { "V3LevelsRecording", "V3LevelsChart", "V3LevelsGuitar", "V3LevelsMaster" })
                {
                    var panel = shown.GetVisualDescendants().OfType<StackPanel>().Single(c => c.Name == group);
                    Assert.True(panel.IsEffectivelyVisible && panel.Bounds is { Width: > 1, Height: > 1 }, $"{group} measured {panel.Bounds} on the {dock} dock");
                }
            }
            finally
            {
                window.Close();
                vm.SelectedTabIndex = 0;
                restoreLayouts();
                state.ActiveProject = oldProject;
                state.ActiveArrangement = oldArrangement;
            }
        }, CancellationToken.None);

    /// <summary>
    ///     Review finding 23: on a wide bottom dock the Chart sound sections read in the design's order down the columns
    ///     (Instrument, then Routing and Play style), and the EQ type buttons say the design's words ("Notch").
    /// </summary>
    [Fact]
    public async Task ChartSound_KeepsTheDesignsOrderAcrossColumns_AndEqTypesUseTheDesignsWords() =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var services = InspectorCaptureFixture.Services;
            var state = services.GetRequiredService<ProjectState>();
            var vm = InspectorCaptureFixture.Inspector;
            var layouts = vm.SoundV2.Layouts;
            var (oldProject, oldArrangement) = (state.ActiveProject, state.ActiveArrangement);
            // Both docks' layouts come back as they were: a side layout left on A hides the classic tab row from later tests.
            var restoreLayouts = InspectorCaptureFixture.KeepDockLayouts(layouts);
            InspectorCaptureFixture.Seed(state);
            var view = new InspectorView { DataContext = vm };
            var window = InspectorCaptureFixture.NewWindow(1000, 524, view);
            try
            {
                layouts.SetDock(InspectorDock.Bottom);
                layouts.Selected = layouts.Options.First(o => o.Key == "A");
                window.Show();
                vm.SelectedTabIndex = InspectorViewModel.MixerTabIndex;
                vm.MixerSections.ChooseCommand.Execute(MixerSection.Midi);
                HeadlessSettle.Settle(window);

                var mixer = view.GetVisualDescendants().OfType<InspectorV3MixerView>().Single();
                var flow = mixer.GetVisualDescendants().OfType<InspectorV3FlowPanel>().Single(f => f.Name == "ChartFlow");
                var sections = flow.Children.OfType<InspectorV3Section>().Where(s => s.IsVisible).ToList();
                Assert.True(sections.Count >= 3, $"only {sections.Count} chart sound sections show");
                var lefts = sections.Select(s => s.TranslatePoint(new Point(0, 0), flow)!.Value.X).ToList();
                Assert.True(lefts.Distinct().Count() > 1, "the chart sound sections stand in one column at 1000 px");
                for (var i = 1; i < sections.Count; i++)
                {
                    Assert.True(lefts[i] >= lefts[i - 1] - 0.5,
                        $"{sections[i].Name} stands left of {sections[i - 1].Name}: the columns lost the design's reading order");
                }

                vm.MixerSections.ChooseCommand.Execute(MixerSection.Eq);
                HeadlessSettle.Settle(window);
                var notch = DotCharter.Localization.LocalizationService.Instance["InspectorV3_EqType_Notch"];
                Assert.Contains(mixer.GetVisualDescendants().OfType<Button>(), b => b.IsEffectivelyVisible && Equals(b.Content, notch));
            }
            finally
            {
                window.Close();
                vm.SelectedTabIndex = 0;
                restoreLayouts();
                state.ActiveProject = oldProject;
                state.ActiveArrangement = oldArrangement;
            }
        }, CancellationToken.None);
}
