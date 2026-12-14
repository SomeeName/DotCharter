// RigGearCatalog: the Amp & FX gear panel's palette - the category chips, the rail's cards grouped by Fire identity, and the rows' IN RIG badges and stars.

using System.Collections.ObjectModel;
using System.Windows.Input;
using DotCharter.Tone.UI.Controls.Fire;

namespace DotCharter.Tone.UI.ViewModels.PlayMode;

/// <summary>
///     The gear panel's palette over the rig's ONE <see cref="GearRailViewModel" />:
///     the category chips (ALL + the eight Fire identities), the catalogue grouped
///     by identity and filtered by the active chip, and the in-place refreshes of
///     the rows' IN RIG badges and favourite stars.
///     <para>
///         It owns no selection and raises nothing: <see cref="AmpFxRigViewModel" />
///         decides WHEN to rebuild (tab press, chip press, a catalogue change) and
///         publishes the rows it gets back. Tests: <c>RigGearCatalogTests</c>.
///     </para>
/// </summary>
public sealed class RigGearCatalog
{
    private readonly GearRailViewModel _rail;
    private readonly ILocalizationService _loc;
    private readonly ICommand _addCommand;

    /// <param name="rail">The rig's gear rail: its cards, favourites and add command.</param>
    /// <param name="localization">Category labels.</param>
    /// <param name="addCommand">The screen's own add (it honours the armed gap and
    /// the add-to lane); every row carries it.</param>
    public RigGearCatalog(GearRailViewModel rail, ILocalizationService localization, ICommand addCommand)
    {
        _rail = rail;
        _loc = localization;
        _addCommand = addCommand;
        CategoryFilters = new ObservableCollection<RigCategoryFilter>(
            new[] { new RigCategoryFilter(null, _loc["Rig_Cat_All"]) { IsActive = true } }
                .Concat(FireRigCategory.DisplayOrder.Select(c =>
                    new RigCategoryFilter(c, _loc[FireRigCategory.LabelKeyFor(c)]))));
    }

    /// <summary>ALL + the eight fixed identities, in the mockup's order.</summary>
    public ObservableCollection<RigCategoryFilter> CategoryFilters { get; }

    /// <summary>The catalogue, grouped by Fire identity and filtered by the
    /// active chip. Every card is a REAL module type.</summary>
    public ObservableCollection<RigGearGroup> Groups { get; } = [];

    /// <summary>Lights <paramref name="filter" /> and only it.</summary>
    public void Activate(RigCategoryFilter filter)
    {
        foreach (var f in CategoryFilters) f.IsActive = ReferenceEquals(f, filter);
    }

    /// <summary>
    ///     Rebuilds <see cref="Groups" /> and returns the palette's rows, flattened
    ///     in <b>ONE</b> pass over the rail's cards.
    ///     <para>
    ///         The list the view draws carries no group HEADER — the groups only
    ///         ever decided the ORDER — so the screen binds the returned rows as
    ///         one flat, virtualized <c>ListBox</c> rather than an
    ///         <c>ItemsControl</c> per identity nested in a scroller (nested
    ///         items panels cannot virtualize: the inner one is measured with an
    ///         unbounded height and realizes every row it has). <see cref="Groups" />
    ///         stays as the grouped projection the badge/star refreshes and the
    ///         library tests walk.
    ///     </para>
    ///     <para>
    ///         <b>One pass, not one per identity.</b> Looping
    ///         <c>FireRigCategory.DisplayOrder</c> and re-scanning every card inside
    ///         each arm — O(identities x cards): eight full scans and eight
    ///         <c>FireRigCategory.ForModule</c> lookups PER CARD, i.e. 800 of
    ///         them over a 100-module catalogue, on every tab click, every
    ///         favourite toggle and every coalesced keystroke. Bucketing by
    ///         identity once and emitting the buckets in <c>DisplayOrder</c>
    ///         afterwards leaves the order byte-identical and the work linear.
    ///         <c>UI/AmpFxRigParameterSetTests</c> lints that the cards are
    ///         enumerated exactly once.
    ///     </para>
    /// </summary>
    /// <param name="wanted">The active chip's identity; null for ALL.</param>
    /// <param name="chain">The rig's units, for the IN RIG badges.</param>
    public IReadOnlyList<RigGearItem> Rebuild(FireUnitCategory? wanted, IEnumerable<PedalNodeViewModel> chain)
    {
        var inRig = chain.Select(n => n.ModuleTypeId).ToHashSet(StringComparer.Ordinal);

        // ONE pass over the catalogue: bucket, then emit in DisplayOrder.
        var buckets = new Dictionary<FireUnitCategory, List<RigGearItem>>();
        foreach (var card in _rail.Cards)
        {
            var identity = FireRigCategory.ForModule(card.ModuleTypeId);
            if (wanted is { } only && only != identity) continue;

            if (!buckets.TryGetValue(identity, out var bucket))
                buckets[identity] = bucket = [];

            bucket.Add(new RigGearItem(
                card, identity, _loc, inRig.Contains(card.ModuleTypeId), _rail.AddGearCommand,
                _addCommand,
                _rail.IsFavorite(card.ModuleTypeId),
                _rail.ToggleFavoriteCommand));
        }

        Groups.Clear();
        var rows = new List<RigGearItem>();
        foreach (var identity in FireRigCategory.DisplayOrder)
        {
            if (!buckets.TryGetValue(identity, out var cards)) continue;

            Groups.Add(new RigGearGroup(
                identity,
                _loc[FireRigCategory.LabelKeyFor(identity)],
                cards));
            rows.AddRange(cards);
        }

        return rows;
    }

    /// <summary>The row for <paramref name="moduleTypeId" /> in the current groups,
    /// or null (also for a null id): the rows are new objects after a rebuild, and a
    /// selection follows the unit, not the row.</summary>
    public RigGearItem? Find(string? moduleTypeId) =>
        moduleTypeId is null ? null
            : Groups.SelectMany(g => g.Items).FirstOrDefault(i => i.ModuleTypeId == moduleTypeId);

    /// <summary>Updates the rows' "IN RIG" badges in place. The gear
    /// list's STRUCTURE depends only on the catalogue and the active filter —
    /// rebuilding it (and re-inflating its ~57 row templates) on every chain
    /// event was pure waste; only the badges read the chain.</summary>
    public void RefreshBadges(IEnumerable<PedalNodeViewModel> chain)
    {
        var inRig = chain.Select(n => n.ModuleTypeId).ToHashSet(StringComparer.Ordinal);
        foreach (var group in Groups)
        {
            foreach (var item in group.Items)
                item.IsInRig = inRig.Contains(item.Type.Id);
        }
    }

    /// <summary>Re-reads the rows' STARS in place, on the rail's own
    /// <c>FavoritesChanged</c> signal. Same reasoning as the badges: the list's
    /// structure depends on the catalogue and the filters, and starring a unit
    /// changes neither (on the Favourites tab the rail rebuilds its cards, which
    /// comes back through the collection subscription).</summary>
    public void RefreshFavorites()
    {
        foreach (var group in Groups)
        {
            foreach (var item in group.Items)
                item.IsFavorite = _rail.IsFavorite(item.ModuleTypeId);
        }
    }

    /// <summary>Pairs <paramref name="rows" /> in order: [0,1], [2,3], … — the last
    /// row of an odd count carries its left tile only.</summary>
    public static IReadOnlyList<RigGearTilePair> PairTiles(IReadOnlyList<RigGearItem> rows)
    {
        var pairs = new List<RigGearTilePair>((rows.Count + 1) / 2);
        for (var i = 0; i < rows.Count; i += 2)
            pairs.Add(new RigGearTilePair(rows[i], i + 1 < rows.Count ? rows[i + 1] : null));
        return pairs;
    }
}
