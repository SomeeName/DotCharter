using Avalonia.Controls;

namespace DotCharter.UI.Views.Editor.InspectorV2;

/// <summary>Side dock, layout B "Tabs": a thin thumb shows where the body is scrolled.</summary>
public partial class InspectorSideTabsView : UserControl
{
    public InspectorSideTabsView()
    {
        InitializeComponent();
        InspectorFlowScroll.AttachThumb(SideTabsScroll, SideTabsThumb);
    }
}
