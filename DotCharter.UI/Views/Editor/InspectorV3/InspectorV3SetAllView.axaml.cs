using Avalonia;
using Avalonia.Controls;

namespace DotCharter.UI.Views.Editor.InspectorV3;

/// <summary>
///     The v3 "Set on all" section body. A row's choices go under its label when the line cannot hold both (the
///     design's wrapping rows), <see cref="IsNarrow" /> marks a column under <see cref="NarrowWidth" />, and from
///     <see cref="TwoFlagColumnsWidth" /> the flags sit two to a row, as the design's container rules place them.
/// </summary>
public partial class InspectorV3SetAllView : UserControl
{
    public const double NarrowWidth = 330;
    public const double TwoFlagColumnsWidth = 400;

    public static readonly StyledProperty<bool> IsNarrowProperty = AvaloniaProperty.Register<InspectorV3SetAllView, bool>(nameof(IsNarrow));

    public static readonly StyledProperty<int> FlagColumnsProperty = AvaloniaProperty.Register<InspectorV3SetAllView, int>(nameof(FlagColumns), 1);

    public InspectorV3SetAllView() => InitializeComponent();

    public bool IsNarrow
    {
        get => GetValue(IsNarrowProperty);
        set => SetValue(IsNarrowProperty, value);
    }

    public int FlagColumns
    {
        get => GetValue(FlagColumnsProperty);
        set => SetValue(FlagColumnsProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (!double.IsInfinity(availableSize.Width))
        {
            IsNarrow = availableSize.Width < NarrowWidth;
            FlagColumns = availableSize.Width >= TwoFlagColumnsWidth ? 2 : 1;
        }
        return base.MeasureOverride(availableSize);
    }
}
