using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using DotCharter.Presentation.Screens.Editor.InspectorV2;
using DotCharter.Tests.Perf.InspectorCapture;
using DotCharter.UI.ViewModels.Editor;
using DotCharter.UI.ViewModels.Editor.Inspector;
using DotCharter.UI.Views.Editor;
using DotCharter.UI.Views.Editor.InspectorV3;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.Tests.Perf;

/// <summary>
///     #1631, the Inspector Mixer's Stems &gt; Levels list in the real view: no row has a reset button any more, the list
///     measures non-zero, every fader moves above and below 0 dB with its label following, and a double-click on a fader
///     (or its dB label) puts it back to 0 dB. With <c>DOTCHARTER_UI_SWEEP_DUMP=1</c> the list is written to
///     <c>%TEMP%\dc-1631\</c>.
/// </summary>
[Collection("HeadlessUI")]
public sealed class MixerLevelFadersUiPerfSmokeTests
{
    [Theory]
    [InlineData(1040, 900)]
    [InlineData(320, 795)]
    public async Task TheLevelsList_HasNoRowReset_AndEveryFaderBoostsCutsAndResets(double width, double height) =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var services = InspectorCaptureFixture.Services;
            var state = services.GetRequiredService<ProjectState>();
            var selection = services.GetRequiredService<DotCharter.Services.Editing.Selection.ISelectionService>();
            var vm = InspectorCaptureFixture.Inspector;
            var layouts = vm.SoundV2.Layouts;
            var (oldProject, oldArrangement) = (state.ActiveProject, state.ActiveArrangement);
            var restoreLayouts = InspectorCaptureFixture.KeepDockLayouts(layouts);
            InspectorCaptureFixture.Seed(state);
            var view = new InspectorView { DataContext = vm };
            var window = InspectorCaptureFixture.NewWindow(width, height, view);
            try
            {
                layouts.SetDock(width > 600 ? InspectorDock.Bottom : InspectorDock.Side);
                layouts.Selected = layouts.Options.First(o => o.Key == "A");
                window.Show();
                HeadlessSettle.Settle(window);
                selection.ClearSelections();
                vm.SelectedTabIndex = InspectorViewModel.MixerTabIndex;
                vm.MixerSections.ChooseCommand.Execute(MixerSection.Stems);
                HeadlessSettle.Settle(window);

                var mixer = view.GetVisualDescendants().OfType<InspectorV3MixerView>().Single(v => v.IsEffectivelyVisible);
                var list = mixer.GetVisualDescendants().OfType<Control>().Single(c => c.Name == "V3LevelGroups" && c.IsEffectivelyVisible);
                Assert.True(list.Bounds.Width > 0 && list.Bounds.Height > 0, "the Levels list measured zero");

                Assert.DoesNotContain(mixer.GetVisualDescendants().OfType<Button>(), b => b.Name is "V3StripReset" or "V3StripResetNarrow");

                var sliders = list.GetVisualDescendants().OfType<Slider>().Where(s => s.IsEffectivelyVisible).ToList();
                Assert.True(sliders.Count >= 3, $"only {sliders.Count} faders");
                foreach (var slider in sliders)
                {
                    slider.BringIntoView();
                    HeadlessSettle.Settle(window);
                    var channel = (MixerV3Channel)slider.DataContext!;
                    slider.Value = MixerV3Channel.DbToPosition(4);
                    Assert.Equal(MixerV3ViewModel.SignedDb(4), channel.DbText);
                    slider.Value = MixerV3Channel.DbToPosition(-9);
                    Assert.Equal(MixerV3ViewModel.SignedDb(-9), channel.DbText);
                    slider.Value = MixerV3Channel.DbToPosition(0) + 0.1;
                    Assert.NotEqual(MixerV3ViewModel.SignedDb(0), channel.DbText);

                    DoubleClick(window, slider);
                    Assert.Equal(MixerV3ViewModel.SignedDb(0), channel.DbText);
                    Assert.Equal(MixerV3Channel.ZeroDbPosition, slider.Value, 6);
                }

                var label = list.GetVisualDescendants().OfType<TextBlock>().First(t => t.Name == "V3StripDb" && t.IsEffectivelyVisible);
                var owner = (MixerV3Channel)label.DataContext!;
                owner.Position = MixerV3Channel.DbToPosition(3);
                // The label's text grew ("+3.0 dB"): wait for that layout, and bring it into view, before aiming at its middle.
                // Aiming at the old bounds sometimes hit beside the label on the narrow dock (#1632).
                HeadlessSettle.Settle(window);
                label.BringIntoView();
                HeadlessSettle.Settle(window);
                Assert.Equal(MixerV3ViewModel.SignedDb(3), label.Text);
                DoubleClick(window, label);
                Assert.Equal(MixerV3ViewModel.SignedDb(0), owner.DbText);

                if (Environment.GetEnvironmentVariable("DOTCHARTER_UI_SWEEP_DUMP") == "1")
                {
                    var dir = Path.Combine(Path.GetTempPath(), "dc-1631");
                    Directory.CreateDirectory(dir);
                    using var frame = window.CaptureRenderedFrame();
                    frame?.Save(Path.Combine(dir, $"levels-{width:0}.png"), new PngBitmapEncoderOptions());
                }
            }
            finally
            {
                window.Close();
                selection.ClearSelections();
                vm.SelectedTabIndex = 0;
                restoreLayouts();
                state.ActiveProject = oldProject;
                state.ActiveArrangement = oldArrangement;
            }
        }, CancellationToken.None);

    private static void DoubleClick(Window window, Control target)
    {
        var center = target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), window)!.Value;
        for (var i = 0; i < 2; i++)
        {
            window.MouseDown(center, MouseButton.Left);
            window.MouseUp(center, MouseButton.Left);
        }

        HeadlessSettle.Settle(window);
    }
}
