// The Amp & FX screen's row types: signal chips, branch options, category chips, gear groups and rows, the tile grid's pairs, and the gear library's tabs and add-to lanes.
using CommunityToolkit.Mvvm.ComponentModel;
using DotCharter.Tone.Audio.Dsp;
using DotCharter.Tone.UI.Controls.Fire;

namespace DotCharter.Tone.UI.ViewModels.PlayMode;

/// <summary>
///     One chip on the signal strip: the unit, plus whether it opens the strip.
///     <see cref="ShowsArrow" /> is the inverse — the mockup draws a <c>→</c>
///     BETWEEN chips, so every chip but the first carries one ahead of itself.
/// </summary>
public sealed class RigSignalChip
{
    public RigSignalChip(PedalNodeViewModel node, bool isFirst)
    {
        Node = node;
        IsFirst = isFirst;
    }

    public PedalNodeViewModel Node { get; }
    public bool IsFirst { get; }
    public bool ShowsArrow => !IsFirst;
}

/// <summary>
///     One branch of the live parallel region, as the dock's segmented control
///     draws it. 1-based, because it names a LANE to a player — the same numbering
///     <c>RegionRowViewModel</c> uses and the same range
///     <see cref="PedalboardViewModel.DropToRow" /> clamps to.
/// </summary>
public sealed class RigBranchOption
{
    public RigBranchOption(int branch, bool isActive)
    {
        Branch = branch;
        IsActive = isActive;
    }

    public int Branch { get; }
    public bool IsActive { get; }
    public string Label => Branch.ToString(System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>One chip in the gear panel's filter row: ALL, or one of the eight
/// fixed identities.</summary>
public sealed partial class RigCategoryFilter : ObservableObject
{
    public RigCategoryFilter(FireUnitCategory? category, string label)
    {
        Category = category;
        Label = label;
    }

    /// <summary>Null = ALL.</summary>
    public FireUnitCategory? Category { get; }

    public string Label { get; }

    /// <summary>The gear browser's tab glyph: <c>IconRigCat&lt;identity&gt;</c>,
    /// <c>IconRigCatAll</c> for ALL (Styles/Icons.axaml).</summary>
    public string IconKey => Category is { } category ? "IconRigCat" + category : "IconRigCatAll";

    [ObservableProperty] private bool _isActive;
}

/// <summary>One identity's block in the gear list: its label, its count and its
/// cards.</summary>
public sealed class RigGearGroup
{
    public RigGearGroup(FireUnitCategory category, string label, IReadOnlyList<RigGearItem> items)
    {
        Category = category;
        Label = label;
        Items = items;
    }

    public FireUnitCategory Category { get; }
    public string Label { get; }
    public IReadOnlyList<RigGearItem> Items { get; }
    public int Count => Items.Count;
}

/// <summary>
///     One gear-list row. It decorates the rack's own
///     <see cref="GearCardViewModel" /> rather than replacing it, so the add
///     command, the model list and the tooltip are the SAME objects the classic
///     rack drives — a second gear model would be a second place for the
///     catalogue to drift.
/// </summary>
public sealed partial class RigGearItem : ObservableObject
{
    private readonly ILocalizationService _loc;

    public RigGearItem(GearCardViewModel card, FireUnitCategory category, ILocalizationService localization, bool isInRig,
        System.Windows.Input.ICommand railAddCommand,
        System.Windows.Input.ICommand addCommand,
        bool isFavorite = false,
        System.Windows.Input.ICommand? toggleFavoriteCommand = null)
    {
        Card = card;
        Category = category;
        _loc = localization;
        IsInRig = isInRig;
        RailAddCommand = railAddCommand;
        AddCommand = addCommand;
        IsFavorite = isFavorite;
        ToggleFavoriteCommand = toggleFavoriteCommand;
    }

    /// <summary>Highlighted by the row's click (the screen's SelectGearCommand),
    /// so "Add to rig" knows which unit to add.</summary>
    [ObservableProperty] private bool _isSelected;

    /// <summary>"AMPS" — the category the design prints before the control count.</summary>
    public string CategoryLabel => _loc[FireRigCategory.LabelKeyFor(Category)];

    public GearCardViewModel Card { get; }

    /// <summary>The row's module type id — the star command's parameter, and the
    /// key the favourites set is written with.</summary>
    public string ModuleTypeId => Card.ModuleTypeId;

    /// <summary>
    ///     The gear rail's OWN <c>ToggleFavoriteCommand</c>, carried per row for
    ///     the same reason <see cref="RailAddCommand" /> is: the gear list is an
    ///     ItemsControl inside an ItemsControl, so <c>$parent[ItemsControl]</c>
    ///     from a row resolves to the INNER one. Its parameter is
    ///     <see cref="ModuleTypeId" />. Null only when the screen was built over a
    ///     rig with no gear rail behind it.
    /// </summary>
    public System.Windows.Input.ICommand? ToggleFavoriteCommand { get; }

    /// <summary>The star. MUTABLE and updated in place, exactly like
    /// <see cref="IsInRig" /> — starring a unit must not re-inflate the list it
    /// is drawn in.</summary>
    [ObservableProperty] private bool _isFavorite;
    public DotCharter.Tone.UI.Logic.PedalSkin Skin => DotCharter.Tone.UI.Logic.DspModuleVisuals.SkinFor(Card.ModuleTypeId);

    /// <summary>
    ///     The rail's OWN append command — the one native add path. Carried per
    ///     row rather than reached by an ancestor binding, because the gear list
    ///     is an ItemsControl inside an ItemsControl and
    ///     <c>$parent[ItemsControl]</c> from a row resolves to the INNER one.
    ///     (The same reason <c>GearModelOption</c> carries its own command.)
    /// </summary>
    public System.Windows.Input.ICommand RailAddCommand { get; }

    /// <summary>
    ///     What the ROW is bound to: append through
    ///     <see cref="RailAddCommand" /> and then seat the new unit at the
    ///     board's armed insertion gap. Same object for every row (the screen's
    ///     own <c>AddGearCommand</c>), carried here for the nested-ItemsControl
    ///     reason above.
    /// </summary>
    public System.Windows.Input.ICommand AddCommand { get; }
    public FireUnitCategory Category { get; }

    /// <summary>The resource key of the row's identity colour.</summary>
    public string TokenKey => FireUnitState.TokenKeyFor(Category);

    /// <summary>The mockup's "IN RIG" badge — true when the chain already
    /// carries a node of this module type. MUTABLE: the screen updates it in
    /// place on chain changes rather than rebuilding the gear list.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanAdd))]
    private bool _isInRig;

    public bool CanAdd => RailAddCommand.CanExecute(Card);

    public string DisplayName => Card.DisplayName;

    /// <summary>
    ///     The sub-label under the name: how many controls the unit has.
    ///     <para>
    ///         The mockup writes a descriptive blurb here ("Optical", "Soft
    ///         clip", "Pitch widener") — copy for seventeen units, which would
    ///         be a second, hand-written catalogue for fifty-seven and the exact
    ///         shape §7 corrects. The unit's CATEGORY was the obvious
    ///         alternative and is worse than nothing: the rows are already
    ///         grouped by category, so it prints the group heading again on
    ///         every row. The control count is real, comes off the module's own
    ///         parameter list, and is the thing you actually want to know before
    ///         you drop a unit on the board.
    ///     </para>
    /// </summary>
    /// <summary>"AMPS · 9 controls".</summary>
    public string SubLabel =>
        CategoryLabel + " · " + _loc.Plural("Rig_Gear_ControlsOne", "Rig_Gear_Controls", ParamCount);

    /// <summary>Knob count — what the row's glyph draws, straight off the
    /// catalogue's real param list.</summary>
    public int ParamCount => Card.ParamCount;

    public DspModuleType Type => Card.Type;
}

/// <summary>One row of the gear browser's two-column grid.</summary>
public sealed class RigGearTilePair(RigGearItem left, RigGearItem? right)
{
    public RigGearItem Left { get; } = left;
    public RigGearItem? Right { get; } = right;
    public bool HasRight => Right is not null;
}

/// <summary>Which half of the gear library is showing.</summary>
public enum RigGearLibraryTabKind
{
    /// <summary>The whole catalogue — the default, and what the panel has always
    /// shown.</summary>
    Browse,

    /// <summary>Only the units the player starred
    /// (<c>AppConfig.RigFavoriteGear</c>).</summary>
    Favorites
}

/// <summary>
///     One tab of the gear library. It carries its OWN command, like
///     <c>RigGearItem</c> and <c>GearModelOption</c> do: the tab strip is an
///     ItemsControl and a row that has to cast back through the host's DataContext
///     to find a command is the binding this screen keeps getting wrong.
/// </summary>
public sealed partial class RigGearLibraryTab : ObservableObject
{
    public RigGearLibraryTab(RigGearLibraryTabKind kind, string label,
        System.Windows.Input.ICommand command)
    {
        Kind = kind;
        Label = label;
        Command = command;
    }

    public RigGearLibraryTabKind Kind { get; }
    public string Label { get; }
    public System.Windows.Input.ICommand Command { get; }

    /// <summary>The lit state. Driven by the screen (the tabs are toggles over one
    /// enum, not a ListBox selection).</summary>
    [ObservableProperty] private bool _isActive;
}

/// <summary>
///     One option in "where does an added unit go": the serial run (the end of the
///     chain, <see cref="Lane" /> null) or a lane of the live split region.
///     Carries its own select command for the tab reason above.
/// </summary>
public sealed partial class RigAddTargetLane : ObservableObject
{
    public RigAddTargetLane(int? lane, string label, System.Windows.Input.ICommand command)
    {
        Lane = lane;
        Label = label;
        Command = command;
    }

    /// <summary>Null = the serial run / the end of the chain; 1..3 = a branch of
    /// the region (the same 1-based numbering <c>RigBoardLane</c> prints).</summary>
    public int? Lane { get; }

    public string Label { get; }
    public System.Windows.Input.ICommand Command { get; }

    [ObservableProperty] private bool _isActive;
}
