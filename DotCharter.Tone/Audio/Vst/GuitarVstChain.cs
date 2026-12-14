using DotCharter.Localization;
using DotCharter.Tone.Diagnostics;
using JuceSharp;

namespace DotCharter.Tone.Audio.Vst;

/// <summary>
///     The in-process guitar VST chain of <see cref="JuceAudioPlaybackService" />:
///     the loaded slots, the seat and bypass the app asked for per slot, the
///     requested order, the queued request and its generation. Moved out of the
///     service unchanged.
/// </summary>
/// <remarks>
///     It works under the service's own locks, handed in: <c>_gate</c> guards
///     every field here (methods named <c>…Locked</c> expect the caller to hold
///     it) and is never held across a native call; <c>_vstGate</c> serializes
///     every load, unload and reorder against engine teardown. The engine is
///     read through the service's getter, so there is still one engine handle.
///     A rebuild takes the chain through <see cref="SnapshotLocked" /> and
///     <see cref="MergePendingLocked" /> and queues it again, so the chain
///     survives an engine REBUILD.
/// </remarks>
internal sealed class GuitarVstChain
{
    private readonly object _gate;
    private readonly SemaphoreSlim _vstGate;
    private readonly Func<JuceAudioEngine?> _engine;
    private readonly IAppLogger? _logger;
    private readonly IStatusBarService? _statusBar;
    private readonly ILocalizationService _localization;
    private readonly Func<bool> _outOfProcess;
    private readonly Func<IReadOnlyList<VstChainEntry>, Task> _applySandbox;
    private readonly Action<Guid, bool> _slotLoadChanged;
    private readonly Action<Guid> _slotEditorClosed;

    private long _guitarChainGeneration;
    private List<Guid> _guitarChainOrder = [];

    // Pending "open editor" intent per slot, set when the user toggles a
    // slot's editor before its async load finishes and consumed when it lands.
    private readonly HashSet<Guid> _guitarPendingEditorOpen = [];

    // Newest chain intent until its worker applies it. Kept even with a live
    // engine so an already-started rebuild cannot lose a request waiting on VST I/O.
    private List<VstChainEntry>? _pendingGuitarChain;

    // Active guitar-VST chain plugins, keyed by the persistent slot Id so we
    // can diff against the next requested chain and only reload what changed.
    private readonly Dictionary<Guid, JuceAudioPlugin> _guitarChain = [];

    // ABI v28: which SEAT each loaded slot is attached to. Kept managed-side
    // rather than read back from the plugin, because a BYPASSED slot is detached
    // natively and would report -1 — and the rehydration lists (device change,
    // sandbox mode switch) must carry a bypassed slot's seat too, or un-bypassing it
    // after a device change silently lands it on player 1.
    private readonly Dictionary<Guid, int> _guitarSlotPlayer = [];

    /// <summary>
    ///     The BYPASS the app asked for, per slot — the twin of
    ///     <see cref="_guitarSlotPlayer" /> and kept managed-side for the same
    ///     reason it is.
    ///     <para>
    ///         <b>Never read <c>JuceAudioPlugin.Bypass</c> to answer this.</b> That
    ///         property means "not in any seat's input chain", and since the wave-4
    ///         wrapper audit it is derived from the engine rather than cached — so a
    ///         plugin that has been LOADED but never attached (an instrument, a slot
    ///         mid-load, one whose attach threw) reads <c>true</c>. Three sites used
    ///         it as the app's intent and each turned that into a real fault: the
    ///         device-change and sandbox-switch snapshots wrote <c>Bypass = true</c>
    ///         into the rehydration DTO, so an ACTIVE plugin came back bypassed
    ///         after a device change; and the chain differ read it twice, skipping a
    ///         re-seat that was needed and emitting a phantom bypass op that was
    ///         not. This dictionary is written wherever the app decides a slot's
    ///         bypass and is the only thing any of them read.
    ///     </para>
    /// </summary>
    private readonly Dictionary<Guid, bool> _guitarSlotBypass = [];

    public GuitarVstChain(object gate, SemaphoreSlim vstGate, Func<JuceAudioEngine?> engine, IAppLogger? logger,
        IStatusBarService? statusBar, ILocalizationService localization, Func<bool> outOfProcess,
        Func<IReadOnlyList<VstChainEntry>, Task> applySandbox, Action<Guid, bool> slotLoadChanged, Action<Guid> slotEditorClosed)
    {
        _gate = gate;
        _vstGate = vstGate;
        _engine = engine;
        _logger = logger;
        _statusBar = statusBar;
        _localization = localization;
        _outOfProcess = outOfProcess;
        _applySandbox = applySandbox;
        _slotLoadChanged = slotLoadChanged;
        _slotEditorClosed = slotEditorClosed;
    }

    public bool IsSlotLoaded(Guid id)
    {
        lock (_gate)
            return _guitarChain.ContainsKey(id);
    }

    public void SetGuitarVstChain(IReadOnlyList<VstChainEntry> entries)
    {
        // Take an immutable snapshot so the worker thread doesn't race with
        // further UI edits before it runs.
        var snapshot = entries.Select(e => new VstChainEntry
        {
            Id = e.Id,
            PluginPath = e.PluginPath,
            Bypass = e.Bypass,
            State = e.State?.ToArray(),
            // ABI v28: a slot's SEAT travels with it. Dropping it here would
            // silently re-seat every per-player slot onto player 1 the moment
            // anything re-applied the chain — the same shape of bug as a model
            // field with no writer.
            Player = e.Player,
        }).ToList();

        // Engine may not exist yet at startup (settings restore happens on a
        // worker that can fire before InitializeAudioEngineAsync completes).
        // Queue the chain so ReplaceEngine can apply it once the engine
        // comes up; otherwise the user would see an empty FX chain even
        // though their saved chain is non-empty.
        //
        // Under _gate because this is a check-then-act against _engine, and the
        // drain (ReplaceEngineGated) runs on the engine worker. Unsynchronized,
        // the restore worker could read _engine == null, the engine worker could
        // then publish _engine and drain a still-empty queue, and only then would
        // the restore worker write _pendingGuitarChain — which nothing reads
        // again. The user's saved FX chain silently never loads, which is the
        // exact bug this queue was added to fix.
        long generation;
        lock (_gate)
        {
            generation = ++_guitarChainGeneration;
            // Keep the newest request even while an engine exists: a rebuild
            // may already own _vstGate and be about to tear that engine down.
            _pendingGuitarChain = snapshot;
            if (_engine() == null)
            {
                _logger?.Info(AppLogCategory.Audio,
                    $"VST3 chain queued ({snapshot.Count} slot(s)): audio engine not yet initialised.");
                return;
            }
        }

        QueueGuitarVstChain(snapshot, generation);
    }

    public void QueueGuitarVstChain(IReadOnlyList<VstChainEntry> snapshot, long generation)
    {
        const string taskId = "guitar-vst-chain-apply";
        _statusBar?.BeginTask(taskId,
            snapshot.Count == 0
                ? _localization["Progress_ClearingGuitarVstChain"]
                : _localization.Plural("Progress_LoadingGuitarVstChainOne", "Progress_LoadingGuitarVstChain", snapshot.Count),
            indeterminate: true);
        _ = Task.Run(async () =>
        {
            try
            {
                await VstChainWork.RunAsync(_vstGate, () =>
                {
                    lock (_gate) return generation == _guitarChainGeneration;
                }, async () =>
                {
                    if (_outOfProcess()) await _applySandbox(snapshot).ConfigureAwait(false);
                    else ApplyGuitarVstChainCore(snapshot);
                    lock (_gate)
                    {
                        if (_engine() is not null && generation == _guitarChainGeneration) _pendingGuitarChain = null;
                    }
                }).ConfigureAwait(false);
            }
            catch (Exception ex) { _logger?.Error(AppLogCategory.Audio, "VST3 chain apply failed", ex); }
            finally { _statusBar?.CompleteTask(taskId); }
        });
    }

    private void ApplyGuitarVstChainCore(IReadOnlyList<VstChainEntry> entries)
    {
        // Snapshot the engine once. It cannot be swapped out from under us:
        // our caller holds _vstGate and ReplaceEngineCore now acquires the
        // same gate before tearing the engine down.
        var engine = _engine();
        if (engine == null) return;

        // Phase 1 (locked): diff against the live chain. Detach the slots that
        // are leaving from the dictionary and collect the entries that still
        // need a native load. NOTHING native happens under the lock.
        var toLoad = new List<VstChainEntry>();
        var toUnload = new List<(Guid Id, JuceAudioPlugin Plugin)>();
        lock (_gate)
        {
            _guitarChainOrder = entries.Select(e => e.Id).ToList();
            foreach (var kv in _guitarChain.ToList())
            {
                var desired = entries.FirstOrDefault(e => e.Id == kv.Key);
                if (desired == null || !string.Equals(desired.PluginPath, kv.Value.Path, StringComparison.OrdinalIgnoreCase))
                {
                    // Removed from the map HERE so nothing can reach the slot
                    // again; the actual teardown happens unlocked below.
                    _guitarChain.Remove(kv.Key);
                    _guitarSlotPlayer.Remove(kv.Key);
                    _guitarSlotBypass.Remove(kv.Key);
                    if (desired == null) _guitarPendingEditorOpen.Remove(kv.Key);
                    toUnload.Add((kv.Key, kv.Value));
                }
            }

            foreach (var entry in entries)
            {
                if (_guitarChain.ContainsKey(entry.Id))
                {
                    // Record intent only. The unlocked final ordering pass
                    // applies seat, bypass and order together to the live objects.
                    _guitarSlotPlayer[entry.Id] = entry.Player;
                    _guitarSlotBypass[entry.Id] = entry.Bypass;
                    continue;
                }

                if (string.IsNullOrWhiteSpace(entry.PluginPath) || !File.Exists(entry.PluginPath) && !Directory.Exists(entry.PluginPath))
                {
                    _logger?.Warning(AppLogCategory.Audio, $"VST3 chain: missing plugin '{entry.PluginPath}'.");
                    continue;
                }

                toLoad.Add(entry);
            }
        }

        // Phase 1b (unlocked): native UNLOADS. Tearing a VST3 down is as slow
        // as loading one — the host has to leave the plugin's own shutdown, and
        // an editor teardown, before returning — and this must not run inside
        // _gate, which six UI-thread setters (volume, mute, speed, …) contend
        // on: removing one big amp sim would freeze the UI for as long as
        // the plugin takes to close, and violate the service's own rule that
        // _gate is never held across a P/Invoke. The slots are already out of
        // the dictionary, so nobody else can touch them.
        foreach (var (id, plugin) in toUnload)
        {
            try { plugin.DetachFromInput(); } catch { /* ignored */ }
            try { plugin.Dispose(); } catch { /* ignored */ }
            // Raised unlocked too: a subscriber that calls back into the
            // service would otherwise re-enter _gate from inside it.
            try { _slotLoadChanged(id, false); } catch { /* ignored */ }
        }

        // Phase 2 (unlocked): native loads. Big amp sims (Helix, BIAS) spend
        // multiple seconds inside LoadPlugin; holding _gate across that used
        // to block SwapMasterSourceLocked — at startup the song "decode"
        // was really just waiting here for the whole Helix load. Loads stay
        // strictly serialized by _vstGate (held by our caller), which also
        // keeps ReplaceEngineCore from destroying the engine mid-load.
        foreach (var entry in toLoad)
        {
            JuceAudioPlugin plugin;
            try { plugin = engine.LoadPlugin(entry.PluginPath); }
            catch (Exception ex)
            {
                _logger?.Error(AppLogCategory.Audio, $"VST3 chain: failed to load '{entry.PluginPath}'", ex);
                continue;
            }
            try
            {
                // ABI v28: the slot declares which seat's input chain it
                // processes. Player 0 is the single-player chain, unchanged.
                VstRebuildState.Restore(plugin, entry.State, () =>
                {
                    if (!entry.Bypass) plugin.AttachToInput(entry.Player);
                    else plugin.Bypass = true;
                }); // syncs wrapper state; native detach is a no-op when not attached
            }
            catch (Exception ex)
            {
                _logger?.Error(AppLogCategory.Audio, $"VST3 chain: attach failed for '{entry.PluginPath}'", ex);
                try { plugin.Dispose(); } catch { /* ignored */ }
                continue;
            }

            bool pendingEditorOpen;
            lock (_gate)
            {
                _guitarChain[entry.Id] = plugin;
                _guitarSlotPlayer[entry.Id] = entry.Player;
                // The intent this slot was loaded WITH. Recorded next to the
                // seat and for the same reason: the plugin cannot be asked.
                _guitarSlotBypass[entry.Id] = entry.Bypass;
                pendingEditorOpen = _guitarPendingEditorOpen.Remove(entry.Id);
            }

            // Relay native X-button closes so the slot's editor toggle
            // doesn't go stale (stale = the next click hides a window
            // that is gone instead of reopening it).
            var slotId = entry.Id;
            plugin.EditorClosedByUser += () =>
            {
                _logger?.Info(AppLogCategory.Audio, $"VST3 chain editor: slot {slotId} closed by user.");
                try { _slotEditorClosed(slotId); } catch { /* ignored */ }
            };
            _logger?.Info(AppLogCategory.Audio, $"VST3 chain: added '{Path.GetFileName(entry.PluginPath)}' (bypassed={entry.Bypass}).");
            try { _slotLoadChanged(entry.Id, true); } catch { /* ignored */ }

            if (pendingEditorOpen)
            {
                var pluginSnapshot = plugin;
                _logger?.Info(AppLogCategory.Audio,
                    $"VST3 chain editor: opening slot {entry.Id} from deferred toggle (plugin finished loading).");
                _ = Task.Run(() =>
                {
                    try
                    {
                        if (_engine() != null) VstPluginFacts.ShowPluginEditorForegrounded(pluginSnapshot);
                    }
                    catch (Exception ex)
                    {
                        _logger?.Warning(AppLogCategory.Audio, "Deferred VST3 chain editor open failed", ex);
                    }
                });
            }
        }

        ReapplyGuitarInputOrder();
    }

    // Caller owns _vstGate. Detaching and attaching reuse the plugin objects,
    // including their opaque state and editor; no reload is needed to reorder.
    private void ReapplyGuitarInputOrder()
    {
        List<(JuceAudioPlugin Plugin, int Player, bool BypassIntent)> slots;
        lock (_gate)
        {
            slots = _guitarChainOrder.Where(_guitarChain.ContainsKey)
                .Select(id => (_guitarChain[id], _guitarSlotPlayer.GetValueOrDefault(id),
                    _guitarSlotBypass.GetValueOrDefault(id))).ToList();
        }
        VstInputOrder.Apply(slots, plugin =>
        {
            try { plugin.DetachFromInput(); }
            catch (Exception ex) { _logger?.Warning(AppLogCategory.Audio, "VST3 chain detach for reorder failed", ex); }
        }, (plugin, player) =>
        {
            try { plugin.AttachToInput(player); }
            catch (Exception ex) { _logger?.Warning(AppLogCategory.Audio, "VST3 chain attach for reorder failed", ex); }
        });
    }

    /// <summary>Remembers (or drops) the wish to open a slot's editor once it has loaded.</summary>
    public void RememberPendingEditorOpen(Guid id, bool open)
    {
        lock (_gate)
        {
            if (open) _guitarPendingEditorOpen.Add(id);
            else _guitarPendingEditorOpen.Remove(id);
        }
    }

    /// <summary>The in-process half of the service's <c>ToggleGuitarVstSlotEditor</c>.</summary>
    public void ToggleGuitarVstSlotEditor(Guid id, bool open)
    {
        JuceAudioPlugin? plugin;
        bool slotKnown;
        lock (_gate)
        {
            slotKnown = _guitarChain.TryGetValue(id, out plugin);
            if (!slotKnown || plugin == null)
            {
                // Slot not (yet) loaded - chain apply runs on a worker and
                // can take seconds for big amp sims like BIAS FX / Helix.
                // Remember the intent so the editor pops up automatically
                // once ApplyGuitarVstChainCore finishes adding the slot.
                if (open) _guitarPendingEditorOpen.Add(id);
                else _guitarPendingEditorOpen.Remove(id);
            }
        }
        if (_engine() == null)
        {
            _logger?.Warning(AppLogCategory.Audio,
                $"VST3 chain editor toggle ignored: engine not initialised (slot {id}).");
            return;
        }
        if (!slotKnown || plugin == null)
        {
            _logger?.Warning(AppLogCategory.Audio,
                $"VST3 chain editor toggle deferred: slot {id} not loaded yet (will auto-{(open ? "open" : "stay-closed")} on completion).");
            return;
        }

        // Editor toggle dispatches into the JuceHost message thread inside
        // the native DLL, which owns its own message loop. Run on a worker
        // so we never block the Avalonia UI thread while the plugin builds
        // its window.
        var pluginSnapshot = plugin;
        _ = Task.Run(() =>
        {
            try
            {
                _logger?.Info(AppLogCategory.Audio,
                    $"VST3 chain editor: {(open ? "show" : "hide")} slot {id}.");
                if (open) VstPluginFacts.ShowPluginEditorForegrounded(pluginSnapshot);
                else pluginSnapshot.HideEditor();
            }
            catch (Exception ex)
            {
                _logger?.Warning(AppLogCategory.Audio, "VST3 editor toggle failed", ex);
            }
        });
    }

    /// <summary>The in-process half of the service's <c>SetGuitarVstSlotBypass</c>.</summary>
    public void SetGuitarVstSlotBypass(Guid id, bool bypass)
    {
        lock (_gate)
        {
            if (!_guitarChain.ContainsKey(id)) return;
            _guitarSlotBypass[id] = bypass;
        }

        // Serialize against chain updates and engine teardown. Read current
        // intent on the worker so older bypass workers cannot undo a newer toggle.
        _ = Task.Run(async () =>
        {
            if (!await _vstGate.TryEnterAsync().ConfigureAwait(false)) return;
            try { ReapplyGuitarInputOrder(); }
            finally { _vstGate.Release(); }
        });
    }

    // ------------------------------------------------------------------
    //  The service's reads and resets. Every caller holds _gate.
    // ------------------------------------------------------------------

    public bool IsEmptyLocked => _guitarChain.Count == 0;

    /// <summary>The live slots in requested order, with the app's seat and bypass intent.</summary>
    public List<(Guid Id, JuceAudioPlugin Plugin, int Player, bool BypassIntent)> SnapshotLocked()
        => _guitarChain
            .OrderBy(kv => _guitarChainOrder.IndexOf(kv.Key))
            .Select(kv => (kv.Key, kv.Value, Player: _guitarSlotPlayer.GetValueOrDefault(kv.Key),
                BypassIntent: _guitarSlotBypass.GetValueOrDefault(kv.Key)))
            .ToList();

    /// <summary>The live slots as chain entries, for a hosting mode switch.</summary>
    public List<VstChainEntry> EntriesLocked()
        => _guitarChain
            .OrderBy(kv => _guitarChainOrder.IndexOf(kv.Key))
            .Select(kv => new VstChainEntry
            {
                Id = kv.Key, PluginPath = kv.Value.Path,
                // The APP's intent, not `kv.Value.Bypass`: the wrapper's
                // property means "not in any seat's input chain", so a
                // slot that is loaded but not (yet) attached reads
                // bypassed — and this snapshot is what the sandbox is
                // rebuilt FROM, so an active plugin came back bypassed
                // after a mode switch.
                Bypass = _guitarSlotBypass.GetValueOrDefault(kv.Key),
                Player = _guitarSlotPlayer.GetValueOrDefault(kv.Key),
            })
            .ToList();

    /// <summary>Forgets every live slot (the plugins were or will be disposed by the caller).</summary>
    public List<JuceAudioPlugin> ClearLocked()
    {
        var plugins = _guitarChain.Values.ToList();
        _guitarChain.Clear();
        _guitarSlotPlayer.Clear();
        _guitarSlotBypass.Clear();
        return plugins;
    }

    /// <summary>Takes the loaded plugins out of the chain for a hosting mode switch; seat and bypass intent stay.</summary>
    public List<(Guid Id, JuceAudioPlugin Plugin)> TakePluginsLocked()
    {
        var snapshot = _guitarChain.Select(kv => (kv.Key, kv.Value)).ToList();
        _guitarChain.Clear();
        return snapshot;
    }

    public bool TakePendingEditorOpenLocked(Guid id) => _guitarPendingEditorOpen.Remove(id);

    public void ForgetPendingEditorOpenLocked(Guid id) => _guitarPendingEditorOpen.Remove(id);

    /// <summary>Merges the queued request with the rebuild's reload list and keeps the result queued.</summary>
    public List<VstChainEntry>? MergePendingLocked(List<VstChainEntry>? reload, out long generation)
    {
        var queued = VstRebuildState.Merge(_pendingGuitarChain, reload);
        generation = _guitarChainGeneration;
        _pendingGuitarChain = queued;
        return queued;
    }
}
