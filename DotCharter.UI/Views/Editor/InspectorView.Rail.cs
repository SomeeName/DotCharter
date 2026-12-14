using System.ComponentModel;
using Avalonia.Controls;
using DotCharter.Presentation.Screens.Editor.InspectorV2;
using DotCharter.UI.Diagnostics;
using DotCharter.UI.ViewModels.Editor;
using DotCharter.UI.Views.Editor.InspectorV2;
using DotCharter.UI.Views.Editor.InspectorV3;

namespace DotCharter.UI.Views.Editor;

/// <summary>Where the v3 rail stands and which shape it takes: it follows the dock and the layout, never the panel's width.</summary>
public partial class InspectorView
{
    private InspectorLayoutChoice? _railLayouts;
    private InspectorScrollMemory? _scrollMemory;

    /// <summary>Where each page scroller stood, per rail area and selection kind (for tests).</summary>
    internal InspectorScrollMemory ScrollMemory => _scrollMemory ??= new InspectorScrollMemory(this);

    /// <summary>The rail's shape for <paramref name="dock" /> and layout <paramref name="key" />. The width never changes it:
    ///     the bottom A column stays the narrow icon and caption rail however wide the panel grows.</summary>
    public static InspectorV3RailMode RailModeFor(InspectorDock dock, string key) => (dock, key) switch
    {
        (InspectorDock.Bottom, "A") => InspectorV3RailMode.Column,
        (InspectorDock.Bottom, "B") => InspectorV3RailMode.Tabs,
        (InspectorDock.Side, "A" or "B") => InspectorV3RailMode.Top,
        _ => InspectorV3RailMode.Slim
    };

    private void WatchRail(InspectorViewModel? vm)
    {
        ScrollMemory.Watch(vm);
        var layouts = vm?.SoundV2.Layouts;
        if (ReferenceEquals(layouts, _railLayouts)) return;
        _railLayouts?.PropertyChanged -= OnRailLayoutChanged;
        _railLayouts = layouts;
        _railLayouts?.PropertyChanged += OnRailLayoutChanged;
        PlaceRail();
    }

    private void OnRailLayoutChanged(object? sender, PropertyChangedEventArgs e)
    {
        // what a Classic <-> v2 switch costs on this box, in the app log.
        if (e.PropertyName == nameof(InspectorLayoutChoice.IsV2)) SurfaceShowTiming.Begin("Inspector layout switch");
        PlaceRail();
        // a layout switch empties the hidden tabs' slots: rewarm them off the click.
        RequestTabRewarm();
    }

    /// <summary>The v3 rail, or null while Classic is picked and the slot holds nothing.</summary>
    internal InspectorV3RailView? Rail => InspectorV3RailSlot.Child as InspectorV3RailView;

    private void PlaceRail()
    {
        // The choice has no selection for a moment while it swaps docks.
        if (_railLayouts is not { Selected: { } selected } layouts) return;
        var mode = RailModeFor(layouts.Dock, selected.Key);
        // the rail exists only while a v2 layout is picked; Classic has none and keeps the side-by-side grid.
        var row = false;
        if (Rail is { } rail)
        {
            rail.IsSide = layouts.Dock == InspectorDock.Side;
            rail.Mode = mode;
            row = rail.IsRow;
        }
        Grid.SetRow(InspectorV3RailSlot, 0);
        Grid.SetRowSpan(InspectorV3RailSlot, row ? 1 : 2);
        Grid.SetColumnSpan(InspectorV3RailSlot, row ? 2 : 1);
        Grid.SetColumn(InspectorTabPanels, row ? 0 : 1);
        Grid.SetColumnSpan(InspectorTabPanels, row ? 2 : 1);
    }
}
