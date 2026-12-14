using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DotCharter.UI.Diagnostics;

namespace DotCharter.UI.Views.Editor;

/// <summary>
///     One Inspector tab body that is either the Classic tree or the v3 tree, by the dock's layout choice
///     (<see cref="ShowsV3" />). Only the chosen tree exists: a layout switch drops the other tree and builds the
///     chosen one from its template, so the hidden tree costs no construction time and keeps no
///     subscriptions alive.
/// </summary>
/// <remarks>
///     <para>
///         The first tree is built when the slot is first measured or when the prewarm asks for it
///         (<see cref="EnsureBuilt" />), not in the constructor: by then the binding to the dock's choice has its
///         real value, so someone who uses a v2 layout never builds Classic first.
///     </para>
///     <para>
///         A layout switch swaps the tree on the slot's next measure: the tab on screen drops its old tree at once
///         and builds the new one in the same layout pass; a hidden tab keeps its old tree until the prewarm or a
///         rewarm measures it (<c>InspectorView</c> asks its tab rewarmers after every layout change). Letting go of a
///         big Classic tree costs time too (up to 70 ms for the Song tab, measured), so the click pays for one tree only.
///     </para>
///     <para>
///         A dropped tree's scroll positions are kept per layout and put back when that layout's tree is built
///         again, so switching layouts and back leaves each list where it was, as it did when both trees stayed alive.
///     </para>
/// </remarks>
public sealed class InspectorLayoutSlot : Decorator
{
    public static readonly StyledProperty<bool> ShowsV3Property =
        AvaloniaProperty.Register<InspectorLayoutSlot, bool>(nameof(ShowsV3));

    public static readonly StyledProperty<IDataTemplate?> ClassicProperty =
        AvaloniaProperty.Register<InspectorLayoutSlot, IDataTemplate?>(nameof(Classic));

    public static readonly StyledProperty<IDataTemplate?> V3Property =
        AvaloniaProperty.Register<InspectorLayoutSlot, IDataTemplate?>(nameof(V3));

    private readonly Dictionary<bool, Vector[]> _scrollOffsets = [];
    private bool? _builtV3;

    /// <summary>A new tree replaced the old one (the first build included).</summary>
    public event EventHandler? TreeChanged;

    /// <summary>True while a v2 layout is picked for this dock: the slot holds the v3 tree.</summary>
    public bool ShowsV3
    {
        get => GetValue(ShowsV3Property);
        set => SetValue(ShowsV3Property, value);
    }

    /// <summary>Builds the Classic tree.</summary>
    public IDataTemplate? Classic
    {
        get => GetValue(ClassicProperty);
        set => SetValue(ClassicProperty, value);
    }

    /// <summary>Builds the v3 tree.</summary>
    public IDataTemplate? V3
    {
        get => GetValue(V3Property);
        set => SetValue(V3Property, value);
    }

    /// <summary>Builds the chosen tree if it is not the one built (or nothing is); the prewarm calls it before it
    ///     sweeps the tab.</summary>
    public void EnsureBuilt()
    {
        if (_builtV3 is { } built && built != ShowsV3) Drop(built);
        if (_builtV3 is null) Build();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        EnsureBuilt();
        return base.MeasureOverride(availableSize);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != ShowsV3Property || _builtV3 is not { } built || built == ShowsV3) return;
        // a hidden tab swaps on its next measure (EnsureBuilt), off the click.
        if (IsEffectivelyVisible) Drop(built);
        else InvalidateMeasure();
    }

    /// <summary>Lets the old tree go (keeping its scroll positions) and builds the new one on the next measure.</summary>
    private void Drop(bool built) => SurfaceShowTiming.Measure($"Inspector layout drop {Name ?? "slot"}", () =>
    {
        if (Child is { } old) _scrollOffsets[built] = [.. Scrollers(old).Select(s => s.Offset)];
        _builtV3 = null;
        Child = null;
        InvalidateMeasure();
        TreeChanged?.Invoke(this, EventArgs.Empty);
    });

    private void Build() => SurfaceShowTiming.Measure($"Inspector layout {Name ?? "slot"}", () =>
    {
        var showsV3 = ShowsV3;
        _builtV3 = showsV3;
        Child = (showsV3 ? V3 : Classic)?.Build(DataContext);
        if (Child is { } tree && _scrollOffsets.Remove(showsV3, out var offsets)) PutBack(tree, offsets);
        TreeChanged?.Invoke(this, EventArgs.Empty);
    });

    /// <summary>Once the new tree is laid out, its scrollers go back where they stood the last time it was on screen.</summary>
    private static void PutBack(Control tree, Vector[] offsets) => Dispatcher.UIThread.Post(() =>
    {
        var scrollers = Scrollers(tree);
        for (var i = 0; i < Math.Min(scrollers.Count, offsets.Length); i++) scrollers[i].Offset = offsets[i];
    }, DispatcherPriority.Loaded);

    private static List<ScrollViewer> Scrollers(Control tree) => [.. tree.GetVisualDescendants().OfType<ScrollViewer>()];
}
