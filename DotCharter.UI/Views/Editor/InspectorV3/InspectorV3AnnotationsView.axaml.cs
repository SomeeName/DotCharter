using System.ComponentModel;
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.VisualTree;
using Avalonia;
using DotCharter.UI.ViewModels.Editor.Inspector;

namespace DotCharter.UI.Views.Editor.InspectorV3;

/// <summary>
///     The v3 Annotations area over <see cref="AnnotationsInspectorViewModel" />. The detail stands beside the list on a
///     wide bottom dock, else under the current line (<see cref="InspectorV3DetailPlacer" />); a draft takes the detail's
///     place, at the top of the list when there is no card beside it.
/// </summary>
public partial class InspectorV3AnnotationsView : UserControl
{
    private readonly InspectorV3AnnotationDetailView _detail = new();
    private readonly InspectorV3DetailPlacer _placer;
    private AnnotationsInspectorViewModel? _annotations;

    public InspectorV3AnnotationsView()
    {
        InitializeComponent();
        _placer = new InspectorV3DetailPlacer(this, V3AnnScroll, V3AnnListScroll, V3AnnDetailScroll,
            V3AnnRows, "V3AnnInlineHost", V3AnnDetailCard, V3AnnBesideHost, _detail,
            () => _annotations is { IsDrafting: false } a ? a.SelectedAnnotation : null);
        _placer.Placed += AfterPlace;
    }

    internal InspectorV3AnnotationDetailView Detail => _detail;

    internal bool IsBeside => _placer.IsBeside;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Follow(DataContext as AnnotationsInspectorViewModel);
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
        if (TopLevel.GetTopLevel(this) is not null) Follow(DataContext as AnnotationsInspectorViewModel);
        _placer.Request();
    }

    private void Follow(AnnotationsInspectorViewModel? annotations)
    {
        if (ReferenceEquals(annotations, _annotations)) return;
        _annotations?.PropertyChanged -= OnChanged;
        _annotations?.VisibleAnnotations.CollectionChanged -= OnListChanged;
        _annotations = annotations;
        _annotations?.PropertyChanged += OnChanged;
        _annotations?.VisibleAnnotations.CollectionChanged += OnListChanged;
        _detail.DataContext = annotations;
    }

    private void OnListChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) => _placer.Request();

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AnnotationsInspectorViewModel.SelectedAnnotation) or nameof(AnnotationsInspectorViewModel.IsDrafting))
            _placer.Request();
    }

    private void OnFilter(object? sender, RoutedEventArgs e)
    {
        if (_annotations is not null && sender is Button { Tag: string tag } && int.TryParse(tag, NumberStyles.Integer, CultureInfo.InvariantCulture, out var filter))
            _annotations.FilterIndex = filter;
    }

    private void OnRow(object? sender, RoutedEventArgs e)
    {
        if (_annotations is null || sender is not Control { DataContext: ChartAnnotation annotation }) return;
        _annotations.IsDrafting = false;
        _annotations.SelectedAnnotation = annotation;
    }

    /// <summary>Marks the current line, and puts a draft at the top of the list (or keeps the card for it).</summary>
    private void AfterPlace()
    {
        var drafting = _annotations?.IsDrafting == true;
        // The side dock packs the head from the left; the bottom dock puts the tabs and the verb at the right.
        V3AnnHeadTools.HorizontalAlignment = _placer.IsSideDock ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        foreach (var row in V3AnnRows.GetVisualDescendants().OfType<Button>().Where(b => b.Name == "V3AnnRow"))
            row.Classes.Set("on", !drafting && ReferenceEquals(row.DataContext, _annotations?.SelectedAnnotation));
        if (drafting && _placer.InCard) V3AnnDetailCard.IsVisible = true;
        var inList = drafting && !_placer.InCard;
        if (!inList && ReferenceEquals(V3AnnDraftHost.Content, _detail)) V3AnnDraftHost.Content = null;
        if (inList) InspectorV3DetailPlacer.Release(_detail, V3AnnDraftHost);
        if (inList) V3AnnDraftHost.Content = _detail;
        V3AnnDraftHost.IsVisible = inList;
    }
}
