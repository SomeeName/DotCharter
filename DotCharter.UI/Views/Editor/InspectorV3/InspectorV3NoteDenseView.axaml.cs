using Avalonia;
using Avalonia.Controls;

namespace DotCharter.UI.Views.Editor.InspectorV3;

/// <summary>A note in layouts C and D: the design's dense note form; see its markup.</summary>
public partial class InspectorV3NoteDenseView : UserControl
{
    /// <summary>Layout D: worded technique rows in the form, the flags and slide target under the board.</summary>
    public static readonly StyledProperty<bool> IsHybridProperty = AvaloniaProperty.Register<InspectorV3NoteDenseView, bool>(nameof(IsHybrid));

    public InspectorV3NoteDenseView() => InitializeComponent();

    public bool IsHybrid
    {
        get => GetValue(IsHybridProperty);
        set => SetValue(IsHybridProperty, value);
    }
}
