namespace DotCharter.Presentation.Screens.Editor.InspectorV2;

/// <summary>The built Inspector v2 layouts for Settings ▸ Editor; <c>InspectorV2LayoutRulesTests</c> keeps it equal to the UI's registry.</summary>
public static class InspectorLayoutCatalog
{
    public static IReadOnlyList<InspectorLayoutOption> Built { get; } =
    [
        new(InspectorDock.Bottom, "A", "InspectorV2_Layout_BottomA"),
        new(InspectorDock.Bottom, "B", "InspectorV2_Layout_BottomB"),
        new(InspectorDock.Bottom, "C", "InspectorV2_Layout_BottomC"),
        new(InspectorDock.Bottom, "D", "InspectorV2_Layout_BottomD"),
        new(InspectorDock.Side, "A", "InspectorV2_Layout_SideA"),
        new(InspectorDock.Side, "B", "InspectorV2_Layout_SideB"),
        new(InspectorDock.Side, "C", "InspectorV2_Layout_SideC"),
        new(InspectorDock.Side, "D", "InspectorV2_Layout_SideD")
    ];

    public static IReadOnlyList<InspectorLayoutOption> For(InspectorDock dock) =>
    [
        new(dock, InspectorLayoutKeys.Classic, InspectorLayoutKeys.ClassicNameKey),
        .. Built.Where(o => o.Dock == dock)
    ];
}
