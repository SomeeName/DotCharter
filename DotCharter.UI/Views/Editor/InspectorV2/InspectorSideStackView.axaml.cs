using Avalonia.Controls;

namespace DotCharter.UI.Views.Editor.InspectorV2;

/// <summary>Side dock, layout A "Stack": the sections in one column between the head and the footer.</summary>
public partial class InspectorSideStackView : UserControl
{
    public InspectorSideStackView()
    {
        InitializeComponent();
        InspectorFlowScroll.Attach(FlowScroll, FlowPanel, FlowThumb);
    }
}
