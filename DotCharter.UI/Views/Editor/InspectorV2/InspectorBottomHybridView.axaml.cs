using Avalonia.Controls;

namespace DotCharter.UI.Views.Editor.InspectorV2;

/// <summary>Bottom dock, layout D "Table + panel": the table learns the body's height, so it can drop its board.</summary>
public partial class InspectorBottomHybridView : UserControl
{
    /// <summary>The card's margin and padding around the table, top and bottom together.</summary>
    private const double BodyPadding = 32;

    public InspectorBottomHybridView()
    {
        InitializeComponent();
        DenseScroll.SizeChanged += (_, e) => DenseTable.FitHeight = Math.Max(0, e.NewSize.Height - BodyPadding);
    }
}
