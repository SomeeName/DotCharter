using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using DotCharter.Services.Editing.Catalog;
using DotCharter.UI.ViewModels.Editor;

namespace DotCharter.UI.Views.Editor.InspectorV3;

/// <summary>
///     The v3 Riff library over <see cref="PhraseCatalogViewModel" />, the classic pane's view model and commands. The
///     detail stands beside the list on a wide bottom dock, else under the selected line
///     (<see cref="InspectorV3DetailPlacer" />). The list and detail cards fill the area's height, so the preview takes
///     the spare height as the design's does.
/// </summary>
public partial class InspectorV3RiffsView : UserControl
{
    private readonly InspectorV3RiffDetailView _detail = new();
    private readonly InspectorV3DetailPlacer _placer;
    private PhraseCatalogViewModel? _riffs;

    public InspectorV3RiffsView()
    {
        InitializeComponent();
        _placer = new InspectorV3DetailPlacer(this, V3RiffScroll, V3RiffListScroll, V3RiffDetailScroll,
            V3RiffRows, "V3RiffInlineHost", V3RiffDetailCard, V3RiffBesideHost, _detail,
            () => _riffs?.SelectedEntry);
        _placer.Placed += AfterPlace;
        V3RiffScroll.SizeChanged += (_, e) => V3RiffBand.MinHeight = Math.Max(0, e.NewSize.Height - 16);
    }

    internal InspectorV3RiffDetailView Detail => _detail;

    internal bool IsBeside => _placer.IsBeside;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Follow(DataContext as PhraseCatalogViewModel);
        _placer.Attach();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Follow(null);
        _placer.Detach();
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (TopLevel.GetTopLevel(this) is not null) Follow(DataContext as PhraseCatalogViewModel);
        _placer.Request();
    }

    private void Follow(PhraseCatalogViewModel? riffs)
    {
        if (ReferenceEquals(riffs, _riffs)) return;
        _riffs?.PropertyChanged -= OnChanged;
        _riffs?.Entries.CollectionChanged -= OnListChanged;
        _riffs?.FocusSearchRequested -= FocusFind;
        _riffs = riffs;
        _riffs?.PropertyChanged += OnChanged;
        _riffs?.Entries.CollectionChanged += OnListChanged;
        _riffs?.FocusSearchRequested += FocusFind;
        _detail.DataContext = riffs;
        // The library load waits for the first idle turn; a tab opened before it fills the list here (the service caches).
        riffs?.EnsureLoaded();
    }

    private void OnListChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) => _placer.Request();

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PhraseCatalogViewModel.SelectedEntry)) _placer.Request();
    }

    private void OnRow(object? sender, RoutedEventArgs e)
    {
        if (_riffs is not null && sender is Control { DataContext: PhraseCatalogEntry entry }) _riffs.SelectedEntry = entry;
    }

    /// <summary>Enter in the find box pastes the riff it names (EOF's paste by name), as in the classic pane.</summary>
    private void OnFindKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || _riffs is null) return;
        _riffs.PasteByNameCommand.Execute(null);
        e.Handled = true;
    }

    /// <summary>The find-riff keybind: the box takes focus when this area is the one on screen.</summary>
    private void FocusFind()
    {
        if (!IsEffectivelyVisible) return;
        V3RiffFind.Focus();
        V3RiffFind.SelectAll();
    }

    /// <summary>Marks the selected line.</summary>
    private void AfterPlace()
    {
        foreach (var row in V3RiffRows.GetVisualDescendants().OfType<Button>().Where(b => b.Name == "V3RiffRow"))
            row.Classes.Set("on", ReferenceEquals(row.DataContext, _riffs?.SelectedEntry));
    }
}
