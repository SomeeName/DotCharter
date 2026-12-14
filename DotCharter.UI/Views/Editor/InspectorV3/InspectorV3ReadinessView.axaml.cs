using Avalonia.Controls;
using Avalonia.Data.Converters;

namespace DotCharter.UI.Views.Editor.InspectorV3;

/// <summary>A v3 section body shown with nothing selected; see its markup.</summary>
public partial class InspectorV3ReadinessView : UserControl
{
    /// <summary>A count line shows only while there is something to count, as in the design.</summary>
    public static readonly IValueConverter HasCount = new FuncValueConverter<int, bool>(count => count > 0);

    public InspectorV3ReadinessView() => InitializeComponent();
}
