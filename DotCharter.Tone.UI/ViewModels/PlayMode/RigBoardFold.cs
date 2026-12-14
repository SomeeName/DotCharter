// RigBoardFold: the Amp & FX board's LANE FOLD - serial runs and the split region's stacked lanes, reconciled in place (never cleared).

using System.Collections.ObjectModel;
using DotCharter.Tone.UI.Logic;

namespace DotCharter.Tone.UI.ViewModels.PlayMode;

/// <summary>
///     The board, folded into RENDERABLE segments: a serial run of cards, or
///     the split region with its stacked lanes (the v8 mockup's
///     <c>bk.lanes</c> panel). The fold is <see cref="SplitRegionLayout" /> —
///     the SAME pure layout the native routing contract is mirrored through —
///     so the board can never draw a region the engine is not running.
///
///     <para>
///         Reconciled, never cleared: the board's ItemsControls are
///         non-virtualized, so <see cref="Segments" /> follows the same no-Reset,
///         instance-survival rules as <see cref="AmpFxRigViewModel.Chain" />
///         (<c>AmpFxRigChainMirrorTests</c>); the lane fold's own guards are
///         <c>RigBoardFoldTests</c> and <c>AmpFxRigBoardLaneTests</c>.
///     </para>
///     <para>
///         It reads nothing but the node list it is handed, so it runs without a
///         rig, a screen or Avalonia. <see cref="AmpFxRigViewModel" /> owns one and
///         exposes <see cref="Segments" /> as its <c>BoardSegments</c>.
///     </para>
/// </summary>
public sealed class RigBoardFold(ILocalizationService localization)
{
    /// <summary>The folded board the view's ItemsControl draws, in signal order.</summary>
    public ObservableCollection<RigBoardSegment> Segments { get; } = [];

    /// <summary>The first body slot of the live split region (right after the
    /// splitter) in <paramref name="chain" />, or -1 when the chain is serial.</summary>
    public int RegionBodyStart(IList<PedalNodeViewModel> chain) =>
        BodyStartOfSplit(Segments.OfType<RigSplitSegment>().FirstOrDefault(), chain);

    /// <summary>
    ///     The first body slot of the region <paramref name="lane" /> belongs
    ///     to, or -1 when the lane is not on the board. This is the drop
    ///     controller's fallback slot for an EMPTY lane — a drop there has no
    ///     item to land beside, but "right after the splitter" is always inside
    ///     the region, and the branch tag decides the lane.
    /// </summary>
    public int BodyStartOf(RigBoardLane lane, IList<PedalNodeViewModel> chain) =>
        BodyStartOfSplit(Segments.OfType<RigSplitSegment>()
            .FirstOrDefault(s => s.Lanes.Contains(lane)), chain);

    private static int BodyStartOfSplit(RigSplitSegment? split, IList<PedalNodeViewModel> chain)
    {
        if (split is null) return -1;
        var index = chain.IndexOf(split.Splitter);
        return index < 0 ? -1 : index + 1;
    }

    /// <summary>The lane <paramref name="node" /> renders in (1..3), or null when
    /// it is serial / a junction. Read off the folded segments rather than the
    /// raw branch tag, because an untagged node (branch 0) INSIDE the region
    /// renders in lane 1 — the native clamp.</summary>
    public int? LaneOf(PedalNodeViewModel node) =>
        Segments.OfType<RigSplitSegment>()
            .SelectMany(s => s.Lanes)
            .FirstOrDefault(l => l.Items.Contains(node))?.Branch;

    /// <summary>The lane of the live region whose branch is <paramref name="branch" />,
    /// or null when the board runs no such lane.</summary>
    public RigBoardLane? LaneFor(int branch) =>
        Segments.OfType<RigSplitSegment>()
            .SelectMany(s => s.Lanes)
            .FirstOrDefault(l => l.Branch == branch);

    /// <summary>The branches of every lane the board runs, ascending and distinct —
    /// empty on a serial chain.</summary>
    public IReadOnlyList<int> LaneBranches() =>
        Segments.OfType<RigSplitSegment>()
            .SelectMany(s => s.Lanes)
            .Select(l => l.Branch)
            .Distinct()
            .OrderBy(b => b)
            .ToList();

    // ── the fold + reconcile ─────────────────────────────────────────────────

    /// <summary>
    ///     Re-folds <paramref name="nodes" /> into <see cref="Segments" />. The
    ///     screen calls it on the rig's
    ///     <see cref="PedalboardViewModel.BoardStructureChanged" /> — one refold
    ///     per finished gesture, covering the mutations that never touch the
    ///     Nodes collection (a branch re-tag, a 2↔3 re-width, a junction
    ///     bypass): the routing properties are a LAYOUT input, and a
    ///     collection-change-only subscription leaves the board painting the old
    ///     routing (the 0.16 owner bug).
    /// </summary>
    public void Refresh(IReadOnlyList<PedalNodeViewModel> nodes)
    {
        var layout = SplitRegionLayout.Compute(
            nodes.Select(n => new BoardNodeInfo(n.ModuleTypeId, n.Bypassed, n.Branch, n.EnabledBranches))
                .ToList());

        // 1) Fold the pure column list into the segment plans the board renders.
        //    A junction column folds INTO the split segment (the region visual is
        //    the junction pair); serial pedals accumulate into runs.
        var plans = new List<object>();
        var run = new List<PedalNodeViewModel>();
        RigSplitPlan? open = null;

        void FlushRun()
        {
            if (run.Count == 0) return;
            plans.Add(run);
            run = [];
        }

        foreach (var col in layout.Columns)
        {
            switch (col.Kind)
            {
                case BoardColumnKind.Pedal:
                    run.Add(nodes[col.NodeIndex]);
                    break;

                case BoardColumnKind.Junction:
                    var junction = nodes[col.NodeIndex];
                    if (junction.IsSplitter)
                    {
                        FlushRun();
                        open = new RigSplitPlan(junction);
                    }
                    else if (open is not null)
                    {
                        open.Merger = junction;
                        plans.Add(open);
                        open = null;
                    }

                    break;

                case BoardColumnKind.Region:
                    if (open is not null && col.Region is { } region)
                    {
                        for (var r = 0; r < region.RowCount; r++)
                            open.Lanes.Add(region.Rows[r].Select(i => nodes[i]).ToList());
                    }

                    break;
            }
        }

        if (open is not null) plans.Add(open); // auto-merge: region runs to the chain end
        FlushRun();

        // 2) Reconcile the live segments against the plan: reuse a segment whose
        //    KIND (and, for a split, whose splitter) survived, replace at index
        //    otherwise, trim the tail. Individual operations only — no Reset.
        for (var i = 0; i < plans.Count; i++)
        {
            var current = i < Segments.Count ? Segments[i] : null;
            switch (plans[i])
            {
                case List<PedalNodeViewModel> serialPlan:
                    if (current is RigSerialSegment serial)
                    {
                        ReconcileItems(serial.Items, serialPlan);
                    }
                    else
                    {
                        var fresh = new RigSerialSegment();
                        ReconcileItems(fresh.Items, serialPlan);
                        PlaceSegment(i, fresh);
                    }

                    break;

                case RigSplitPlan splitPlan:
                    if (current is RigSplitSegment split && ReferenceEquals(split.Splitter, splitPlan.Splitter))
                    {
                        ReconcileSplit(split, splitPlan);
                    }
                    else
                    {
                        var fresh = new RigSplitSegment(splitPlan.Splitter);
                        ReconcileSplit(fresh, splitPlan);
                        PlaceSegment(i, fresh);
                    }

                    break;
            }
        }

        while (Segments.Count > plans.Count)
        {
            ReleaseMixers(Segments[^1]);
            Segments.RemoveAt(Segments.Count - 1);
        }
    }

    private void PlaceSegment(int index, RigBoardSegment segment)
    {
        if (index < Segments.Count)
        {
            ReleaseMixers(Segments[index]);
            Segments[index] = segment;
        }
        else
        {
            Segments.Add(segment);
        }
    }

    private static void ReleaseMixers(RigBoardSegment segment)
    {
        if (segment is RigSplitSegment split)
            foreach (var lane in split.Lanes) lane.Mixer.Dispose();
    }

    private void ReconcileSplit(RigSplitSegment split, RigSplitPlan plan)
    {
        while (split.Lanes.Count > plan.Lanes.Count)
        {
            split.Lanes[^1].Mixer.Dispose();
            split.Lanes.RemoveAt(split.Lanes.Count - 1);
        }
        while (split.Lanes.Count < plan.Lanes.Count)
            split.Lanes.Add(new RigBoardLane(split.Lanes.Count + 1, localization));

        for (var r = 0; r < plan.Lanes.Count; r++)
        {
            ReconcileItems(split.Lanes[r].Items, plan.Lanes[r]);
            split.Lanes[r].Mixer.Attach(plan.Merger);
        }

        split.Merger = plan.Merger;
    }

    /// <summary>Mutates <paramref name="items" /> into <paramref name="target" />
    /// with minimal operations (remove gone / move survivors / insert new) — the
    /// diff the screen also runs on its <c>Chain</c> mirror, so it is shared.</summary>
    public static void ReconcileItems<T>(ObservableCollection<T> items, IReadOnlyList<T> target)
        where T : class
    {
        var keep = new HashSet<T>(target, ReferenceEqualityComparer.Instance);
        for (var i = items.Count - 1; i >= 0; i--)
        {
            if (!keep.Contains(items[i]))
                items.RemoveAt(i);
        }

        for (var i = 0; i < target.Count; i++)
        {
            if (i < items.Count && ReferenceEquals(items[i], target[i])) continue;
            var j = items.IndexOf(target[i]);
            if (j >= 0) items.Move(j, i);
            else items.Insert(i, target[i]);
        }
    }

    /// <summary>The transient plan for one split segment while folding — never
    /// rendered, so it is a private scratch type rather than a view model.</summary>
    private sealed class RigSplitPlan
    {
        public RigSplitPlan(PedalNodeViewModel splitter) => Splitter = splitter;

        public PedalNodeViewModel Splitter { get; }
        public List<List<PedalNodeViewModel>> Lanes { get; } = [];
        public PedalNodeViewModel? Merger { get; set; }
    }
}
