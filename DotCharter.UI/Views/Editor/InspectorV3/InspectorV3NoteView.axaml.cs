using Avalonia;
using Avalonia.Controls;

namespace DotCharter.UI.Views.Editor.InspectorV3;

/// <summary>
///     The v3 "Position &amp; fingering" section body of a note. Length sits at the end of the Fret row when the
///     section is wide enough for both, as in the side dock; in a narrow column it takes a row of its own.
/// </summary>
public partial class InspectorV3NoteView : UserControl
{
    /// <summary>The narrowest body that keeps Fret and Length on one row.</summary>
    public const double OneRowWidth = 300;

    public static readonly StyledProperty<bool> IsUprightProperty = AvaloniaProperty.Register<InspectorV3NoteView, bool>(nameof(IsUpright));

    public InspectorV3NoteView() => InitializeComponent();

    /// <summary>Side layout C draws the board standing (strings across, five frets down), as its neck does for a chord.</summary>
    public bool IsUpright
    {
        get => GetValue(IsUprightProperty);
        set => SetValue(IsUprightProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != IsUprightProperty) return;
        V3NoteBoard.IsUpright = IsUpright;
        V3NoteBoard.UprightFrets = 5;
        V3NoteBoard.UprightGutter = InspectorV3NeckView.Gutter(System.Globalization.CultureInfo.CurrentUICulture);
    }

    /// <summary>Whether Length has a row of its own, for tests.</summary>
    public bool IsLengthOwnRow => Grid.GetRow(V3NoteLengthBox) == 2;

    protected override Size MeasureOverride(Size availableSize)
    {
        var own = availableSize.Width < OneRowWidth;
        Grid.SetRow(V3NoteLengthLabel, own ? 2 : 1);
        Grid.SetColumn(V3NoteLengthLabel, own ? 0 : 2);
        V3NoteLengthLabel.Margin = own ? default : new Thickness(12, 0, 8, 0);
        Grid.SetRow(V3NoteLengthBox, own ? 2 : 1);
        Grid.SetColumn(V3NoteLengthBox, own ? 1 : 3);
        V3NoteLengthBox.HorizontalAlignment = own ? Avalonia.Layout.HorizontalAlignment.Left : Avalonia.Layout.HorizontalAlignment.Stretch;
        return base.MeasureOverride(availableSize);
    }
}
