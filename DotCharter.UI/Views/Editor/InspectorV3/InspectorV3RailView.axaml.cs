using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using DotCharter.UI.ViewModels.Editor;
using DotCharter.UI.ViewModels.Shell;

namespace DotCharter.UI.Views.Editor.InspectorV3;

/// <summary>The shapes the v3 rail takes, one per layout family.</summary>
public enum InspectorV3RailMode
{
    /// <summary>Bottom A: a 56 px column, icon over caption, at every panel width.</summary>
    Column,

    /// <summary>Bottom C and D, side C and D: a 44 px column of icons.</summary>
    Slim,

    /// <summary>Bottom B: a 30 px tab row on top, icon beside caption (icons only when they do not fit).</summary>
    Tabs,

    /// <summary>Side A and B: a 42 px row on top, icon over a small caption, the pin at the end (icons only under 420 px).</summary>
    Top
}

/// <summary>The v3 rail of Inspector areas; a click opens the area its tag names.</summary>
public partial class InspectorV3RailView : UserControl
{
    public static readonly StyledProperty<InspectorV3RailMode> ModeProperty =
        AvaloniaProperty.Register<InspectorV3RailView, InspectorV3RailMode>(nameof(Mode));

    public static readonly StyledProperty<bool> IsSideProperty = AvaloniaProperty.Register<InspectorV3RailView, bool>(nameof(IsSide));

    private const int Areas = 8;
    private SideInspectorViewModel? _side;
    private InspectorViewModel? _vm;
    private bool _iconsOnly;

    public InspectorV3RailView()
    {
        InitializeComponent();
        Apply();
        SizeChanged += (_, _) => FitCaptions();
    }

    public InspectorV3RailMode Mode
    {
        get => GetValue(ModeProperty);
        set => SetValue(ModeProperty, value);
    }

    /// <summary>The side dock: the rail carries the pin, at the end of the top row or at the foot of the slim column.</summary>
    public bool IsSide
    {
        get => GetValue(IsSideProperty);
        set => SetValue(IsSideProperty, value);
    }

    /// <summary>True when the rail stands on top of the panel rather than down its left edge.</summary>
    public bool IsRow => Mode is InspectorV3RailMode.Tabs or InspectorV3RailMode.Top;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ModeProperty || change.Property == IsSideProperty) Apply();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Watch(DataContext as InspectorViewModel);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (this.IsAttachedToVisualTree()) Watch(DataContext as InspectorViewModel);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Watch(null);
    }

    private void Watch(InspectorViewModel? vm)
    {
        _vm?.SoundV2.PropertyChanged -= OnPanelChanged;
        _vm = vm;
        _vm?.SoundV2.PropertyChanged += OnPanelChanged;
        Follow(_vm?.SoundV2.Side);
    }

    private void OnPanelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == "Side") Follow(_vm?.SoundV2.Side);
    }

    private void Follow(SideInspectorViewModel? side)
    {
        _side?.PropertyChanged -= OnSideChanged;
        _side = side;
        _side?.PropertyChanged += OnSideChanged;
        ShowPin();
    }

    private void OnSideChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SideInspectorViewModel.IsPinned)) ShowPin();
    }

    /// <summary>The pin reads as "pinned" (lit, plain pin) or "slides out" (crossed pin); its name says what a click does.</summary>
    private void ShowPin()
    {
        var pinned = _side?.IsPinned ?? false;
        RailPin.Classes.Set("on", pinned);
        // Off the tree (a detach) the icons are out of reach; the next attach shows the pin again.
        if (this.TryFindResource(pinned ? "V3IconPin" : "V3IconUnpin", out var icon) && icon is Geometry geometry) RailPinIcon.Data = geometry;
        var tip = (pinned ? RailUnpinName : RailPinName).Text;
        AutomationProperties.SetName(RailPin, tip);
        ToolTip.SetTip(RailPin, tip);
    }

    private void Apply()
    {
        var mode = Mode;
        var row = IsRow;
        var top = mode == InspectorV3RailMode.Top;
        V3Rail.Width = mode switch
        {
            InspectorV3RailMode.Column => 56,
            InspectorV3RailMode.Slim => 44,
            _ => double.NaN
        };
        V3Rail.BorderThickness = row ? new Thickness(0, 0, 0, 1) : new Thickness(0, 0, 1, 0);
        V3Rail.Padding = mode switch
        {
            InspectorV3RailMode.Tabs => new Thickness(4, 0),
            InspectorV3RailMode.Top => new Thickness(2, 0),
            _ => new Thickness(0, 4)
        };
        V3RailButtons.Orientation = row ? Orientation.Horizontal : Orientation.Vertical;
        V3RailButtons.IsEqual = top;
        V3RailButtons.ItemExtent = mode switch
        {
            InspectorV3RailMode.Column => 44,
            InspectorV3RailMode.Tabs => 30,
            InspectorV3RailMode.Top => 42,
            _ => 36
        };
        // The pin closes the top row with a rule on its left; on the slim column it sits at the foot with a rule above.
        RailPin.IsVisible = top || IsSide && mode == InspectorV3RailMode.Slim;
        RailPin.Width = top ? 34 : double.NaN;
        RailPin.Height = top ? double.NaN : 36;
        RailPin.BorderThickness = top ? new Thickness(1, 0, 0, 0) : new Thickness(0, 1, 0, 0);
        _iconsOnly = false;
        for (var i = 0; i < Areas; i++) Style(i);
        FitCaptions();
    }

    private void Style(int i)
    {
        var mode = Mode;
        var row = IsRow;
        var top = mode == InspectorV3RailMode.Top;
        var label = this.Get<StackPanel>($"RailLabel{i}");
        var icon = this.Get<Viewbox>($"RailIcon{i}");
        var caption = this.Get<TextBlock>($"RailShort{i}");
        var bar = this.Get<Border>($"RailBar{i}");
        var sideways = mode == InspectorV3RailMode.Tabs;
        label.Orientation = sideways ? Orientation.Horizontal : Orientation.Vertical;
        label.Spacing = sideways ? 6 : 1;
        label.HorizontalAlignment = HorizontalAlignment.Center;
        label.Margin = sideways ? new Thickness(8, 0) : default;
        icon.Width = icon.Height = mode == InspectorV3RailMode.Tabs ? 16 : 18;
        caption.IsVisible = mode is InspectorV3RailMode.Column or InspectorV3RailMode.Tabs or InspectorV3RailMode.Top && !_iconsOnly;
        caption.FontSize = mode == InspectorV3RailMode.Top ? 10 : 12;
        Tip(i);
        caption.VerticalAlignment = VerticalAlignment.Center;
        bar.Width = row ? double.NaN : 2;
        bar.Height = row ? 2 : double.NaN;
        bar.HorizontalAlignment = row ? HorizontalAlignment.Stretch : HorizontalAlignment.Left;
        bar.VerticalAlignment = row ? VerticalAlignment.Bottom : VerticalAlignment.Stretch;
        if (i != 4) return;
        RailDot.HorizontalAlignment = top ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        RailDot.Margin = mode switch
        {
            InspectorV3RailMode.Column => new Thickness(33, 6, 0, 0),
            InspectorV3RailMode.Tabs => new Thickness(20, 4, 0, 0),
            InspectorV3RailMode.Top => new Thickness(18, 6, 0, 0),
            _ => new Thickness(26, 5, 0, 0)
        };
    }

    /// <summary>A tab row whose captions do not fit, and a top row under 420 px, show icons only.</summary>
    private void FitCaptions()
    {
        var icons = Mode switch
        {
            InspectorV3RailMode.Top => Bounds.Width is > 0 and < 420,
            InspectorV3RailMode.Tabs => Bounds.Width > 0 && Needed() > Bounds.Width - 8,
            _ => false
        };
        if (icons == _iconsOnly) return;
        _iconsOnly = icons;
        if (Mode == InspectorV3RailMode.Top) V3RailButtons.ItemExtent = icons ? 36 : 42;
        for (var i = 0; i < Areas; i++)
        {
            this.Get<TextBlock>($"RailShort{i}").IsVisible = !icons;
            Tip(i);
        }
    }

    /// <summary>An area's hover text: its full name, except while its caption already shows exactly that.</summary>
    private void Tip(int i)
    {
        var button = this.Get<Button>($"Rail{i}");
        var caption = this.Get<TextBlock>($"RailShort{i}");
        var name = AutomationProperties.GetName(button);
        ToolTip.SetTip(button, caption.IsVisible && caption.Text == name ? null : name);
    }

    /// <summary>The width the tab row needs with every caption shown.</summary>
    private double Needed()
    {
        var sum = 0.0;
        for (var i = 0; i < Areas; i++)
        {
            var caption = this.Get<TextBlock>($"RailShort{i}");
            var text = new FormattedText(caption.Text ?? "", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface(caption.FontFamily), caption.FontSize, null);
            sum += 16 + 6 + text.Width + 16 + Controls.InspectorV3.InspectorV3RailPanel.Spacing;
        }
        return sum;
    }

    private void Rail_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag } && DataContext is InspectorViewModel vm
            && int.TryParse(tag, NumberStyles.Integer, CultureInfo.InvariantCulture, out var index))
        {
            vm.SelectedTabIndex = index;
        }
    }
}
