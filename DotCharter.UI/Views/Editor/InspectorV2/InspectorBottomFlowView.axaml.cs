using Avalonia;
using Avalonia.Controls;
using DotCharter.UI.Controls.InspectorV3;

namespace DotCharter.UI.Views.Editor.InspectorV2;

/// <summary>
///     Bottom dock, layout A "Flow": the sections flow into one, two or three columns by width and fit the height the
///     body has; a thin thumb shows where the body is scrolled.
/// </summary>
public partial class InspectorBottomFlowView : UserControl
{
    public InspectorBottomFlowView()
    {
        InitializeComponent();
        InspectorFlowScroll.Attach(FlowScroll, FlowPanel, FlowThumb);
    }
}

/// <summary>Ties a flow panel to its scroller: the panel fits the height the body has, and a thin thumb shows the offset.</summary>
public static class InspectorFlowScroll
{
    /// <summary>The body's padding around the flow, top and bottom together.</summary>
    private const double BodyPadding = 16;

    public static void Attach(ScrollViewer scroll, InspectorV3FlowPanel panel, Border thumb)
    {
        AttachThumb(scroll, thumb);
        scroll.SizeChanged += (_, e) => panel.ViewportHeight = Math.Max(0, e.NewSize.Height - BodyPadding);
    }

    /// <summary>A thin thumb beside a body that scrolls, so the user sees there is more below.</summary>
    public static void AttachThumb(ScrollViewer scroll, Border thumb) => scroll.ScrollChanged += (_, _) => PlaceThumb(scroll, thumb);

    private static void PlaceThumb(ScrollViewer scroll, Border thumb)
    {
        var viewport = scroll.Viewport.Height;
        var extent = scroll.Extent.Height;
        thumb.IsVisible = extent > viewport + 1;
        if (!thumb.IsVisible) return;
        var height = Math.Max(24, viewport * viewport / extent);
        thumb.Height = height;
        thumb.Margin = new Thickness(0, (viewport - height) * scroll.Offset.Y / (extent - viewport), 2, 0);
    }
}
