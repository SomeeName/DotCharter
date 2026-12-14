namespace DotCharter.Services.Infrastructure.Configuration;

/// <summary>
///     Where the chart editor shows the Inspector: in the bottom dock (the default) or as a
///     full-height panel on the right. <see cref="AppConfig" /> derives from it, so the JSON
///     file keeps the same flat names.
/// </summary>
public class InspectorLayoutConfig : ClickConfig
{
    /// <summary>View ▸ Inspector at the side. Off keeps the bottom dock.</summary>
    public bool InspectorAtSide { get; set; }

    /// <summary>The side panel's width in pixels as the user last dragged it; null is the default width.</summary>
    public double? SideInspectorWidth { get; set; }

    /// <summary>
    ///     The side panel's pin. Pinned keeps it docked beside the chart; unpinned hides it
    ///     until a note or chord is selected, then it slides in over the chart.
    /// </summary>
    public bool SideInspectorPinned { get; set; } = true;

    /// <summary>The Inspector layout picked for the bottom dock: "Classic" (or unset) or a v2 layout's letter.</summary>
    public string? InspectorBottomLayout { get; set; }

    /// <summary>The Inspector layout picked for the side dock: "Classic" (or unset) or a v2 layout's letter.</summary>
    public string? InspectorSideLayout { get; set; }
}
