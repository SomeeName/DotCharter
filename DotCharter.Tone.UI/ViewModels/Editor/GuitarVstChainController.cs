using System.Collections.ObjectModel;
using DotCharter.Tone.Audio.Vst;
using DotCharter.Tone.UI.ViewModels.PlayMode;

namespace DotCharter.Tone.UI.ViewModels.Editor;

/// <summary>
///     The guitar FX chain of the editor transport: slot wiring, reorder, persist and
///     engine sync, and the seats every slot's picker offers. The transport binds
///     <see cref="Slots" /> and <see cref="Seats" /> and forwards the engine's slot
///     events here on the UI thread.
/// </summary>
/// <param name="host">The engine the chain is pushed at.</param>
/// <param name="persist">Saves the whole chain (the transport's store skips it until its startup restore ends).</param>
/// <param name="displayName">A plugin path's picker name.</param>
public sealed class GuitarVstChainController(
    IVstChainHost host,
    Action<IReadOnlyList<VstChainEntry>> persist,
    Func<string, string> displayName)
{
    public ObservableCollection<VstChainSlotViewModel> Slots { get; } = [];

    /// <summary>
    ///     The seats every VST slot's picker offers — ONE collection shared
    ///     by every row, and the same <c>RigSeatOption</c> model the Amp &amp; FX
    ///     rig's own seat picker uses.
    ///     <para>
    ///         Single-player holds exactly one entry, so <c>HasMultipleSeats</c>
    ///         is false and no row draws a picker: nothing about a solo chain
    ///         changed.
    ///     </para>
    /// </summary>
    public ObservableCollection<RigSeatOption> Seats { get; } =
        [new RigSeatOption(0, "Player 1")];

    /// <summary>
    ///     Replaces the seats, or collapses back to single player with a null/one-entry list.
    ///     <para>
    ///         The list is mutated in place rather than replaced: every slot holds
    ///         a reference to it, and swapping the instance would leave existing
    ///         rows bound to a dead collection.
    ///     </para>
    /// </summary>
    public void SetSeats(IReadOnlyList<RigSeatOption>? seats)
    {
        var wanted = (seats ?? [])
            .Where(s => s.Player >= 0)
            .OrderBy(s => s.Player)
            .ToList();
        if (wanted.Count == 0) wanted.Add(new RigSeatOption(0, "Player 1"));

        Seats.Clear();
        foreach (var seat in wanted) Seats.Add(seat);

        foreach (var slot in Slots) slot.AttachSeats(Seats);
    }

    /// <summary>
    /// Mirrors the already-pushed VST selections into the UI-bound
    /// collections. The engine push happened on the scan worker (see the
    /// transport's constructor); re-pushing here would be idempotent but would queue a
    /// redundant chain-apply behind the multi-second native plugin loads.
    /// </summary>
    public void Restore(List<VstChainEntry> chain, List<VstChainEntry> loadable, string notLoaded, string notLoadedTip)
    {
        foreach (var entry in chain)
        {
            Add(entry, persistChain: false, pushToEngine: false);
            if (!loadable.Contains(entry))
            {
                // Not in the scanner's list, so it was never pushed to the engine: show
                // the slot as not loaded, with the reason, instead of a spinner that
                // never ends or a control that looks live.
                Slots[^1].MarkUnavailable(notLoaded, notLoadedTip);
                continue;
            }

            // The engine push raced ahead on the scan worker; if this slot
            // already finished loading, its GuitarVstSlotLoadChanged event
            // fired before the slot VM existed. Sync the flag directly so the
            // slot doesn't stay stuck in the disabled "loading" state.
            if (host.IsGuitarVstSlotLoaded(entry.Id))
                Slots[^1].IsLoading = false;
        }
    }

    /// <summary>The engine finished (or dropped) a slot's plugin load. UI thread.</summary>
    public void OnSlotLoadChanged(Guid slotId, bool loaded)
    {
        foreach (var slot in Slots)
        {
            if (slot.Id == slotId)
            {
                slot.IsLoading = !loaded;
                break;
            }
        }
    }

    /// <summary>The native window of a slot's editor was closed. UI thread.</summary>
    public void OnSlotEditorClosed(Guid slotId)
    {
        foreach (var slot in Slots)
        {
            if (slot.Id == slotId)
            {
                slot.SetEditorOpenFromEngine(false);
                break;
            }
        }
    }

    public void Add(VstChainEntry entry, bool persistChain, bool pushToEngine)
    {
        var slot = new VstChainSlotViewModel(entry.Id, displayName(entry.PluginPath),
            entry.PluginPath, entry.Bypass, entry.Player);
        Wire(slot);
        Slots.Add(slot);
        Renumber();
        if (persistChain) Persist();
        if (pushToEngine) PushToEngine();
    }

    /// <summary>
    ///     Move one VST3 slot to an arbitrary position — what a DRAG produces,
    ///     where the two arrow buttons could only produce ±1.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         It is byte-for-byte what <c>MoveGuitarSlotUp</c> did, generalized:
    ///         reorder the collection, persist, push the whole chain at the
    ///         engine. <c>SetGuitarVstChain</c> takes the WHOLE list and diffs it
    ///         host-side, so an arbitrary permutation costs exactly what a
    ///         neighbour swap costs and no plugin is re-instantiated.
    ///     </para>
    ///     <para>
    ///         Returns false — and touches nothing — for an out-of-range or
    ///         no-op move, so a drag that ends where it started does not write
    ///         the config file or re-push the chain.
    ///     </para>
    /// </remarks>
    public bool Move(int fromIndex, int toIndex)
    {
        if (fromIndex < 0 || fromIndex >= Slots.Count) return false;
        if (toIndex < 0 || toIndex >= Slots.Count) return false;

        if (fromIndex == toIndex) return false;
        Slots.Move(fromIndex, toIndex);
        Renumber();
        Persist();
        PushToEngine();
        return true;
    }

    private void Persist()
        => persist(Slots
            .Select(s => new VstChainEntry
            { Id = s.Id, PluginPath = s.PluginPath, Bypass = s.Bypass, Player = s.Player })
            .ToList());

    private void PushToEngine()
    {
        var snapshot = Slots
            // A slot the scan did not find stays in the saved chain but never reaches the engine.
            .Where(s => !s.IsUnavailable)
            .Select(s => new VstChainEntry
            { Id = s.Id, PluginPath = s.PluginPath, Bypass = s.Bypass, Player = s.Player })
            .ToList();
        host.SetGuitarVstChain(snapshot);
    }

    /// <summary>
    ///     Restates each slot's printed 1-based number after the collection
    ///     changes. It has to be a WRITE: an <c>ObservableCollection.Move</c>
    ///     raises no property change on the items it moved, so a number derived
    ///     through <c>$parent</c> would keep the order the chain had before the
    ///     drag.
    /// </summary>
    private void Renumber()
    {
        for (var i = 0; i < Slots.Count; i++)
            Slots[i].DisplayIndex = i + 1;
    }

    private void Wire(VstChainSlotViewModel slot)
    {
        slot.RemoveRequested = Remove;
        slot.BypassChanged = (s, bypass) =>
        {
            host.SetGuitarVstSlotBypass(s.Id, bypass);
            Persist();
        };
        slot.EditorChanged = (s, open) => host.ToggleGuitarVstSlotEditor(s.Id, open);
        // Moving a slot to another SEAT is an engine reseat, not a UI flag:
        // ApplyGuitarVstChainCore detaches the plugin and re-attaches it to the
        // new player's input chain. Persist too — a seat that only lived until
        // the next launch is not an assignment.
        slot.PlayerChanged = (_, _) =>
        {
            Persist();
            PushToEngine();
        };
        slot.AttachSeats(Seats);
    }

    // MoveGuitarSlotUp/Down are gone (0.54) — see `Move(from, to)` above,
    // which the Tools popover's drag drives. It
    // is the same three statements generalized to an arbitrary destination.

    private void Remove(VstChainSlotViewModel slot)
    {
        if (!Slots.Remove(slot)) return;
        Renumber();
        // Close the editor first so the native VST window goes away cleanly
        // before the engine tears down the slot below.
        try { slot.EditorOpen = false; } catch { /* best-effort */ }
        Persist();
        PushToEngine();
    }
}
