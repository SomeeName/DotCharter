using Avalonia;
using Avalonia.Controls;

namespace DotCharter.UI.Views.Editor.Inspector;

public partial class PhrasesInspectorView : UserControl
{
    /// <summary>The list's tallest height: capped where a host gives it unbounded room (it virtualizes inside
    /// that), <c>Infinity</c> where the host bounds it and the list should fill what it is given.</summary>
    public static readonly StyledProperty<double> ListMaxHeightProperty =
        AvaloniaProperty.Register<PhrasesInspectorView, double>(nameof(ListMaxHeight), 360);

    public PhrasesInspectorView() => InitializeComponent();

    public double ListMaxHeight
    {
        get => GetValue(ListMaxHeightProperty);
        set => SetValue(ListMaxHeightProperty, value);
    }
}
