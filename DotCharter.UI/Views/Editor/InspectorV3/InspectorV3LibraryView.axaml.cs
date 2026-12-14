using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using DotCharter.UI.Controls.InspectorV3;
using DotCharter.UI.ViewModels.Editor;
using DotCharter.UI.ViewModels.Editor.Inspector;

namespace DotCharter.UI.Views.Editor.InspectorV3;

/// <summary>
///     The v3 Chord library section: fills the list whenever its section comes on screen (nothing else keeps it current
///     outside the classic Library page) and draws the picked template on the board, as the Chord area draws its shape.
/// </summary>
public partial class InspectorV3LibraryView : UserControl
{
    /// <summary>The board's string row when the panel has no room to spare (the board's usual row is 22 px).</summary>
    public const double ShortRow = 14;

    /// <summary>How much spare height the board may take: back up to its usual 22 px rows on six strings.</summary>
    public const double BoardGrowth = 6 * (22 - ShortRow);

    private InspectorV3Section? _section;
    private InspectorViewModel? _vm;

    public InspectorV3LibraryView() => InitializeComponent();

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _section = this.FindAncestorOfType<InspectorV3Section>();
        _section?.PropertyChanged += OnSectionChanged;
        FillIfShown();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _section?.PropertyChanged -= OnSectionChanged;
        _section = null;
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        _vm?.Library.PropertyChanged -= OnLibraryChanged;
        _vm = DataContext as InspectorViewModel;
        _vm?.Library.PropertyChanged += OnLibraryChanged;
        FillIfShown();
        ShowBoard();
    }

    private void OnSectionChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == IsVisibleProperty) FillIfShown();
    }

    private void OnLibraryChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ChordLibraryViewModel.Selected) or nameof(ChordLibraryViewModel.Entries)) ShowBoard();
    }

    private void FillIfShown()
    {
        if (_section is { IsVisible: true }) _vm?.Library.Refresh();
    }

    /// <summary>The picked template on the board, in the open arrangement's strings and colours.</summary>
    private void ShowBoard()
    {
        if (_vm?.Library.Selected?.Template is not { } picked)
        {
            V3LibraryBoard.State = null;
            return;
        }
        var colors = _vm.Library.StringColors;
        V3LibraryBoard.State = InspectorV3ShapeDetailView.Board(picked, colors.StringCount, colors, _vm.StringLabels);
    }
}
