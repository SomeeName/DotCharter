using Avalonia;
using Avalonia.Controls;
using Avalonia.LogicalTree;

namespace DotCharter.UI.Views.Editor.InspectorV3;

/// <summary>
///     The v3 Shape section body. Its arrangement follows the section's width as the design's container rules do: the
///     pitch column from 346 px, the board beside the table (with 32 px strings) from 524 px, else under it, and the
///     "Full board" button from 400 to 523 px and from 650 px.
/// </summary>
public partial class InspectorV3ShapeView : UserControl
{
    /// <summary>The section padding the design measures its container rules against, on top of this body's width.</summary>
    private const double SectionPadding = 20;

    public static readonly StyledProperty<bool> IsCompactProperty = AvaloniaProperty.Register<InspectorV3ShapeView, bool>(nameof(IsCompact));

    public static readonly StyledProperty<double> RowHeightProperty =
        AvaloniaProperty.Register<InspectorV3ShapeView, double>(nameof(RowHeight), 28);

    public static readonly StyledProperty<double> RowGapProperty = AvaloniaProperty.Register<InspectorV3ShapeView, double>(nameof(RowGap), 4);

    public InspectorV3ShapeView() => InitializeComponent();

    /// <summary>The bottom dock's tighter table (layouts B, C, D): 22 px rows 3 px apart, and a 22 px board.</summary>
    public bool IsCompact
    {
        get => GetValue(IsCompactProperty);
        set => SetValue(IsCompactProperty, value);
    }

    public double RowHeight
    {
        get => GetValue(RowHeightProperty);
        set => SetValue(RowHeightProperty, value);
    }

    public double RowGap
    {
        get => GetValue(RowGapProperty);
        set => SetValue(RowGapProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != IsCompactProperty) return;
        RowHeight = IsCompact ? 22 : 28;
        RowGap = IsCompact ? 3 : 4;
        V3ShapeHeader.Height = IsCompact ? 16 : 28;
        V3ShapeRows.Margin = new Thickness(0, IsCompact ? 3 : 4, 0, 0);
        V3ShapeBoard.RowHeight = IsSideBySide && !IsCompact ? 32 : 22;
    }

    /// <summary>True while the table and the board stand side by side.</summary>
    public bool IsSideBySide { get; private set; } = true;

    protected override Size MeasureOverride(Size availableSize)
    {
        if (!double.IsInfinity(availableSize.Width)) Arrange(availableSize.Width + SectionPadding);
        return base.MeasureOverride(availableSize);
    }

    private void Arrange(double container)
    {
        var side = container >= 524;
        foreach (var pitch in this.GetLogicalDescendants().OfType<TextBlock>().Where(t => t.Classes.Contains("pitch")))
            pitch.IsVisible = container >= 346;
        // The design shows "Full board" where the close-up leaves frets out: 400–523 px and from 650 px.
        V3ShapeFull.IsVisible = container is >= 400 and <= 523 or >= 650;
        if (side == IsSideBySide) return;
        IsSideBySide = side;
        V3ShapeTop.ColumnDefinitions = new ColumnDefinitions(side ? "Auto,*" : "*");
        V3ShapeTop.RowDefinitions = new RowDefinitions(side ? "*" : "Auto,Auto");
        V3ShapeTop.RowSpacing = 10;
        Grid.SetColumn(V3ShapeSide, side ? 1 : 0);
        Grid.SetRow(V3ShapeSide, side ? 0 : 1);
        V3ShapeBoard.RowHeight = side && !IsCompact ? 32 : 22;
    }
}
