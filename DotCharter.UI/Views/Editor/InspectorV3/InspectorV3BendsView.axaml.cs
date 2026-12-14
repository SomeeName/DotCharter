using System.ComponentModel;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using DotCharter.UI.ViewModels.Editor;
using DotCharter.UI.ViewModels.Editor.Inspector;

namespace DotCharter.UI.Views.Editor.InspectorV3;

/// <summary>
///     The v3 Bends section body: the staged bend's curve and the eight presets. As in the design, the presets stand
///     icon over caption in two columns, sit icon beside caption from <see cref="RowWidth" /> and take four columns from
///     <see cref="FourColumnWidth" />. <see cref="IsCompact" /> is the design's compact bend (a dense note): the
///     "Bends  preset" line, a lower curve labelled "+2 / 0", and the presets as one row of icons named by their tooltips.
/// </summary>
public partial class InspectorV3BendsView : UserControl
{
    /// <summary>The body width from which a preset puts its caption beside its icon.</summary>
    public const double RowWidth = 310;

    /// <summary>The body width from which the presets take four columns.</summary>
    public const double FourColumnWidth = 610;

    public static readonly StyledProperty<bool> IsCompactProperty = AvaloniaProperty.Register<InspectorV3BendsView, bool>(nameof(IsCompact));

    private double _laidOutFor = -1;
    private StagedBendsViewModel? _bends;

    public InspectorV3BendsView() => InitializeComponent();

    public bool IsCompact
    {
        get => GetValue(IsCompactProperty);
        set => SetValue(IsCompactProperty, value);
    }

    /// <summary>How many columns the presets take now, for tests.</summary>
    public int PresetColumns => V3BendsPresets.Columns;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != IsCompactProperty) return;
        _laidOutFor = -1;
        V3BendsHead.IsVisible = IsCompact;
        V3BendsStringHost.IsVisible = !IsCompact;
        V3BendsPlot.IsCompact = IsCompact;
        V3BendsPlotWell.Height = IsCompact ? 48 : 84;
        foreach (var button in V3BendsPresets.Children.OfType<Button>())
            ToolTip.SetTip(button, IsCompact ? AutomationProperties.GetName(button) : null);
        InvalidateMeasure();
        LightNoBend();
    }

    // The compact row lights "No bend" while the curve stays flat; the full grid never lights it, as in the design.
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Follow((DataContext as InspectorViewModel)?.Staged.Bends);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Follow(null);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (VisualRoot is not null) Follow((DataContext as InspectorViewModel)?.Staged.Bends);
    }

    private void Follow(StagedBendsViewModel? bends)
    {
        _bends?.PropertyChanged -= OnBendsChanged;
        _bends = bends;
        _bends?.PropertyChanged += OnBendsChanged;
        LightNoBend();
    }

    private void OnBendsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(StagedBendsViewModel.HasNoBend) or "" or null) LightNoBend();
    }

    private void LightNoBend() => V3BendsNoBend.Classes.Set("on", IsCompact && _bends?.HasNoBend == true);

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? FourColumnWidth : availableSize.Width;
        if (width != _laidOutFor)
        {
            _laidOutFor = width;
            LayOutPresets(width);
        }
        return base.MeasureOverride(availableSize);
    }

    private void LayOutPresets(double width)
    {
        var row = !IsCompact && width >= RowWidth;
        V3BendsPresets.Columns = IsCompact ? V3BendsPresets.Children.Count : width >= FourColumnWidth ? 4 : 2;
        foreach (var button in V3BendsPresets.Children.OfType<Button>())
        {
            button.Height = IsCompact ? 26 : row ? 28 : 44;
            if (button.Content is not StackPanel inner) continue;
            inner.Orientation = row ? Orientation.Horizontal : Orientation.Vertical;
            inner.Spacing = row ? 6 : 2;
            inner.HorizontalAlignment = row ? HorizontalAlignment.Left : HorizontalAlignment.Center;
            foreach (var caption in inner.GetLogicalChildren().OfType<TextBlock>()) caption.IsVisible = !IsCompact;
        }
    }
}
