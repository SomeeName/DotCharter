using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using DotCharter.UI.Platform;

namespace DotCharter.Tests.Perf;

/// <summary>#1267: the SliderSnap behaviour on a real attached Slider, driven by real headless keys.</summary>
[Collection("HeadlessUI")]
public sealed class SliderSnapUiPerfSmokeTests
{
    private static (Window Window, Slider Slider) Host(double value, double step)
    {
        var slider = new Slider { Minimum = 0, Maximum = 100, Value = value, Width = 300 };
        SliderSnap.SetStep(slider, step);
        var window = new Window { Width = 400, Height = 100, Content = slider };
        window.Show();
        window.UpdateLayout();
        slider.Focus();
        return (window, slider);
    }

    [Fact]
    public async Task ArrowKeys_StepWhole_ShiftArrowStepsATenth_AndALoadedValueStaysUntilMoved() =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var (window, slider) = Host(36.57, 1);
            try
            {
                Assert.Equal(36.57, slider.Value);
                window.KeyPress(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, null);
                Assert.Equal(37, slider.Value);
                window.KeyPress(Key.Right, RawInputModifiers.Shift, PhysicalKey.ArrowRight, null);
                Assert.Equal(37.1, slider.Value);
                window.KeyPress(Key.Left, RawInputModifiers.None, PhysicalKey.ArrowLeft, null);
                Assert.Equal(37, slider.Value);
            }
            finally { window.Content = null; window.Close(); }
        }, CancellationToken.None);

    [Fact]
    public async Task ADrag_LandsOnAWholeValue_AndShiftDragOnATenth() =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var (window, slider) = Host(10, 1);
            try
            {
                var at = new Avalonia.Point(slider.Bounds.X + 157, slider.Bounds.Y + 26);
                window.MouseMove(at);
                window.MouseDown(at, MouseButton.Left);
                window.MouseMove(at + new Avalonia.Vector(3, 0));
                window.MouseUp(at + new Avalonia.Vector(3, 0), MouseButton.Left);
                Assert.True(slider.Bounds.Width > 1 && slider.Bounds.Height > 1, $"slider did not lay out: {slider.Bounds}");
                Assert.Equal(Math.Round(slider.Value), slider.Value);
                Assert.True(slider.Value > 30, $"value {slider.Value}");

                window.MouseMove(at, RawInputModifiers.Shift);
                window.MouseDown(at, MouseButton.Left, RawInputModifiers.Shift);
                window.MouseMove(at + new Avalonia.Vector(1, 0), RawInputModifiers.Shift);
                window.MouseUp(at + new Avalonia.Vector(1, 0), MouseButton.Left, RawInputModifiers.Shift);
                Assert.Equal(Math.Round(slider.Value, 1), slider.Value);
            }
            finally { window.Content = null; window.Close(); }
        }, CancellationToken.None);
}
