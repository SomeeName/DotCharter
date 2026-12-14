using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.VisualTree;
using DotCharter.UI.ViewModels.Editor.Inspector;

namespace DotCharter.UI.Views.Editor.Inspector;

/// <summary>The Issues tab's "AI proposals" block: every binding is to <c>ChartProposalsViewModel</c>.</summary>
public partial class ChartProposalsView : UserControl
{
    private ChartProposalsViewModel? _vm;

    public ChartProposalsView() => InitializeComponent();

    // Opening or closing "Choose steps" changes the height the host allows the block; the host measures again.
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        _vm?.PropertyChanged -= OnVmChanged;
        _vm = DataContext as ChartProposalsViewModel;
        _vm?.PropertyChanged += OnVmChanged;
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ChartProposalsViewModel.IsChoosingSteps)) return;
        // The host sets this block's MaxHeight inside its own MeasureOverride, so every ancestor up to it measures again.
        foreach (var layoutable in this.GetVisualAncestors().OfType<Layoutable>().Prepend(this))
        {
            layoutable.InvalidateMeasure();
            if (layoutable is IssuesInspectorView or InspectorV3.InspectorV3IssuesView) break;
        }
    }
}
