using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DotCharter.Presentation.Contracts.Dialogs;
using DotCharter.Presentation.Dialogs;
using DotCharter.Presentation.Screens.Dialogs;
using DotCharter.UI.Controls;
using DotCharter.UI.Views.Shell;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.Tests.Perf;

/// <summary>
///     removing a gear piece from a Rocksmith tone through the real picker must take it out of the project.
/// </summary>
[Collection("HeadlessUI")]
public sealed class ToneDesignerGearRemoveUiPerfSmokeTests
{
    [Theory]
    [InlineData("type-empty-enter")]
    [InlineData("click-empty-row")]
    [InlineData("type-empty-click-row")]
    public async Task PickingEmpty_InTheRackSlot_RemovesTheReverbFromTheProject(string gesture) =>
        await InThePicker((window, box, slot, project, host) =>
        {
            Remove(window, box, gesture, slot.Options[0].DisplayName);

            Assert.False(slot.HasGear, $"the slot still holds {slot.SelectedOption.DisplayName}");
            Assert.DoesNotContain("Rack_StudioPlate", project.ToneDefinitions[0].Json, StringComparison.Ordinal);
            host.CloseTop();
            Settle(window);
            Assert.DoesNotContain("Rack_StudioPlate", project.ToneDefinitions[0].Json, StringComparison.Ordinal);
        });

    /// <summary>A press on a row that is dragged off it before the release picks nothing.</summary>
    [Fact]
    public async Task PressOnTheEmptyRow_DraggedOffBeforeRelease_KeepsTheReverb() =>
        await InThePicker((window, box, slot, project, host) =>
        {
            var row = OpenListRow(window, box);
            var point = row.TranslatePoint(new Point(10, row.Bounds.Height / 2), window)!.Value;
            window.MouseDown(point, MouseButton.Left);
            var away = new Point(window.Bounds.Width - 2, window.Bounds.Height - 2);
            window.MouseMove(away);
            window.MouseUp(away, MouseButton.Left);
            Settle(window);

            Assert.True(slot.HasGear, "a press dragged off the row still removed the reverb");
            Assert.Contains("Rack_StudioPlate", project.ToneDefinitions[0].Json, StringComparison.Ordinal);
            host.CloseTop();
            Settle(window);
            Assert.Contains("Rack_StudioPlate", project.ToneDefinitions[0].Json, StringComparison.Ordinal);
        });

    private static async Task InThePicker(Action<Window, DeferredChoiceBox, ToneGearSlot, ChartProject, DialogHost> act) =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var project = Presentation.Dialogs.ToneDesignerGearRemoveTests.RocksmithToneProject();
            var services = new ServiceCollection();
            services.AddSingleton<DialogsSlot>();
            services.AddScoped<IToneDesignerScreen>(_ => SurfaceShowRewarmUiPerfSmokeTests.ToneDesigner(project));
            using var provider = services.BuildServiceProvider();
            SurfaceShowRewarmUiPerfSmokeTests.WithDialogHost(provider, (host, window) =>
            {
                _ = host.ShowAsync<IToneDesignerScreen, bool>();
                Settle(window);
                var view = host.OpenViews[^1];
                var vm = Assert.IsType<ToneDesignerViewModel>(view.DataContext);
                var slot = vm.Editor.GearSlots.Single(s => s.SelectedOption.Gear?.Key == "Rack_StudioPlate");
                vm.Editor.SelectedGearSlot = slot;
                Settle(window);

                var picker = view.GetVisualDescendants().OfType<DeferredChoiceBox>().Single(c => c.IsEffectivelyVisible);
                Assert.True(picker.Bounds.Width > 1 && picker.Bounds.Height > 1, $"the picker laid out {picker.Bounds}");
                var point = picker.TranslatePoint(new Point(20, picker.Bounds.Height / 2), window)!.Value;
                window.MouseDown(point, MouseButton.Left);
                window.MouseUp(point, MouseButton.Left);
                Settle(window);
                Assert.True(picker.IsOpen, "the click did not open the list");
                act(window, picker, slot, project, host);
            });
        }, CancellationToken.None);

    private static ListBoxItem OpenListRow(Window window, DeferredChoiceBox picker)
    {
        picker.List!.ScrollIntoView(0);
        Settle(window);
        return picker.List.GetVisualDescendants().OfType<ListBoxItem>()
            .First(i => i.DataContext is ChoiceRow { Choice: ToneGearOption { Gear: null } });
    }

    private static void Click(Window window, ListBoxItem row)
    {
        var point = row.TranslatePoint(new Point(10, row.Bounds.Height / 2), window)!.Value;
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
    }

    private static void Remove(Window window, DeferredChoiceBox picker, string gesture, string emptyName)
    {
        if (gesture != "click-empty-row") window.KeyTextInput(emptyName);
        Settle(window);
        if (gesture == "type-empty-enter") window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        else Click(window, OpenListRow(window, picker));
        Settle(window);
    }

    private static void Settle(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
    }
}
