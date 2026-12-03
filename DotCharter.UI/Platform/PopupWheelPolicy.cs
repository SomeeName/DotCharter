using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace DotCharter.UI.Platform;

/// <summary>
///     A wheel notch over an open drop-down or pop-up never scrolls the page behind it.
///     <para>
///         A pop-up's content hands its events on to the <see cref="Popup" /> it belongs to, and a
///         <see cref="Popup" /> that sits in the page (a drop-down's does) hands them to the page. So a notch the
///         open list could not use (it was at its end, or the pointer was over the search box) scrolled
///         the page under it.
///     </para>
///     <para>
///         The notch is stopped at the <see cref="Popup" />, on the bubble: everything inside the pop-up (its list,
///         nested scrollers, knobs) has had its turn by then. The <see cref="Popup" /> is the content's parent both
///         when it is drawn in the window and when it has a window of its own, so one handler covers both.
///     </para>
///     <para>
///         A tooltip is left alone: it opens under the pointer by itself, and nobody aims the wheel at it.
///     </para>
/// </summary>
public static class PopupWheelPolicy
{
    private static readonly object Gate = new();
    private static bool _installed;

    /// <summary>Installs the policy for the process. Idempotent; call it before any view is built (<c>App.Initialize</c>).</summary>
    public static void Apply()
    {
        lock (Gate)
        {
            if (_installed) return;
            _installed = true;
            InputElement.PointerWheelChangedEvent.AddClassHandler<Popup>(
                static (popup, e) => e.Handled |= popup.Child is not ToolTip,
                RoutingStrategies.Bubble);
        }
    }
}
