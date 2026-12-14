using DotCharter.Localization;
using DotCharter.Tone.Diagnostics;
using JuceSharp;

namespace DotCharter.Tone.Audio.Vst.Sandbox;

/// <summary>
///     The sandbox side of <see cref="JuceAudioPlaybackService" />'s VST hosting
///     (ABI v50): the four seat contexts, their chain edits, editor and bypass
///     messages, crash reports and per-seat rebuild. Moved out of the service
///     unchanged; the instrument's load and unload stay in the service because
///     they swap its MIDI sink.
/// </summary>
/// <remarks>
///     It works under the service's locks, handed in: the sandbox gate guards
///     the seats' tables and <c>_vstGate</c> serializes every child call against
///     engine teardown (methods named <c>…Locked</c> expect the caller to hold
///     it). The engine is read through the service's getter, so there is still
///     one engine handle. An engine REBUILD re-arms every seat through
///     <see cref="RearmLocked" />, which the service calls from its swap.
/// </remarks>
internal sealed class VstSandboxHosting
{
    private readonly object _sandboxGate;
    private readonly SemaphoreSlim _vstGate;
    private readonly IAppLogger? _logger;

    public VstSandboxHosting(object gate, SemaphoreSlim vstGate, IAppLogger? logger,
        ILocalizationService localization, IStatusBarService? statusBar)
    {
        _sandboxGate = gate;
        _vstGate = vstGate;
        _logger = logger;
        Seats = Enumerable.Range(0, JuceAudioEngine.MaxPlayers).Select(player =>
        {
            var seat = new VstSandboxSeat(player, _sandboxGate, () => Engine(), () => HostFactory(), _logger);
            seat.EditorClosed += slot => OnEditorClosed(seat, slot);
            seat.Recovery = new VstSandboxRecovery(_sandboxGate, seat.Desired, _vstGate, _logger, localization, statusBar,
                new VstSandboxRecoveryLink
                {
                    TaskId = $"vst-sandbox-restart-{player}",
                    IsActive = () => IsActive?.Invoke() == true && !seat.Desired.IsEmpty,
                    IsCurrentHost = host => { lock (_sandboxGate) return ReferenceEquals(seat.Host, host); },
                    MarkGaveUp = () => { lock (_sandboxGate) seat.GaveUp = true; },
                    NotifySlotsUnloaded = () => NotifySlotsUnloadedAfterCrash(seat),
                    LiveSlotIds = seat.LiveSlotIds,
                    CurrentHost = () => { lock (_sandboxGate) return seat.Host; },
                    ReadHeartbeat = seat.ReadHeartbeat,
                    HealthInterval = () => HealthInterval,
                    ShutdownLocked = () => seat.ShutdownAsync(disarmBridge: true),
                    RebuildLocked = () => RebuildSandboxLockedAsync(seat),
                }, delay => RestartDelay(delay));
            return seat;
        }).ToArray();
    }

    // Seams a test swaps through the service's internal constructor.
    public Func<IJuceAudioEngine?> Engine { get; set; } = () => null;
    public Func<IVstSandboxHost> HostFactory { get; set; } = () => new VstSandboxHost();
    public Func<TimeSpan, Task> RestartDelay { get; set; } = delay => Task.Delay(delay);
    public IVstSandboxStopWait StopWait { get; set; } = new VstSandboxStopWait();
    public TimeSpan HealthInterval { get; set; } = VstSandboxRecoveryLink.DefaultHealthInterval;

    // The service's side: its mode flag, its events and its editor/instrument paths.
    public required Func<bool> IsActive { get; init; }
    public required Func<bool> IsOutOfProcess { get; init; }
    public required Action<Guid, bool> SlotLoadChanged { get; init; }
    public required Action<Guid> SlotEditorClosed { get; init; }
    public required Action InstrumentEditorClosed { get; init; }
    public required Action<bool> InstrumentLoadChanged { get; init; }
    public required Action ReportInstrumentLoaded { get; init; }
    public required Func<Guid, bool> TakePendingEditorOpen { get; init; }
    public required Action<Guid> ForgetPendingEditorOpen { get; init; }
    public required Func<IVstSandboxChannel, string, bool, Task> SendEditorToggle { get; init; }
    public required Func<string, Task> LoadInstrumentLocked { get; init; }

    /// <summary>Each context owns its live slots, desired state and recovery policy.</summary>
    public VstSandboxSeat[] Seats { get; }

    public bool InstrumentLoaded => Seats[0].InstrumentLoaded;

    /// <summary>The seat whose child hosts <paramref name="id" />. Caller holds the sandbox gate.</summary>
    public VstSandboxSeat? SlotOwner(Guid id) => Seats.FirstOrDefault(seat => seat.Slots.ContainsKey(id));

    /// <summary>Stops all seat children and disarms every seat. Caller holds _vstGate.</summary>
    public Task ShutdownSandboxLockedAsync(bool disarmBridge)
        => VstSandboxShutdown.StopAsync(Seats, disarmBridge, StopWait);

    /// <summary>Re-arms surviving children synchronously; pipe preparation waits behind _vstGate.</summary>
    public void RearmLocked(IJuceAudioEngine engine)
    {
        foreach (var seat in Seats) seat.Rearm(engine);
        NotifyEngineReconfigured();
    }

    /// <summary>A mode switch into the sandbox gives every seat a fresh restart budget.</summary>
    public void ResetForSandboxMode()
    {
        foreach (var seat in Seats)
        {
            seat.Recovery.ResetBudget();
            lock (_sandboxGate) seat.GaveUp = false;
        }
    }

    /// <summary>Every seat's desired chain and the instrument, for a switch back in-process.</summary>
    public (List<VstChainEntry> Chain, string? InstrumentPath) DesiredForModeSwitch()
    {
        lock (_sandboxGate)
        {
            var chain = Seats.SelectMany(seat => seat.Desired.Chain).Select(e => new VstChainEntry
            { Id = e.Id, PluginPath = e.PluginPath, Bypass = e.Bypass, Player = e.Player }).ToList();
            return (chain, Seats[0].Desired.InstrumentPath);
        }
    }

    /// <summary>Records a slot's bypass on its owner; false when no child hosts the slot.</summary>
    public bool SetSlotBypass(Guid id, bool bypass)
    {
        lock (_sandboxGate)
        {
            var seat = SlotOwner(id);
            if (seat == null) return false;
            var slot = seat.Slots[id];
            seat.Slots[id] = (slot.Path, bypass, slot.Player);
            var desired = seat.Desired.Chain.FirstOrDefault(e => e.Id == id);
            desired?.Bypass = bypass;
        }
        return true;
    }

    private async Task SendPrepareAsync(IVstSandboxChannel host)
    {
        var sr = Engine()?.SampleRate ?? 0;
        var blk = Engine()?.BufferFrames ?? 0;
        if (sr <= 0 || blk <= 0) return;
        await VstSandboxCalls.TrySendAsync(host,
            new VstSandboxRequest { Op = "prepare", Sr = sr, Block = blk }, TimeSpan.FromSeconds(30),
            ex => _logger?.Warning(AppLogCategory.Audio, $"Sandbox prepare({sr}/{blk}) failed", ex))
            .ConfigureAwait(false);
    }

    /// <summary>The device format changed (in-place reconfigure, or a full
    /// engine swap's re-arm) — push it to the child. Fire-and-forget;
    /// serialized on _vstGate, so it runs after the caller's own gated work.</summary>
    public void NotifyEngineReconfigured()
    {
        if (!IsOutOfProcess()) return;
        _ = Task.Run(async () =>
        {
            if (!await _vstGate.TryEnterAsync().ConfigureAwait(false)) return;
            try
            {
                foreach (var seat in Seats)
                {
                    IVstSandboxHost? host;
                    lock (_sandboxGate) host = seat.Host;
                    if (host is { IsRunning: true } && Engine() != null)
                        await SendPrepareAsync(host).ConfigureAwait(false);
                }
            }
            catch (Exception ex) { _logger?.Warning(AppLogCategory.Audio, "Sandbox prepare after a device change failed", ex); }
            finally { _vstGate.Release(); }
        });
    }

    /// <summary>Sandbox counterpart of ApplyGuitarVstChainCore. Caller holds _vstGate.</summary>
    public async Task ApplySandboxGuitarChainCoreAsync(IReadOnlyList<VstChainEntry> entries)
    {
        var engine = Engine();
        if (engine == null) return;
        if (entries.Any(e => e.Player < 0 || e.Player >= Seats.Length))
            throw new ArgumentOutOfRangeException(nameof(entries));

        await VstSandboxChainEdit.ApplyAsync(_sandboxGate, Seats, entries,
            UnloadSandboxSlotAsync, ApplySandboxSeatChainCoreAsync, _logger).ConfigureAwait(false);
    }

    private async Task UnloadSandboxSlotAsync(VstSandboxSeat seat, Guid id, bool removedEntirely)
    {
        if (seat.Host is { IsRunning: true } host)
        {
            var reply = await VstSandboxCalls.TrySendAsync(host,
                new VstSandboxRequest { Op = "unload", Slot = id.ToString() }, TimeSpan.FromSeconds(30),
                ex => _logger?.Warning(AppLogCategory.Audio, $"Sandbox unload({id}) failed", ex)).ConfigureAwait(false);
            if (reply is not { Ok: true })
                throw new IOException($"Sandbox unload({id}) was not acknowledged: {reply?.Error ?? "no reply"}.");
        }
        lock (_sandboxGate)
        {
            seat.Slots.Remove(id);
            seat.Desired.PluginStates.Remove(id.ToString());
        }
        if (removedEntirely)
            ForgetPendingEditorOpen(id);
        try { SlotLoadChanged(id, false); } catch { /* ignored */ }
    }

    private async Task ApplySandboxSeatChainCoreAsync(VstSandboxSeat seat, IReadOnlyList<VstChainEntry> entries)
    {
        if (entries.Count == 0)
        {
            await seat.StopIfEmptyAsync().ConfigureAwait(false);
            return;
        }
        var engine = Engine();
        if (engine == null) return;
        var host = await seat.EnsureAsync(engine).ConfigureAwait(false);

        // Phase 2: load new slots / sync bypass on surviving ones.
        foreach (var entry in entries)
        {
            (string Path, bool Bypass, int Player)? existing;
            lock (_sandboxGate)
                existing = seat.Slots.TryGetValue(entry.Id, out var e) ? e : null;

            if (existing is { } live)
            {
                if (live.Bypass != entry.Bypass)
                {
                    var ack = await VstSandboxCalls.TrySendAsync(host,
                        new VstSandboxRequest { Op = "bypass", Slot = entry.Id.ToString(), Value = entry.Bypass },
                        TimeSpan.FromSeconds(10),
                        ex => _logger?.Warning(AppLogCategory.Audio, $"Sandbox bypass({entry.Id}) failed", ex))
                        .ConfigureAwait(false);
                    if (ack != null)
                        lock (_sandboxGate) seat.Slots[entry.Id] = (live.Path, entry.Bypass, live.Player);
                }
                continue;
            }

            if (seat.RejectedLoads.ShouldSkip(entry, _logger)) continue;

            // 180 s: a cold first-run scan of a big amp sim (BIAS FX, Helix)
            // takes tens of seconds. Awaited — no thread waits for it.
            var response = await VstSandboxCalls.TrySendAsync(host, VstSandboxChainPlan.LoadRequest(entry),
                TimeSpan.FromSeconds(180),
                ex => _logger?.Error(AppLogCategory.Audio, $"VST3 chain (sandbox): failed to load '{entry.PluginPath}'", ex))
                .ConfigureAwait(false);
            if (response == null) continue;
            if (response is not { Ok: true })
            {
                seat.RejectedLoads.Remember(entry, response);
                _logger?.Error(AppLogCategory.Audio,
                    $"VST3 chain (sandbox): child rejected '{entry.PluginPath}': {response.Error ?? "unknown error"}");
                continue;
            }

            bool pendingEditorOpen;
            lock (_sandboxGate) seat.Slots[entry.Id] = (entry.PluginPath, entry.Bypass, entry.Player);
            if (!seat.IsReplaying)
                await seat.Recovery.ReplayStateAsync(host, SnapshotSandboxSlotState(seat, entry.Id)).ConfigureAwait(false);
            pendingEditorOpen = TakePendingEditorOpen(entry.Id);
            _logger?.Info(AppLogCategory.Audio,
                $"VST3 chain (sandbox): added '{response.Name ?? Path.GetFileName(entry.PluginPath)}' (bypassed={entry.Bypass}).");
            try { SlotLoadChanged(entry.Id, true); } catch { /* ignored */ }

            if (pendingEditorOpen)
                await SendEditorToggle(host, entry.Id.ToString(), true).ConfigureAwait(false);
        }

        // Phase 3: enforce the requested processing order.
        await VstSandboxCalls.TrySendAsync(host, new VstSandboxRequest
        {
            Op = "reorder",
            Slots = entries.Select(e => e.Id.ToString()).ToArray(),
        }, TimeSpan.FromSeconds(10),
            ex => _logger?.Warning(AppLogCategory.Audio, "Sandbox reorder failed", ex))
            .ConfigureAwait(false);

        await seat.StopIfEmptyAsync().ConfigureAwait(false);
    }

    private Dictionary<string, string> SnapshotSandboxSlotState(VstSandboxSeat seat, Guid id)
    {
        lock (_sandboxGate)
        {
            var slot = id.ToString();
            return seat.Desired.PluginStates.TryGetValue(slot, out var state)
                ? new Dictionary<string, string> { [slot] = state } : [];
        }
    }

    public async Task SendSandboxOwnedEditorToggleAsync(string slotId, bool open)
    {
        if (!await _vstGate.TryEnterAsync().ConfigureAwait(false)) return;
        try
        {
            IVstSandboxHost? host;
            lock (_sandboxGate)
            {
                host = slotId == VstSandboxProtocol.InstrumentSlotId ? Seats[0].Host
                    : Guid.TryParse(slotId, out var id) ? SlotOwner(id)?.Host : null;
            }
            if (IsOutOfProcess() && host is { IsRunning: true })
                await SendEditorToggle(host, slotId, open).ConfigureAwait(false);
        }
        finally { _vstGate.Release(); }
    }

    public async Task SendSandboxOwnedBypassAsync(Guid id)
    {
        if (!await _vstGate.TryEnterAsync().ConfigureAwait(false)) return;
        try
        {
            IVstSandboxHost? host;
            bool bypass;
            lock (_sandboxGate)
            {
                var seat = SlotOwner(id);
                if (seat == null) return;
                host = seat.Host;
                var entry = seat.Slots[id];
                bypass = entry.Bypass;
            }
            if (IsOutOfProcess() && host is { IsRunning: true })
            {
                await VstSandboxCalls.TrySendAsync(host,
                    new VstSandboxRequest { Op = "bypass", Slot = id.ToString(), Value = bypass }, TimeSpan.FromSeconds(10),
                    ex => _logger?.Warning(AppLogCategory.Audio, $"Sandbox bypass({id}) failed", ex)).ConfigureAwait(false);
            }
        }
        finally { _vstGate.Release(); }
    }

    private void OnEditorClosed(VstSandboxSeat seat, string slotId)
    {
        if (seat.Host is { } running) seat.Recovery.CaptureStateInBackground(running);
        if (slotId == VstSandboxProtocol.InstrumentSlotId)
        {
            _logger?.Info(AppLogCategory.Audio, "Instrument VST editor (sandbox): closed by user.");
            try { InstrumentEditorClosed(); } catch { /* ignored */ }
            return;
        }
        if (Guid.TryParse(slotId, out var id))
        {
            _logger?.Info(AppLogCategory.Audio, $"VST3 chain editor (sandbox): slot {id} closed by user.");
            try { SlotEditorClosed(id); } catch { /* ignored */ }
        }
    }

    /// <summary>Clears and reports only the failed child's live slots.</summary>
    private void NotifySlotsUnloadedAfterCrash(VstSandboxSeat seat)
    {
        var (slots, instrument) = seat.ClearLive();
        foreach (var id in slots)
            try { SlotLoadChanged(id, false); } catch { /* ignored */ }
        if (instrument)
            try { InstrumentLoadChanged(false); } catch { /* ignored */ }
    }

    /// <summary>Rebuilds and replays a single seat. Caller holds _vstGate.</summary>
    public async Task<(IVstSandboxHost Host, IReadOnlyDictionary<string, string> States)?> RebuildSandboxLockedAsync(VstSandboxSeat seat)
    {
        await seat.ShutdownAsync(disarmBridge: true).ConfigureAwait(false);
        var engine = Engine();
        if (engine == null) return null;
        VstSandboxChainState replay;
        lock (_sandboxGate) replay = seat.Desired.Clone();
        if (replay.IsEmpty) return null;

        seat.IsReplaying = true;
        try
        {
            var host = await seat.EnsureAsync(engine).ConfigureAwait(false);
            if (replay.Chain.Count > 0) await ApplySandboxSeatChainCoreAsync(seat, replay.Chain).ConfigureAwait(false);
            if (seat.Player == 0 && !string.IsNullOrEmpty(replay.InstrumentPath))
            {
                await LoadInstrumentLocked(replay.InstrumentPath).ConfigureAwait(false);
                try { ReportInstrumentLoaded(); } catch { /* ignored */ }
            }
            return (host, replay.PluginStates);
        }
        finally
        {
            seat.IsReplaying = false;
            await seat.StopIfEmptyAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Synchronous, bounded teardown of every seat before the engine is destroyed.</summary>
    public void Dispose() => VstSandboxShutdown.Dispose(Seats, StopWait);
}
