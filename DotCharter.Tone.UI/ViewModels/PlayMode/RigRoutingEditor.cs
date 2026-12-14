// The rig's split/parallel ROUTING - the serial / 2-branch / 3-branch toolbar and the one-splitter-one-merger invariant. Split out of PedalboardViewModel.

using CommunityToolkit.Mvvm.Input;

namespace DotCharter.Tone.UI.ViewModels.PlayMode;

/// <summary>
///     The chain-builder canvas's routing toolbar over the board's cards: how many
///     parallel branches the chain runs, and the three verbs that change it. Every
///     structural step goes through <see cref="RigChainEditor" />, so it is applied
///     natively first like any other edit.
/// </summary>
internal sealed class RigRoutingEditor
{
    private readonly IRigChainEditHost _host;
    private readonly RigChainEditor _chain;

    public RigRoutingEditor(IRigChainEditHost host, RigChainEditor chain)
    {
        _host = host;
        _chain = chain;
        RoutingSerialCommand = new RelayCommand(RoutingSerial);
        RoutingSplit2Command = new RelayCommand(() => SetRoutingBranches(2));
        RoutingSplit3Command = new RelayCommand(() => SetRoutingBranches(3));
    }

    /// <summary>The routing mode may have changed (the four mode properties).</summary>
    public event Action? ModeChanged;

    /// <summary>Collapses the chain back to a single serial path.</summary>
    public RelayCommand RoutingSerialCommand { get; }

    /// <summary>Opens (or re-widths) a 2-branch parallel region.</summary>
    public RelayCommand RoutingSplit2Command { get; }

    /// <summary>Opens (or re-widths) a 3-branch parallel region.</summary>
    public RelayCommand RoutingSplit3Command { get; }

    // ---- routing mode (the chain-builder canvas's left toolbar) -----------------

    /// <summary>The chain's live splitter — the FIRST non-bypassed one, exactly the
    /// node <see cref="Logic.SplitRegionLayout"/> treats as opening the region.</summary>
    private PedalNodeViewModel? ActiveSplitter =>
        _host.Nodes.FirstOrDefault(n => n.IsSplitter && !n.Bypassed);

    /// <summary>How many parallel branches the chain currently runs: 1 = serial (no
    /// live split region), else the splitter's <c>enabledBranches</c> (2..3).</summary>
    public int RoutingBranches => ActiveSplitter?.EnabledBranches ?? 1;

    public bool IsRoutingSerial => RoutingBranches <= 1;
    public bool IsRoutingSplit2 => RoutingBranches == 2;
    public bool IsRoutingSplit3 => RoutingBranches == 3;

    /// <summary>Any splitter in the chain — bypassed or not. Region OWNERSHIP is
    /// keyed on this, not on <see cref="ActiveSplitter"/>: a bypassed splitter still
    /// OCCUPIES the chain, so treating it as "no region" is what let the toolbar
    /// build a SECOND splitter+merger pair (the owner's two-mergers bug).</summary>
    private PedalNodeViewModel? AnySplitter => _host.Nodes.FirstOrDefault(n => n.IsSplitter);

    /// <summary>Collapses the chain back to a single serial path: removes the
    /// junction pair (the body pedals stay, in chain order). Bypassed / stray
    /// junctions go too — serial means NO routing modules left, so the next split
    /// can never find a leftover merger to double up on.</summary>
    internal void RoutingSerial()
    {
        if (!_host.Nodes.Any(n => n.IsJunction)) return;

        foreach (var junction in _host.Nodes.Where(n => n.IsJunction).ToList())
            _chain.Remove(junction);

        ModeChanged?.Invoke();
    }

    /// <summary>Builds the splitter+merger pair AROUND the current selection (so the
    /// selected pedal lands inside the new parallel region) — or appends the pair at
    /// the chain end when nothing is selected. An existing region just re-widths to
    /// <paramref name="branches"/>.</summary>
    internal void SetRoutingBranches(int branches)
    {
        branches = Math.Clamp(branches, 2, 3);

        // A region ALREADY EXISTS (even a bypassed one): re-width it in place —
        // never build a second junction pair.
        if (AnySplitter is { } live)
        {
            live.Bypassed = false; // a bypassed splitter reads as "serial" — re-arm it
            live.SetEnabledBranches(branches); // StructureChanged → RebuildBoardColumns
            // Nothing else moves: the region already has a body (and a merger, or a
            // deliberate auto-merge). Re-widthing must never manufacture junctions.
            _host.RebuildBoardColumns();
            return;
        }

        var splitterType = _host.AvailableModules.FirstOrDefault(m => m.Id == RigChainEditor.SplitterModuleTypeId);
        if (splitterType == null) return;

        var anchor = _host.SelectedNode != null ? _host.Nodes.IndexOf(_host.SelectedNode) : -1;

        var splitter = _chain.AddGearCore(splitterType);
        if (splitter == null) return;

        if (anchor >= 0)
            _chain.MoveNodeToIndex(splitter, anchor); // splitter lands ahead of the selection

        splitter.SetEnabledBranches(branches);
        // …and the merger right after the wrapped selection (or right after the
        // splitter when nothing was selected — an empty region, ready to fill).
        _chain.EnsureClosingMerger(splitter, wrapNext: anchor >= 0);
        _host.RebuildBoardColumns();
    }
}
