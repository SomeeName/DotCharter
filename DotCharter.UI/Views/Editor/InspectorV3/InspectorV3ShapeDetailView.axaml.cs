using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Interactivity;
using DotCharter.Presentation.Contracts.Editor;
using DotCharter.Presentation.Screens.Editor.InspectorV2;

namespace DotCharter.UI.Views.Editor.InspectorV3;

/// <summary>The v3 Chord area's shape detail: draws the current shape on the v3 board and commits a typed name on leave.</summary>
public partial class InspectorV3ShapeDetailView : UserControl
{
    private IShapePanelRow? _row;
    private IReadOnlyList<string> _labels = [];

    public InspectorV3ShapeDetailView()
    {
        InitializeComponent();
        V3ShapeName.LostFocus += OnNameLostFocus;
    }

    /// <summary>The open arrangement's string names, low string first; a shape with more strings numbers the rest.</summary>
    public IReadOnlyList<string> Labels
    {
        get => _labels;
        set
        {
            _labels = value;
            ShowBoard();
        }
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        _row?.PropertyChanged -= OnRowChanged;
        _row = DataContext as IShapePanelRow;
        _row?.PropertyChanged += OnRowChanged;
        ShowBoard();
    }

    private void OnRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(IShapePanelRow.Diagram) or nameof(IShapePanelRow.FretsText)) ShowBoard();
    }

    private void ShowBoard() => V3ShapeBoard.State = _row is null ? null : Board(_row, _labels);

    /// <summary>The shape as the v3 board draws it: a dot with its finger on every fretted string, open and muted strings at the nut.</summary>
    internal static InspectorBoardState Board(IShapePanelRow row, IReadOnlyList<string> labels) =>
        Board(row.Diagram, row.StringCount, row.ColorLayout, labels);

    /// <summary>A chord template on the v3 board, <paramref name="count" /> strings in the given colours.</summary>
    internal static InspectorBoardState Board(ChordTemplate diagram, int count, StringColorLayout colors, IReadOnlyList<string> labels)
    {
        var frets = Enumerable.Range(0, count).Select(i => diagram.GetFret(i) is var f && f >= 0 ? f : (int?)null).ToList();
        var dots = Enumerable.Range(0, count).Where(i => frets[i] is > 0)
            .Select(i => new InspectorBoardDot(i, frets[i]!.Value, PendingEditText.Finger(diagram.GetFinger(i) is var g && g >= 0 ? g : null), 0, false, false))
            .ToList();
        var played = dots.Select(d => d.Fret).ToList();
        return new InspectorBoardState(Enumerable.Range(0, count).Select(i => i < labels.Count ? labels[i] : (i + 1).ToString()).ToList(), colors)
        {
            Frets = frets,
            Dots = dots,
            FirstFret = played.Count > 0 ? played.Min() : 1
        };
    }

    private void OnNameLostFocus(object? sender, RoutedEventArgs e) => _row?.CommitNameCommand.Execute(null);
}
