using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace DotCharter.UI.Platform;

/// <summary>
///     The plain mouse wheel over a scroller that can only scroll sideways (a row of chips, a tab strip) scrolls
///     it sideways. At either end the notch is left alone, so it goes on to the page behind it.
///     <para>
///         A scroller that can scroll vertically, or has no sideways overflow, is untouched. Shift, Ctrl and Alt
///         notches are untouched too: Avalonia already maps Shift + wheel to sideways.
///     </para>
///     <para>
///         One handler on every <see cref="ScrollViewer" />, on the tunnel so it runs before the strip's own
///         handler (which would hand a vertical notch straight to the page). A notch that began inside a
///         scroll area nested in the strip belongs to that area and is skipped.
///     </para>
/// </summary>
public static class SidewaysWheelPolicy
{
    /// <summary>Pixels per notch, matching <see cref="SliderWheelPolicy" />.</summary>
    private const double WheelStep = 50.0;

    private const double Slack = 0.5;
    private static readonly object Gate = new();
    private static bool _installed;

    /// <summary>Installs the policy for the process. Idempotent; call it before any view is built (<c>App.Initialize</c>).</summary>
    public static void Apply()
    {
        lock (Gate)
        {
            if (_installed) return;
            _installed = true;
            InputElement.PointerWheelChangedEvent.AddClassHandler<ScrollViewer>(
                static (host, e) => Handle(host, e),
                RoutingStrategies.Tunnel);
        }
    }

    /// <summary>The new horizontal offset for this notch, or null when the notch is not this policy's to take.</summary>
    internal static double? TargetOffset(
        double extentWidth, double viewportWidth, double extentHeight, double viewportHeight,
        double offsetX, double deltaX, double deltaY, bool horizontalEnabled, bool verticalEnabled, KeyModifiers modifiers)
    {
        if (modifiers != KeyModifiers.None || deltaY == 0 || deltaX != 0) return null;
        if (!horizontalEnabled) return null;
        if (verticalEnabled && extentHeight > viewportHeight + Slack) return null;
        var max = extentWidth - viewportWidth;
        if (max <= Slack) return null;
        var target = Math.Clamp(offsetX - (deltaY * WheelStep), 0, max);
        return Math.Abs(target - offsetX) < 0.01 ? null : target;
    }

    private static void Handle(ScrollViewer host, PointerWheelEventArgs e)
    {
        if (e.Handled) return;
        if (e.Source is Visual source)
        {
            // A scroll area nested between the pointer and this strip takes the notch itself.
            foreach (var between in source.GetVisualAncestors().TakeWhile(a => !ReferenceEquals(a, host)).OfType<ScrollViewer>())
            {
                if (between.Extent.Height > between.Viewport.Height + Slack) return;
            }
        }

        var target = TargetOffset(
            host.Extent.Width, host.Viewport.Width, host.Extent.Height, host.Viewport.Height, host.Offset.X,
            e.Delta.X, e.Delta.Y,
            host.HorizontalScrollBarVisibility != ScrollBarVisibility.Disabled,
            host.VerticalScrollBarVisibility != ScrollBarVisibility.Disabled,
            e.KeyModifiers);
        if (target is not { } x) return;
        host.Offset = new Vector(x, host.Offset.Y);
        e.Handled = true;
    }
}
