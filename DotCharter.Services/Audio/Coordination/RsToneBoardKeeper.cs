using DotCharter.Tone.Audio.Dsp;
using DotCharter.Tone.Audio.Dsp.RsToneConversion;

namespace DotCharter.Services.Audio.Coordination;

/// <summary>
///     The player's own board while a song tone wears the rig, and the tone the rig
///     wears: the one snapshot of the manual chain taken when a driver takes over, the
///     generation-checked background restore when it stops, and the replay of the
///     driving tone onto a REBUILT engine (<see cref="IDspChainService.EngineAttached" />).
///     <para>
///         Every apply goes through <see cref="Apply" /> under ONE gate, which is not
///         redundant with <see cref="DcRigApplier" />'s own single-flight (0.62): it is
///         what ORDERS a tone apply against the restore's check-then-apply. Dropped,
///         an outgoing run's restore can evaluate its generation check while an apply
///         is mid-flight and then land AFTER it, leaving the new run wearing the old
///         run's tone. The applier's lock makes each PLAN atomic; this gate decides
///         which plan happens first.
///     </para>
/// </summary>
internal sealed class RsToneBoardKeeper
{
    private readonly IDspChainService _chain;
    private readonly DcRigApplier _applier;
    private readonly object _applyGate = new();
    private readonly Action _onEngineAttached;

    private bool _holding;
    private IReadOnlyList<DspNode>? _userChainSnapshot;
    /// <summary>The player's scenes beside <see cref="_userChainSnapshot" />: they are
    /// managed state on the chain, the run's tones clear them, and the restore puts
    /// them back with the board.</summary>
    private DotCharter.Tone.Audio.Dsp.Scenes.RigSceneSet? _userScenesSnapshot;
    private DcRigPreset? _lastAppliedPreset;
    private string _activeToneKey = "";

    // ---- run teardown (see Release) ----
    // A stop is signalled on the UI thread, so it must not wait on the apply worker
    // and must not take _applyGate: both block for the length of a native DSP apply.
    // The restore therefore runs on a background finisher, which opens a window in
    // which a NEW driver can take over before the old chain is back. These three
    // fields close it:
    private Task? _restoreTask;
    private int _runGeneration;
    /// <summary>The manual chain a still-pending restore will put back. A take-over
    /// inside that window adopts it instead of re-snapshotting the live chain,
    /// which is still the previous run's TONE rig.</summary>
    private volatile IReadOnlyList<DspNode>? _pendingRestore;
    private volatile DotCharter.Tone.Audio.Dsp.Scenes.RigSceneSet? _pendingRestoreScenes;

    // Set BEFORE a drive's first apply and cleared only once the player's board is
    // back on the chain. Volatile: the tone session's persist timer reads it.
    private volatile bool _boardDisplaced;

    public RsToneBoardKeeper(IDspChainService chain, DcRigApplier applier)
    {
        _chain = chain;
        _applier = applier;
        _onEngineAttached = ReplayOnEngineAttached;
    }

    /// <summary>True from a take-over until the player's board is back on the chain.</summary>
    public bool IsBoardDisplaced => _boardDisplaced;

    /// <summary>The tone key of the last tone apply; empty while nothing drives.</summary>
    public string ActiveToneKey => _activeToneKey;

    /// <summary>How many nodes the held snapshot of the player's board has (for the log).</summary>
    public int SnapshotNodeCount => _userChainSnapshot?.Count ?? 0;

    /// <summary>Completes when the background restore started by the last
    /// <see cref="Release" /> has finished (or immediately if none is in flight).</summary>
    public Task RestoreCompletion => _restoreTask ?? Task.CompletedTask;

    /// <summary>A driver takes the rig: snapshot the player's board (or adopt the one
    /// a still-pending restore holds) and replay the driving tone on every engine
    /// rebuild until <see cref="Release" />.</summary>
    public void TakeOver()
    {
        _lastAppliedPreset = null;

        // From here on the chain is the song's, not the player's: the tone session
        // must not save it. Raised before the first apply.
        _boardDisplaced = true;

        // Take over from any still-pending restore of the PREVIOUS run (quit →
        // immediately re-enter the song): bumping the generation makes that
        // restore drop out, and its snapshot is the manual chain we want — the
        // live chain right now would still be the last run's tone rig.
        Interlocked.Increment(ref _runGeneration);

        // Snapshot the player's manual chain so the stop can restore it verbatim.
        _userScenesSnapshot = _pendingRestore is not null ? _pendingRestoreScenes : _chain.Scenes;
        _userChainSnapshot = _pendingRestore ?? _chain.GetNodes();
        _pendingRestore = null;
        _pendingRestoreScenes = null;
        _holding = true;
        _chain.EngineAttached += _onEngineAttached;
    }

    /// <summary>Applies <paramref name="preset" /> under the apply gate. A non-null
    /// <paramref name="toneKey" /> becomes <see cref="ActiveToneKey" /> in the same
    /// step. Once <paramref name="stopRemembering" /> is cancelled (a glide outliving
    /// its run) the apply is not kept as the tone replayed on a rebuild.</summary>
    public DcRigApplyResult Apply(DcRigPreset preset, string? toneKey, CancellationToken stopRemembering = default)
    {
        lock (_applyGate)
        {
            var result = _applier.Apply(preset);
            if (!stopRemembering.IsCancellationRequested) RememberAppliedPreset(preset, result);
            if (toneKey is not null) _activeToneKey = toneKey;
            return result;
        }
    }

    /// <summary>
    ///     The driver lets the rig go: stop replaying, hand the snapshot to a pending
    ///     restore and return the generation that restore must still own. Returns at
    ///     once; <see cref="RestoreAfter" /> does the slow part.
    /// </summary>
    public (int Generation, IReadOnlyList<DspNode>? Snapshot, DotCharter.Tone.Audio.Dsp.Scenes.RigSceneSet? Scenes) Release()
    {
        _chain.EngineAttached -= _onEngineAttached;
        _holding = false;
        var snapshot = _userChainSnapshot;
        var scenes = _userScenesSnapshot;
        var generation = Interlocked.Increment(ref _runGeneration);
        _userChainSnapshot = null;
        _userScenesSnapshot = null;
        _pendingRestoreScenes = scenes;
        _pendingRestore = snapshot;
        _activeToneKey = "";
        _lastAppliedPreset = null;
        return (generation, snapshot, scenes);
    }

    /// <summary>On a background finisher: wait for the stopped apply worker, then put
    /// the player's board back unless a newer driver took over meanwhile.</summary>
    public void RestoreAfter(
        Task? worker, CancellationTokenSource? workerCts,
        (int Generation, IReadOnlyList<DspNode>? Snapshot, DotCharter.Tone.Audio.Dsp.Scenes.RigSceneSet? Scenes) released,
        bool restoreBoard)
    {
        var (generation, snapshot, scenes) = released;
        _restoreTask = Task.Run(async () =>
        {
            if (worker != null)
            {
                try { await worker.ConfigureAwait(false); }
                catch { /* cancellation / faults are non-fatal */ }
            }

            workerCts?.Dispose();

            if (snapshot is null || !restoreBoard) return;
            var restore = SnapshotToPreset(snapshot, scenes);

            // The gate stays HERE, and only here: it makes the generation check
            // and the restore apply one indivisible step. The applier's own
            // single-flight (0.62) makes each PLAN atomic but says nothing about
            // a check taken just before one.
            lock (_applyGate)
            {
                // Checked INSIDE the gate: a take-over that already happened has
                // bumped the generation, and its pre-roll tone apply contends for
                // this same lock — restoring now would stomp the new run's tone.
                if (Volatile.Read(ref _runGeneration) != generation) return;
                _applier.Apply(restore);
                _pendingRestore = null;
                _pendingRestoreScenes = null;
                // The player's board is on the chain again: theirs to save.
                _boardDisplaced = false;
            }
        });
    }

    private void ReplayOnEngineAttached()
    {
        // Inline on the attach thread, like the player-rig restore. A base-only
        // schedule will never request another tone from a transport tick.
        lock (_applyGate)
        {
            if (!_holding) return;
            var preset = _lastAppliedPreset;
            if (preset is null && _userChainSnapshot is { } snapshot) preset = SnapshotToPreset(snapshot, _userScenesSnapshot);
            if (preset is not null) _applier.Apply(preset);
        }
    }

    private void RememberAppliedPreset(DcRigPreset preset, DcRigApplyResult result)
    {
        // A rejected parameter can still leave an audible rig. Retain what the
        // chain accepted, rather than falling back to the player's board.
        var applied = result.FailedOps == 0 ? preset : DcRigSnapshot.FromChain(_chain);
        if (result.FailedOps == 0 || applied.Modules.Count > 0) _lastAppliedPreset = applied;
    }

    /// <summary>The manual chain as a rig to put back. Goes through the shared
    /// <see cref="DcRigSnapshot" /> because a restore has to carry the node's
    /// STRING params and BRANCH tag too: copying only type /
    /// params / bypass would hand a player whose own board had a NAM capture loaded
    /// a MODELLESS namamp — a silent amp — back at the end of every run
    /// whose tones did not happen to contain one, and a split board back
    /// flattened onto one lane.</summary>
    private static DcRigPreset SnapshotToPreset(IReadOnlyList<DspNode> nodes,
        DotCharter.Tone.Audio.Dsp.Scenes.RigSceneSet? scenes)
    {
        var rig = DcRigSnapshot.FromNodes(nodes);
        return rig with { Scenes = DotCharter.Tone.Audio.Dsp.Scenes.RigScenes.Fold(scenes, rig.Modules) };
    }
}
