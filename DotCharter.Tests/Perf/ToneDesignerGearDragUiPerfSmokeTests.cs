using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DotCharter.Presentation.Contracts.Dialogs;
using DotCharter.Presentation.Dialogs;
using DotCharter.Presentation.Screens.Dialogs;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.Tests.Perf;

/// <summary>#1143: moving gear between the Tone designer's slots with the mouse and with the keyboard.</summary>
[Collection("HeadlessUI")]
public sealed class ToneDesignerGearDragUiPerfSmokeTests
{
    [Fact]
    public async Task DraggingAPedal_OntoAnotherPedalSlot_MovesIt_AndAClickStillOpensTheRow() =>
        await InDesigner((list, window, vm) =>
        {
            var from = SlotOf(vm, "Pedal_EQ5");
            var to = vm.Editor.GearSlots.First(s => !s.HasGear && vm.Editor.CanMoveGear(from, s));
            FoldTheTopRows(list, window, vm);
            var start = Head(list, window, from);
            window.MouseMove(start);
            window.MouseDown(start, MouseButton.Left);
            window.MouseUp(start, MouseButton.Left);
            Settle(window);
            Assert.Same(from, vm.Editor.SelectedGearSlot);

            FoldTheTopRows(list, window, vm);
            var target = Drag(list, window, from, to);
            Assert.Contains("GearDropOk", target.Classes);
            window.MouseUp(Head(list, window, to), MouseButton.Left);
            Settle(window);

            Assert.Equal("Pedal_EQ5", to.SelectedOption.Gear?.Key);
            Assert.False(from.HasGear);
            Assert.Same(to, vm.Editor.SelectedGearSlot);
            AssertNoMarks(list);
        });

    [Fact]
    public async Task DraggingAPedal_OntoTheAmp_IsMarkedAndRefused_AndEscapeCancels() =>
        await InDesigner((list, window, vm) =>
        {
            var from = SlotOf(vm, "Pedal_EQ5");
            var amp = SlotOf(vm, "Amp_MarshallDSL100H");
            FoldTheTopRows(list, window, vm);
            var target = Drag(list, window, from, amp);
            Assert.Contains("GearDropNo", target.Classes);
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            window.MouseUp(Head(list, window, amp), MouseButton.Left);
            Settle(window);
            Assert.Equal("", vm.Editor.GearMoveNote);
            Assert.True(list.IsEffectivelyVisible, "Escape closed the dialog, not the drag");
            AssertNoMarks(list);

            Drag(list, window, from, amp);
            window.MouseUp(Head(list, window, amp), MouseButton.Left);
            Settle(window);
            Assert.Equal("Pedal_EQ5", from.SelectedOption.Gear?.Key);
            var note = window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "GearMoveNote");
            Assert.True(note.IsEffectivelyVisible && note.Bounds.Width > 1, "the refusal is not shown");
            Assert.Equal(vm.Editor.GearMoveNote, note.Text);
        });

    [Fact]
    public async Task AltDown_MovesTheGear_AndKeepsTheFocusOnIt() =>
        await InDesigner((list, window, vm) =>
        {
            var from = SlotOf(vm, "Pedal_EQ5");
            vm.Editor.SelectedGearSlot = from;
            Settle(window);
            Assert.True(list.ContainerFromItem(from)!.Focus(), "the gear row takes no focus");
            window.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.Alt);
            Settle(window);

            var now = SlotOf(vm, "Pedal_EQ5");
            Assert.NotSame(from, now);
            Assert.Same(now, vm.Editor.SelectedGearSlot);
            Assert.Same(list.ContainerFromItem(now), window.FocusManager?.GetFocusedElement());
        });

    private static ToneGearSlot SlotOf(ToneDesignerViewModel vm, string gearKey) =>
        vm.Editor.GearSlots.Single(s => s.SelectedOption.Gear?.Key == gearKey);

    private static void AssertNoMarks(ListBox list) =>
        Assert.DoesNotContain(list.GetRealizedContainers(), c => c.Classes.Any(n => n.StartsWith("GearDr", StringComparison.Ordinal)));

    /// <summary>Opens the last row, so the amp and the pre-pedals are one-line rows inside the viewport.</summary>
    private static void FoldTheTopRows(ListBox list, Window window, ToneDesignerViewModel vm)
    {
        vm.Editor.SelectedGearSlot = vm.Editor.GearSlots[^1];
        Settle(window);
        list.Scroll!.Offset = default;
        Settle(window);
    }

    private static Control Drag(ListBox list, Window window, ToneGearSlot from, ToneGearSlot to)
    {
        var start = Head(list, window, from);
        window.MouseMove(start);
        window.MouseDown(start, MouseButton.Left);
        window.MouseMove(start + new Point(0, 10));
        window.MouseMove(Head(list, window, to));
        Settle(window);
        return list.ContainerFromItem(to)!;
    }

    private static Point Head(ListBox list, Window window, ToneGearSlot slot)
    {
        var row = Assert.IsType<ListBoxItem>(list.ContainerFromItem(slot));
        var head = row.GetVisualDescendants().OfType<Grid>().Single(g => g.Classes.Contains("GearRowHead"));
        Assert.True(head.Bounds is { Width: > 1, Height: > 1 }, $"the grab area of {slot.Label} laid out {head.Bounds}");
        var point = head.TranslatePoint(new Point(12, head.Bounds.Height / 2), window)!.Value;
        var hit = window.GetVisualAt(point);
        Assert.True(hit is not null && (ReferenceEquals(hit, head) || head.IsVisualAncestorOf(hit)), $"{slot.Label} cannot be grabbed at {point}: {hit} is there");
        return point;
    }

    private static Task InDesigner(Action<ListBox, Window, ToneDesignerViewModel> act) =>
        HeadlessSessionFixture.Dispatch(() =>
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
                act(view.GetVisualDescendants().OfType<ListBox>().Single(l => l.Name == "GearSlotList"), window, Assert.IsType<ToneDesignerViewModel>(view.DataContext));
                host.CloseTop();
                Settle(window);
            });
        }, CancellationToken.None);

    private static void Settle(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        // Hit testing reads the last rendered frame.
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    }
}
