using Avalonia;
using Avalonia.Controls;

namespace DotCharter.UI.Views.Editor.InspectorV3;

/// <summary>The v3 Technique section body; <see cref="ShowsMatrix" /> adds the per-string list (layout B's tab).</summary>
public partial class InspectorV3TechniqueView : UserControl
{
    public static readonly StyledProperty<bool> ShowsMatrixProperty = AvaloniaProperty.Register<InspectorV3TechniqueView, bool>(nameof(ShowsMatrix));

    public static readonly StyledProperty<bool> ShowsScopeProperty =
        AvaloniaProperty.Register<InspectorV3TechniqueView, bool>(nameof(ShowsScope), true);

    /// <summary>The flag chips; layout D's whole-chord panel leaves them to the table's flag columns, as the design does.</summary>
    public static readonly StyledProperty<bool> ShowsFlagsProperty =
        AvaloniaProperty.Register<InspectorV3TechniqueView, bool>(nameof(ShowsFlags), true);

    public InspectorV3TechniqueView() => InitializeComponent();

    public bool ShowsFlags
    {
        get => GetValue(ShowsFlagsProperty);
        set => SetValue(ShowsFlagsProperty, value);
    }

    /// <summary>The "Editing all played strings" line; a tab pane leaves it out.</summary>
    public bool ShowsScope
    {
        get => GetValue(ShowsScopeProperty);
        set => SetValue(ShowsScopeProperty, value);
    }

    public bool ShowsMatrix
    {
        get => GetValue(ShowsMatrixProperty);
        set => SetValue(ShowsMatrixProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ShowsMatrixProperty) V3TechniqueMatrix.IsVisible = ShowsMatrix;
        if (change.Property == ShowsScopeProperty) V3TechniqueScopeHost.IsVisible = ShowsScope;
        if (change.Property == ShowsFlagsProperty) V3TechniqueFlags.IsVisible = ShowsFlags;
    }
}
