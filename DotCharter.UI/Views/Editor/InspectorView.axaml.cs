using DotCharter.UI.Diagnostics;
using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using DotCharter.Presentation.Screens.Editor.InspectorV2;
using DotCharter.UI.Controls;
using DotCharter.UI.ViewModels.Editor;
using DotCharter.UI.Views.Editor.Inspector;
using DotCharter.UI.Views.Shell;

namespace DotCharter.UI.Views.Editor;

public partial class InspectorView : UserControl, IPrewarmableSurfaces
{
    // Threshold (px) at which the inspector switches to a 2-column masonry layout.
    private const double WideLayoutThreshold = 720;

    private bool? _lastIsWide;

    // one rewarmer per tab panel. The startup prewarm lays every hidden tab
    // out once, usually before a project is open; what the project then changes
    // behind a hidden tab (its lists, and the IsVisible / text / enabled state a
    // project or arrangement switch flips) was laid out on the click instead —
    // measured 150-320 ms for Mixer, Song and Phrases on the owner's machine.
    private readonly List<HiddenSurfaceRewarmer> _tabRewarmers = [];
    private ProjectState? _watchedState;

    public InspectorView()
    {
        InitializeComponent();
        if (this.FindControl<OverflowTabStrip>("InspectorTabRow") is { } strip
            && this.FindControl<ToggleButton>("InspectorTabMore") is { } more)
        {
            InspectorTabMoreMenu.Attach(strip, more, index =>
            {
                if (DataContext is InspectorViewModel vm) SelectTab(vm, index);
            });
        }
        LayoutUpdated += OnLayoutUpdated;
        if (this.FindControl<Grid>("InspectorTabPanels") is { } panels)
        {
            foreach (var tab in panels.Children)
            {
                // a tab with sections (a rail or a section strip) rewarms its hidden sections too.
                var rewarmer = tab is Panel { Name: "MixerTabPanel" } mixer
                    ? new HiddenSurfaceRewarmer(tab, () => MixerBodies(mixer))
                    : new HiddenSurfaceRewarmer(tab);
                _tabRewarmers.Add(rewarmer);
                // a layout switch swaps the tab's tree: the rewarmer follows the new tree's lists.
                foreach (var slot in LayoutSlotsIn(tab)) slot.TreeChanged += (_, _) => rewarmer.Resubscribe();
            }
        }
        InspectorV3RailSlot.TreeChanged += (_, _) => PlaceRail();
    }

    /// <summary>The Classic-or-v3 slots inside <paramref name="root" /> (each tab panel holds one).</summary>
    private static IEnumerable<InspectorLayoutSlot> LayoutSlotsIn(Control root) =>
        root is Panel panel ? panel.Children.OfType<InspectorLayoutSlot>() : [];

    /// <summary>Every tab's Classic-or-v3 slot, in panel order.</summary>
    internal IReadOnlyList<InspectorLayoutSlot> LayoutSlots =>
        [.. InspectorTabPanels.Children.SelectMany(LayoutSlotsIn)];

    /// <summary>The Mixer tab's section bodies: the classic tab's and the v3 area's.</summary>
    private static IReadOnlyList<Control> MixerBodies(Panel mixer) =>
        LayoutSlotsIn(mixer).FirstOrDefault()?.Child switch
        {
            MixerInspectorView classic => classic.Bodies,
            InspectorV3.InspectorV3MixerView v3 => v3.Bodies,
            _ => []
        };

    /// <summary>The tab panels' rewarmers, in panel order — the test hook.</summary>
    internal IReadOnlyList<HiddenSurfaceRewarmer> TabRewarmers => _tabRewarmers;

    /// <summary>Asks every HIDDEN tab for one background re-realization.</summary>
    internal void RequestTabRewarm()
    {
        foreach (var rewarmer in _tabRewarmers) rewarmer.Request();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        WatchProjectState(DataContext as InspectorViewModel);
        WatchRail(DataContext as InspectorViewModel);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        WatchProjectState(null);
        WatchRail(null);
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (TopLevel.GetTopLevel(this) is null) return;
        WatchProjectState(DataContext as InspectorViewModel);
        WatchRail(DataContext as InspectorViewModel);
    }

    // ProjectState is an app singleton: subscribed only while attached, so a
    // re-created pane (float / redock) never leaks the old view.
    private void WatchProjectState(InspectorViewModel? vm)
    {
        var state = vm?.ProjectState;
        if (ReferenceEquals(state, _watchedState)) return;
        _watchedState?.PropertyChanged -= OnProjectStateChanged;
        _watchedState = state;
        _watchedState?.PropertyChanged += OnProjectStateChanged;
    }

    private void OnProjectStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ProjectState.ActiveProject) or nameof(ProjectState.ActiveArrangement))
            RequestTabRewarm();
    }

    private void OnLayoutUpdated(object? sender, EventArgs e)
    {
        var isWide = Bounds.Width >= WideLayoutThreshold;
        if (_lastIsWide == isWide) return;
        _lastIsWide = isWide;

        if (isWide != Classes.Contains("Wide"))
        {
            if (isWide) Classes.Add("Wide");
            else Classes.Remove("Wide");
        }
    }

    /// <summary>
    ///     The six inactive tab panels. All seven <c>UserControl</c>s are
    ///     constructed with this view, but Avalonia skips <c>MeasureCore</c> for
    ///     an invisible element — so until this landed, every tab the user had
    ///     not clicked THIS SESSION paid its whole first layout on the click.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         The inspector is a DOCK pane: it is materialized by the app
    ///         <c>ViewLocator</c> inside <c>BottomDock</c>, so it is named in no
    ///         markup the shell can <c>FindControl</c> and
    ///         <c>MainWindow.HiddenShellSurfaces()</c> could never list it. The
    ///         shell reaches it by walking <c>BottomDock</c> instead — see
    ///         <c>MainWindow.PrewarmableSurfaceOwners()</c>.
    ///     </para>
    ///     <para>
    ///         The Sound tab's own gated cards are one level further down and the
    ///         prewarmer does not recurse, so <see cref="SoundInspectorView" />
    ///         lists them itself and the shell asks it separately, AFTER this —
    ///         parent before child, or the child measures against a slot nothing
    ///         has arranged.
    ///     </para>
    /// </remarks>
    public IReadOnlyList<Control> HiddenSurfaces()
    {
        // only the chosen layout's tree exists: build it in every tab first, so the sweep below has it.
        foreach (var slot in LayoutSlots) slot.EnsureBuilt();
        InspectorV3RailSlot.EnsureBuilt();
        // …and, while a v2 layout is picked, that layout inside the Note tab's host (it builds only the one on screen).
        (SoundSlot.Child as InspectorV2.InspectorV2Host)?.EnsureShownBuilt();
        return HiddenSurfacesOfBuiltTrees();
    }

    private IReadOnlyList<Control> HiddenSurfacesOfBuiltTrees() =>
    [
        .. HiddenSubtreePrewarmer.HiddenChildrenOf(this.FindControl<Grid>("InspectorTabPanels")),
        // …then the hidden sections of the tabs with a section rail, after
        // their tab: a section inside a tab panel is a second gate the sibling
        // sweep cannot see, and only one section of each tab is ever visible.
        .. HiddenSubtreePrewarmer.HiddenNamedDescendants(
            this.FindControl<Grid>("InspectorTabPanels"), NestedPaneNames),
        // …and, while a v2 layout is picked, the Inspector v2 layouts built earlier that are not on screen (each is kept and flipped by IsVisible).
        .. (SoundSlot.Child as InspectorV2.InspectorV2Host)?.HiddenSurfaces() ?? []
    ];

    /// <summary>The gated sections nested inside a tab panel that the tab sweep
    /// stops short of: the section bodies of the classic and v3 Mixer and the Lyrics
    /// syllable card's body (hidden until a syllable is picked), biggest tab
    /// first. ColumnFlow cards themselves stay visible and are measured
    /// off-stage, so a card needs no entry. The Sound tab's sections are its own owner (see
    /// <see cref="SoundTab" />).</summary>
    internal static readonly string[] NestedPaneNames =
    [
        "MixerStemsBody", "MixerEqBody", "MixerMidiBody",
        "V3MixerStemsBody", "V3MixerEqBody", "V3MixerChartBody",
        "LyricsSyllableBody"
    ];

    /// <summary>The Sound tab instance, or null before the template has run.
    /// Handed to the shell so it can ask the tab for its own gated cards without
    /// crossing a namescope <c>FindControl</c> cannot cross.</summary>
    internal SoundInspectorView? SoundTab => SoundSlot.Child as SoundInspectorView;

    /// <summary>
    ///     Fills <paramref name="menu" /> with Classic plus every layout of the current dock, the chosen one
    ///     checked: the pane title row's menu and View > Inspector layout both use it.
    /// </summary>
    internal static void FillLayoutMenu(ItemsControl menu, InspectorLayoutChoice layouts)
    {
        menu.Items.Clear();
        foreach (var item in layouts.Options)
        {
            var row = new MenuItem
            {
                Header = item.Caption,
                ToggleType = MenuItemToggleType.Radio,
                IsChecked = item == layouts.Selected,
                Command = layouts.ChooseCommand,
                CommandParameter = item
            };
            AutomationProperties.SetName(row, item.Caption);
            menu.Items.Add(row);
        }
    }

    private void TabHeader_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton btn || DataContext is not InspectorViewModel vm) return;

        // Re-check the button if the user clicked the already-active tab —
        // ToggleButton flips its IsChecked on click, but for tabs we want
        // the active button to remain pressed.
        if (btn.Tag is not string tagText
            || !int.TryParse(tagText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var index))
        {
            return;
        }

        if (vm.SelectedTabIndex == index)
        {
            btn.IsChecked = true;
            return;
        }

        SelectTab(vm, index);
    }

    private static void SelectTab(InspectorViewModel vm, int index)
    {
        // what the switch costs on this box, in the app log.
        SurfaceShowTiming.Begin($"Inspector tab {index}");
        vm.SelectedTabIndex = index;
    }
}
