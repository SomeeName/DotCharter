using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Metadata;

namespace DotCharter.UI.Controls.InspectorV3;

/// <summary>
///     A v3 section card: a 32 px header (chevron and bold title, an optional badge, a muted one-line summary, an optional
///     action at the end) over its body. The chevron opens and closes it; that choice is the user's and wins
///     (<see cref="ManualOpen" />). Otherwise <see cref="InspectorV3FlowPanel" /> may close an <see cref="IsEmpty" />
///     section to make the rest fit (<see cref="IsAutoClosed" />). The body is measured even while closed, so the panel
///     always knows the open height (<see cref="OpenHeight" />).
/// </summary>
public sealed class InspectorV3Section : Border
{
    public static readonly StyledProperty<string?> TitleProperty = AvaloniaProperty.Register<InspectorV3Section, string?>(nameof(Title));

    /// <summary>A fixed name for the header toggle, for a section whose title is a live count; without it the toggle reads the title.</summary>
    public static readonly StyledProperty<string?> ToggleNameProperty = AvaloniaProperty.Register<InspectorV3Section, string?>(nameof(ToggleName));

    public static readonly StyledProperty<string?> SummaryProperty = AvaloniaProperty.Register<InspectorV3Section, string?>(nameof(Summary));
    public static readonly StyledProperty<Control?> BadgeProperty = AvaloniaProperty.Register<InspectorV3Section, Control?>(nameof(Badge));
    public static readonly StyledProperty<Control?> ActionProperty = AvaloniaProperty.Register<InspectorV3Section, Control?>(nameof(Action));
    public static readonly StyledProperty<Control?> BodyProperty = AvaloniaProperty.Register<InspectorV3Section, Control?>(nameof(Body));
    public static readonly StyledProperty<bool> IsEmptyProperty = AvaloniaProperty.Register<InspectorV3Section, bool>(nameof(IsEmpty));
    public static readonly StyledProperty<bool> IsAutoClosedProperty = AvaloniaProperty.Register<InspectorV3Section, bool>(nameof(IsAutoClosed));
    public static readonly StyledProperty<bool?> ManualOpenProperty = AvaloniaProperty.Register<InspectorV3Section, bool?>(nameof(ManualOpen));

    /// <summary>How much spare height the body may take when the panel fits (the design's elastic part); 0 takes none.</summary>
    public static readonly StyledProperty<double> ElasticCapProperty = AvaloniaProperty.Register<InspectorV3Section, double>(nameof(ElasticCap));

    /// <summary>The narrowest width at which the body takes spare height; narrower, it keeps its own height.</summary>
    public static readonly StyledProperty<double> ElasticMinWidthProperty =
        AvaloniaProperty.Register<InspectorV3Section, double>(nameof(ElasticMinWidth));

    /// <summary>The header row's height; a closed section is this plus its border.</summary>
    public const double HeaderHeight = 32;

    private readonly SectionLayout _layout;
    private readonly ContentControl _badge = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly ContentControl _action = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _title = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _summary = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly Avalonia.Controls.Shapes.Path _chevron;
    private readonly Button _toggle;
    private readonly Decorator _body = new();
    private readonly WholeOrNothing _summaryBox;

    public InspectorV3Section()
    {
        _summaryBox = new WholeOrNothing { Child = _summary };
        _chevron = new Avalonia.Controls.Shapes.Path
        {
            Data = Geometry.Parse("M6,9 L12,15 L18,9"), StrokeThickness = 1.6, StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round,
            Width = 14, Height = 14, Stretch = Stretch.None, RenderTransform = new ScaleTransform(14 / 24.0, 14 / 24.0),
            RenderTransformOrigin = new RelativePoint(0, 0, RelativeUnit.Relative)
        };
        _chevron.Bind(Avalonia.Controls.Shapes.Shape.StrokeProperty, this.GetResourceObservable("V3Muted"));
        var chevronBox = new Panel { Width = 14, Height = 14, Children = { _chevron }, RenderTransformOrigin = RelativePoint.Center };
        _toggle = new Button { Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Children = { chevronBox, _title } } };
        _toggle.Classes.Add("tg");
        _toggle.Bind(ThemeProperty, this.GetResourceObservable("V3Button"));
        _toggle.Click += (_, _) => ManualOpen = IsClosed;
        _summary.Bind(TextBlock.ForegroundProperty, this.GetResourceObservable("V3Muted"));
        var header = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto"), ColumnSpacing = 6, Margin = new Thickness(2, 0, 6, 0), Height = HeaderHeight,
            Children = { _toggle, _badge, _summaryBox, _action }
        };
        Grid.SetColumn(_badge, 1);
        Grid.SetColumn(_summaryBox, 2);
        Grid.SetColumn(_action, 3);
        _layout = new SectionLayout(header, _body);
        Child = _layout;
        Classes.Add("V3Card");
        this.Bind(ThemeProperty, this.GetResourceObservable("V3Card"));
        _chevronBox = chevronBox;
        Sync();
    }

    private readonly Panel _chevronBox;

    public string? Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string? ToggleName
    {
        get => GetValue(ToggleNameProperty);
        set => SetValue(ToggleNameProperty, value);
    }

    public string? Summary
    {
        get => GetValue(SummaryProperty);
        set => SetValue(SummaryProperty, value);
    }

    public Control? Badge
    {
        get => GetValue(BadgeProperty);
        set => SetValue(BadgeProperty, value);
    }

    public Control? Action
    {
        get => GetValue(ActionProperty);
        set => SetValue(ActionProperty, value);
    }

    [Content]
    public Control? Body
    {
        get => GetValue(BodyProperty);
        set => SetValue(BodyProperty, value);
    }

    /// <summary>Nothing is set in it, so the flow may close it to make room.</summary>
    public bool IsEmpty
    {
        get => GetValue(IsEmptyProperty);
        set => SetValue(IsEmptyProperty, value);
    }

    /// <summary>Closed by the flow because the panel is short and it is empty.</summary>
    public bool IsAutoClosed
    {
        get => GetValue(IsAutoClosedProperty);
        set => SetValue(IsAutoClosedProperty, value);
    }

    /// <summary>The user's own choice from the chevron; null until they make one.</summary>
    public bool? ManualOpen
    {
        get => GetValue(ManualOpenProperty);
        set => SetValue(ManualOpenProperty, value);
    }

    public double ElasticCap
    {
        get => GetValue(ElasticCapProperty);
        set => SetValue(ElasticCapProperty, value);
    }

    public double ElasticMinWidth
    {
        get => GetValue(ElasticMinWidthProperty);
        set => SetValue(ElasticMinWidthProperty, value);
    }

    /// <summary>The spare height the body may take at <paramref name="width" />.</summary>
    public double ElasticAt(double width) => width >= ElasticMinWidth ? ElasticCap : 0;

    public bool IsClosed => !(ManualOpen ?? !IsAutoClosed);

    /// <summary>The section's height when open, border included, at the width it was last measured.</summary>
    public double OpenHeight => _layout.OpenHeight + BorderThickness.Top + BorderThickness.Bottom;

    /// <summary>The section's height when closed.</summary>
    public double ClosedHeight => HeaderHeight + BorderThickness.Top + BorderThickness.Bottom;

    /// <summary>Extra height the flow gives the body's end so a column ends flush.</summary>
    public double Grow
    {
        get => _layout.Grow;
        set
        {
            if (Math.Abs(_layout.Grow - value) < 0.5) return;
            _layout.Grow = value;
            _layout.InvalidateMeasure();
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TitleProperty || change.Property == ToggleNameProperty || change.Property == SummaryProperty || change.Property == BadgeProperty ||
            change.Property == ActionProperty || change.Property == BodyProperty || change.Property == IsAutoClosedProperty ||
            change.Property == ManualOpenProperty)
        {
            Sync();
        }
    }

    private void Sync()
    {
        _title.Text = Title;
        _summary.Text = Summary;
        _badge.Content = Badge;
        _badge.IsVisible = Badge is not null;
        _action.Content = Action;
        _body.Child = Body;
        AutomationProperties.SetName(_toggle, ToggleName ?? Title ?? "");
        _layout.IsClosed = IsClosed;
        _body.IsEnabled = !IsClosed;
        _chevronBox.RenderTransform = IsClosed ? new RotateTransform(-90) : null;
    }

    /// <summary>
    ///     Shows its text whole or not at all: a summary cut to "string …" says nothing, so where the header has no room
    ///     for all of it the summary steps aside and the title and the action keep their room.
    /// </summary>
    private sealed class WholeOrNothing : Decorator
    {
        protected override Size MeasureOverride(Size availableSize)
        {
            if (Child is not { } child) return default;
            child.Measure(Size.Infinity);
            return new Size(Math.Min(child.DesiredSize.Width, availableSize.Width), Math.Min(child.DesiredSize.Height, availableSize.Height));
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            if (Child is not { } child) return finalSize;
            var fits = child.DesiredSize.Width <= finalSize.Width + 0.5;
            child.Opacity = fits ? 1 : 0;
            child.Arrange(fits ? new Rect(0, (finalSize.Height - child.DesiredSize.Height) / 2, child.DesiredSize.Width, child.DesiredSize.Height) : default);
            return finalSize;
        }
    }

    /// <summary>The header over the body; it measures the body even while closed and then clips it away.</summary>
    private sealed class SectionLayout : Panel
    {
        private readonly Control _header;
        private readonly Control _body;
        private bool _closed;

        public SectionLayout(Control header, Control body)
        {
            _header = header;
            _body = body;
            Children.Add(header);
            Children.Add(body);
            ClipToBounds = true;
        }

        public double OpenHeight { get; private set; }

        public double Grow { get; set; }

        public bool IsClosed
        {
            get => _closed;
            set
            {
                if (_closed == value) return;
                _closed = value;
                InvalidateMeasure();
            }
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            _header.Measure(new Size(availableSize.Width, HeaderHeight));
            _body.Measure(new Size(Math.Max(0, availableSize.Width - 20), double.PositiveInfinity));
            OpenHeight = HeaderHeight + _body.DesiredSize.Height + 8;
            var width = double.IsInfinity(availableSize.Width) ? Math.Max(_header.DesiredSize.Width, _body.DesiredSize.Width + 20) : availableSize.Width;
            return new Size(width, _closed ? HeaderHeight : OpenHeight + Grow);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            _header.Arrange(new Rect(0, 0, finalSize.Width, HeaderHeight));
            _body.Arrange(new Rect(10, HeaderHeight, Math.Max(0, finalSize.Width - 20), _body.DesiredSize.Height + Grow));
            return finalSize;
        }
    }
}
