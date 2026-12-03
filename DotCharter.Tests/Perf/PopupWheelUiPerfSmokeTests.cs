using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DotCharter.Tone.UI.Controls.Fire;

namespace DotCharter.Tests.Perf;

/// <summary>
///     A wheel notch over an open drop-down or pop-up never scrolls the page behind it, whether or not the
///     pop-up can use the notch. What is inside the pop-up keeps its own wheel handling, and a tooltip still lets
///     the page scroll. The gear picker's own case is in <see cref="ToneDesignerGearSearchUiPerfSmokeTests" />.
/// </summary>
[Collection("HeadlessUI")]
public sealed class PopupWheelUiPerfSmokeTests
{
    private const double PageOffset = 300;

    [Theory]
    [InlineData(60)]
    [InlineData(3)]
    public Task AComboBoxList_KeepsTheWheel(int items) =>
        OnUi(() => OnAPage(new ComboBox { ItemsSource = Enumerable.Range(0, items).Select(i => $"Item {i}").ToList(), SelectedIndex = 1, Width = 200 }, (combo, page, window) =>
        {
            combo.IsDropDownOpen = true;
            Settle(window);
            var row = combo.ContainerFromIndex(1)!;
            var own = row.GetVisualAncestors().OfType<ScrollViewer>().First();
            foreach (var direction in new[] { 1, -1, -1 }) Wheel(window, own, direction);
            Assert.Equal(items > 10, own.Offset.Y > 1);
            own.Offset = new Vector(0, own.Extent.Height);
            Settle(window);
            Wheel(window, own, -1);
            Assert.True(combo.IsDropDownOpen);
            Assert.Equal(PageOffset, page.Offset.Y);
        }));

    [Fact]
    public Task APopup_KeepsTheWheel_AndItsNestedScrollersStillChain() =>
        OnUi(() =>
        {
            var inner = new ScrollViewer { Height = 100, Content = new Border { Height = 180, Background = Avalonia.Media.Brushes.Gray } };
            var outer = new ScrollViewer
            {
                Height = 160,
                Width = 160,
                Content = new StackPanel { Children = { inner, new Border { Height = 300, Background = Avalonia.Media.Brushes.Gray } } }
            };
            InAPopup(outer, (page, window) =>
            {
                Wheel(window, inner, -1);
                Assert.True(inner.Offset.Y > 1 && outer.Offset.Y == 0, $"inner {inner.Offset.Y}, outer {outer.Offset.Y}");
                inner.Offset = new Vector(0, 80);
                Settle(window);
                Wheel(window, inner, -1);
                Assert.True(outer.Offset.Y > 1, "a notch the inner scroller could not use did not reach the outer one in the same pop-up");
                outer.Offset = new Vector(0, outer.Extent.Height);
                Settle(window);
                Wheel(window, outer, -1);
                Assert.Equal(PageOffset, page.Offset.Y);
            });
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ASliderInAPopup_ScrollsItsOwnPane_AndIsNeverMoved(bool scrolls) =>
        OnUi(() =>
        {
            var slider = new Slider { Minimum = 0, Maximum = 10, Value = 5, Width = 150 };
            var pane = new ScrollViewer { Height = 150, Content = new StackPanel { Children = { slider, new Border { Height = scrolls ? 400 : 20 } } } };
            InAPopup(pane, (page, window) =>
            {
                Wheel(window, slider, -1);
                Assert.Equal(scrolls, pane.Offset.Y > 1);
                Assert.Equal(5, slider.Value);
                Assert.Equal(PageOffset, page.Offset.Y);
            });
        });

    [Fact]
    public Task AFocusedKnobInAPopup_StillTurns() =>
        OnUi(() =>
        {
            var knob = new FireKnob { Minimum = 0, Maximum = 100, Value = 50, Width = 60, Height = 80 };
            InAPopup(knob, (page, window) =>
            {
                Assert.True(knob.Focus());
                Wheel(window, knob, 1);
                Assert.True(knob.Value > 50, $"the wheel left the focused knob at {knob.Value}");
                Assert.Equal(PageOffset, page.Offset.Y);
            });
        });

    /// <summary>
    ///     The policy does not touch a tooltip: it appears under the pointer by itself, so it may not stop the page.
    ///     Avalonia's own tooltip pop-up is in no visual tree, so its notch ends there unhandled; one in the page's tree
    ///     hands it to the page.
    /// </summary>
    [Fact]
    public Task ATooltip_IsLeftAlone() =>
        OnUi(() =>
        {
            var tip = new ToolTip { Content = new Border { Width = 120, Height = 60, Background = Avalonia.Media.Brushes.Gray } };
            var button = new Button { Content = "Tip", [ToolTip.TipProperty] = tip };
            OnAPage(button, (_, _, window) =>
            {
                ToolTip.SetIsOpen(button, true);
                Settle(window);
                PointerWheelEventArgs? seen = null;
                tip.AddHandler(InputElement.PointerWheelChangedEvent, (_, e) => seen = e);
                Wheel(window, tip, -1);
                Assert.False(Assert.IsType<PointerWheelEventArgs>(seen).Handled, "the policy took a tooltip's notch");
            });

            var inThePage = new ToolTip { Content = new Border { Width = 120, Height = 60, Background = Avalonia.Media.Brushes.Gray } };
            InAPopup(inThePage, (page, window) =>
            {
                Wheel(window, inThePage, -1);
                Assert.True(page.Offset.Y > PageOffset + 1, "the tooltip stopped the wheel");
            });
        });

    /// <summary>One notch over the middle of <paramref name="over" />, once hit testing finds it there (or the
    /// <paramref name="hitTarget" /> it is drawn in, for text that takes no hits itself).</summary>
    internal static void Wheel(Window window, Control over, int direction, Control? hitTarget = null)
    {
        var target = hitTarget ?? over;
        Point At() => over.TranslatePoint(new Point(over.Bounds.Width / 2, over.Bounds.Height / 2), window)!.Value;
        Visual? Hit() => window.InputHitTest(At()) as Visual;
        Settle(window);
        RenderQuiescence.WaitUntil(
            () => Hit() is { } hit && (hit == target || target.IsVisualAncestorOf(hit)),
            () =>
            {
                Settle(window);
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            },
            () => $"the pointer is over {Hit()?.GetType().Name ?? "nothing"}, not {target.GetType().Name}.");
        window.MouseWheel(At(), new Vector(0, direction));
        Settle(window);
    }

    /// <summary>Puts <paramref name="control" /> in the middle of a long page scrolled to <see cref="PageOffset" />.</summary>
    private static void OnAPage<T>(T control, Action<T, ScrollViewer, Window> act) where T : Control
    {
        var page = new ScrollViewer
        {
            Content = new StackPanel { Children = { new Border { Height = 350 }, control, new Border { Height = 1500 } } }
        };
        var window = new Window { Width = 500, Height = 600, Content = page };
        window.Show();
        try
        {
            Settle(window);
            page.Offset = new Vector(0, PageOffset);
            Settle(window);
            Assert.Equal(PageOffset, page.Offset.Y);
            act(control, page, window);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>Opens <paramref name="content" /> in a pop-up that is part of the page, as a drop-down's is in its template.</summary>
    private static void InAPopup(Control content, Action<ScrollViewer, Window> act)
    {
        var popup = new Popup { Child = content, Placement = PlacementMode.Bottom };
        var panel = new Panel { Children = { new Button { Content = "Open" }, popup } };
        popup.PlacementTarget = panel;
        OnAPage(panel, (_, page, window) =>
        {
            popup.IsOpen = true;
            Settle(window);
            act(page, window);
        });
    }

    private static Task OnUi(Action act) => HeadlessSessionFixture.Dispatch(act, CancellationToken.None);

    private static void Settle(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
    }
}
