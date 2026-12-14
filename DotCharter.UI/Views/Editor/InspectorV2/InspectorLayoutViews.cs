using Avalonia.Controls;
using DotCharter.Presentation.Screens.Editor.InspectorV2;

namespace DotCharter.UI.Views.Editor.InspectorV2;

/// <summary>One Inspector v2 layout: its picker entry and the view that draws it.</summary>
public sealed record InspectorLayoutView(InspectorLayoutOption Option, Func<Control> Create);

/// <summary>
///     THE list of Inspector v2 layouts. A new layout is one view bound to
///     <see cref="InspectorSoundViewModel" />, one line here and its name in the three resx files: the
///     picker, the host, the prewarm and the smoke tests all read this list.
/// </summary>
public static class InspectorLayoutViews
{
    public static IReadOnlyList<InspectorLayoutView> All { get; } =
    [
        new(new InspectorLayoutOption(InspectorDock.Bottom, "A", "InspectorV2_Layout_BottomA"), () => new InspectorBottomFlowView()),
        new(new InspectorLayoutOption(InspectorDock.Bottom, "B", "InspectorV2_Layout_BottomB"), () => new InspectorBottomSplitView()),
        new(new InspectorLayoutOption(InspectorDock.Bottom, "C", "InspectorV2_Layout_BottomC"), () => new InspectorBottomDenseView()),
        new(new InspectorLayoutOption(InspectorDock.Bottom, "D", "InspectorV2_Layout_BottomD"), () => new InspectorBottomHybridView()),
        new(new InspectorLayoutOption(InspectorDock.Side, "A", "InspectorV2_Layout_SideA"), () => new InspectorSideStackView()),
        new(new InspectorLayoutOption(InspectorDock.Side, "B", "InspectorV2_Layout_SideB"), () => new InspectorSideTabsView()),
        new(new InspectorLayoutOption(InspectorDock.Side, "C", "InspectorV2_Layout_SideC"), () => new InspectorSideNeckView()),
        new(new InspectorLayoutOption(InspectorDock.Side, "D", "InspectorV2_Layout_SideD"), () => new InspectorSideHybridView())
    ];

    /// <summary>The picker entries, in list order.</summary>
    public static IReadOnlyList<InspectorLayoutOption> Options { get; } = All.Select(v => v.Option).ToList();
}
