using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using DotCharter.Presentation.Screens.Editor.InspectorV2;
using DotCharter.UI.Controls.Themes;

namespace DotCharter.UI.Views.Editor.InspectorV3;

/// <summary>The v3 sound head: what is selected, its findings pill, the queue stepper, the strings filter and the queue picker.</summary>
public partial class InspectorV3HeadView : UserControl
{
    /// <summary>The side dock's arrangement: the summary on a line of its own (see <c>InspectorV3HeadPanel.IsSide</c>).</summary>
    public static readonly StyledProperty<bool> IsSideProperty = AvaloniaProperty.Register<InspectorV3HeadView, bool>(nameof(IsSide));

    /// <summary>The strings filter; layout C's table edits every string on its own row, so it leaves the filter out.</summary>
    public static readonly StyledProperty<bool> ShowsScopeProperty =
        AvaloniaProperty.Register<InspectorV3HeadView, bool>(nameof(ShowsScope), true);

    private InspectorSoundViewModel? _vm;

    public InspectorV3HeadView() => InitializeComponent();

    public bool ShowsScope
    {
        get => GetValue(ShowsScopeProperty);
        set => SetValue(ShowsScopeProperty, value);
    }

    public bool IsSide
    {
        get => GetValue(IsSideProperty);
        set => SetValue(IsSideProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsSideProperty) V3HeadLine.IsSide = IsSide;
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        Follow(DataContext as InspectorSoundViewModel);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Follow(DataContext as InspectorSoundViewModel);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Follow(null);
    }

    private void Follow(InspectorSoundViewModel? vm)
    {
        _vm?.PropertyChanged -= OnSoundChanged;
        _vm = vm;
        _vm?.PropertyChanged += OnSoundChanged;
        PaintName();
    }

    private void OnSoundChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(InspectorSoundViewModel.NoteRow) or nameof(InspectorSoundViewModel.Board)) PaintName();
    }

    /// <summary>A note's pitch wears its string's colour, as the design's head does; a chord's name stays plain.</summary>
    private void PaintName()
    {
        if (_vm is { IsNote: true, NoteRow: { } row, Board: { } board }) V3HeadName.Foreground = ChartTheme.StringBrushFor(row.Index, board.Colors);
        else V3HeadName.ClearValue(TextBlock.ForegroundProperty);
    }

    /// <summary>The name's brush now, for tests.</summary>
    public IBrush? NameBrush => V3HeadName.Foreground;
}
