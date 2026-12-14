using Avalonia;
using Avalonia.Controls;
using DotCharter.Presentation.Screens.Editor.InspectorV2;
using DotCharter.UI.Controls.InspectorV3;
using DotCharter.UI.Views.Editor.InspectorV2;

namespace DotCharter.UI.Views.Editor.InspectorV3;

/// <summary>
///     The dense table of layouts C and D, packed as the prototype packs it. C shows the board beside the table when
///     150 px are left after the widest line, else no board, and a pitch column when a whole row fits on one line with
///     the board beside it; D puts the whole-chord panel (the Technique body) beside the table when the rows fit on one
///     line in the width left after 280 px, else under the table, and the board below while the body has the height
///     for it. D's panel ends with the compact bends; C's Frets / Name line ends with a Bends picker. A row too long for
///     the panel continues under the fret column, breaking only between column groups, and the rows then get a rule
///     between them. Both show the icon legend.
/// </summary>
public partial class InspectorV3DenseView : UserControl
{
    /// <summary>The least width the board beside C's table gets; less, and C shows no board.</summary>
    public const double MinBoardBeside = 150;

    /// <summary>The width D's whole-chord panel takes beside the table.</summary>
    public const double WholeWidth = 280;

    public static readonly StyledProperty<bool> IsHybridProperty = AvaloniaProperty.Register<InspectorV3DenseView, bool>(nameof(IsHybrid));
    public static readonly StyledProperty<double> FingerWidthProperty =
        AvaloniaProperty.Register<InspectorV3DenseView, double>(nameof(FingerWidth), 108);
    public static readonly StyledProperty<Thickness> RowRuleProperty = AvaloniaProperty.Register<InspectorV3DenseView, Thickness>(nameof(RowRule));
    public static readonly StyledProperty<Thickness> RowPadProperty = AvaloniaProperty.Register<InspectorV3DenseView, Thickness>(nameof(RowPad));
    public static readonly StyledProperty<double> FlagWidthProperty = AvaloniaProperty.Register<InspectorV3DenseView, double>(nameof(FlagWidth), 20);
    public static readonly StyledProperty<bool> ShowsPitchProperty = AvaloniaProperty.Register<InspectorV3DenseView, bool>(nameof(ShowsPitch));
    public static readonly StyledProperty<double> RowHeightProperty = AvaloniaProperty.Register<InspectorV3DenseView, double>(nameof(RowHeight), 22);

    private readonly InspectorV3Board _board = new() { RowHeight = 22 };
    private readonly InspectorV3TechniqueView _whole = new() { ShowsFlags = false };
    private readonly StackPanel _wholePanel = new() { Spacing = 8, Width = WholeWidth };
    private readonly InspectorV3BendsView _bends = new() { IsCompact = true };
    private readonly InspectorV3ShapeFootView _foot = new();

    public InspectorV3DenseView()
    {
        InitializeComponent();
        _board.Bind(InspectorV3Board.StateProperty, new Avalonia.Data.Binding(nameof(InspectorSoundViewModel.Board)));
        _board.Bind(InspectorV3Board.PickCommandProperty, new Avalonia.Data.Binding(nameof(InspectorSoundViewModel.PickCommand)));
        V3DenseFoot.Content = _foot;
        _bends.Bind(DataContextProperty, new Avalonia.Data.Binding(nameof(DataContext))
        {
            RelativeSource = new Avalonia.Data.RelativeSource(Avalonia.Data.RelativeSourceMode.FindAncestor) { AncestorType = typeof(InspectorView) }
        });
        _wholePanel.Children.Add(_whole);
        _wholePanel.Children.Add(_bends);
    }

    public static readonly StyledProperty<double> FitHeightProperty =
        AvaloniaProperty.Register<InspectorV3DenseView, double>(nameof(FitHeight), double.PositiveInfinity);

    /// <summary>The height D's body has; the board under the table shows only when it fits in it as well.</summary>
    public double FitHeight
    {
        get => GetValue(FitHeightProperty);
        set => SetValue(FitHeightProperty, value);
    }

    /// <summary>Whether D's board is on show, for tests.</summary>
    public bool ShowsBoard => V3DenseBelow.IsVisible && V3DenseBelow.Content is not null;

    /// <summary>D drops its board when the body is too short for it, so the Frets / Name line stays in view.</summary>
    protected override Size MeasureOverride(Size availableSize)
    {
        var size = base.MeasureOverride(availableSize);
        if (!IsHybrid || V3DenseBelow.Content is null) return size;
        var below = V3DenseBelow.IsVisible ? V3DenseBelow.DesiredSize.Height + V3Dense.Spacing : 0;
        if (!V3DenseBelow.IsVisible) _board.Measure(new Size(availableSize.Width, double.PositiveInfinity));
        var fits = size.Height - below + V3Dense.Spacing + _board.DesiredSize.Height <= FitHeight;
        if (fits == V3DenseBelow.IsVisible) return size;
        V3DenseBelow.IsVisible = fits;
        return base.MeasureOverride(availableSize);
    }

    /// <summary>Layout D: the whole-chord panel beside the table and the board below, no legend line.</summary>
    public bool IsHybrid
    {
        get => GetValue(IsHybridProperty);
        set => SetValue(IsHybridProperty, value);
    }

    public double FingerWidth
    {
        get => GetValue(FingerWidthProperty);
        set => SetValue(FingerWidthProperty, value);
    }

    public Thickness RowRule
    {
        get => GetValue(RowRuleProperty);
        set => SetValue(RowRuleProperty, value);
    }

    public Thickness RowPad
    {
        get => GetValue(RowPadProperty);
        set => SetValue(RowPadProperty, value);
    }

    /// <summary>A flag cell's width: 20 in C, 17 in D.</summary>
    public double FlagWidth
    {
        get => GetValue(FlagWidthProperty);
        set => SetValue(FlagWidthProperty, value);
    }

    /// <summary>C's pitch column ("A2"): shown only while a whole row fits on one line with the board beside it.</summary>
    public bool ShowsPitch
    {
        get => GetValue(ShowsPitchProperty);
        set => SetValue(ShowsPitchProperty, value);
    }

    public double RowHeight
    {
        get => GetValue(RowHeightProperty);
        set => SetValue(RowHeightProperty, value);
    }

    /// <summary>True while the rows continue on a second line.</summary>
    public bool IsWrapped { get; private set; }

    /// <summary>True while the board (C) or the whole-chord panel (D) stands beside the table.</summary>
    public bool IsBeside { get; private set; }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsHybridProperty) Place(Bounds.Width);
        if (change.Property == FitHeightProperty) InvalidateMeasure();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        Place(Bounds.Width);
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        if (e.NewSize.Width != e.PreviousSize.Width) Place(e.NewSize.Width);
    }

    private void Place(double width)
    {
        if (width <= 0) return;
        var hybrid = IsHybrid;
        FingerWidth = InspectorDenseRules.WidthOf(PendingFields.Finger, hybrid);
        FlagWidth = InspectorDenseRules.WidthOf(PendingFields.Accent, hybrid);
        var groups = InspectorDenseRules.Groups(DataContext is InspectorSoundViewModel { IsBass: true }, hybrid);
        var core = InspectorDenseRules.CoreWidth(hybrid);
        // D: the whole-chord panel stands beside the table only when every row stays on one line next to it.
        var flat = hybrid && InspectorDenseRules.Pack(core, groups, width - WholeWidth - 12).Breaks > 0;
        var room = hybrid && !flat ? width - WholeWidth - 12 : width;
        var withPitch = InspectorDenseRules.Pack(core + InspectorDenseRules.PitchWidth + InspectorDenseRules.Gap, groups, room);
        var pitch = !hybrid && withPitch.Breaks == 0 && width - withPitch.Widest - 12 >= MinBoardBeside;
        var (breaks, widest) = InspectorDenseRules.Pack(core + (pitch ? InspectorDenseRules.PitchWidth + InspectorDenseRules.Gap : 0), groups, room);
        ShowsPitch = pitch;
        IsWrapped = breaks > 0;
        IsBeside = hybrid ? !flat : width - widest - 12 >= MinBoardBeside;
        RowRule = IsWrapped ? new Thickness(0, 1, 0, 0) : default;
        RowPad = IsWrapped ? new Thickness(0, 2, 0, 0) : default;
        V3DenseTable.Width = Math.Ceiling(widest);
        _board.Width = !hybrid && IsBeside ? width - Math.Ceiling(widest) - 12 : double.NaN;
        _wholePanel.Width = IsBeside ? WholeWidth : double.NaN;
        _foot.ShowsBends = !hybrid;
        // C has no board when it does not fit beside the table; D keeps its board under everything.
        (ContentControl Host, Control? Content)[] plan =
        [
            (V3DenseRight, IsBeside ? hybrid ? _wholePanel : _board : null), (V3DenseFlat, hybrid && !IsBeside ? _wholePanel : null),
            (V3DenseBelow, hybrid ? _board : null)
        ];
        // A control has one parent: take everything out before putting it back.
        var moving = plan.Where(p => p.Host.Content != p.Content).ToList();
        foreach (var move in moving) move.Host.Content = null;
        foreach (var move in moving) move.Host.Content = move.Content;

    }
}
