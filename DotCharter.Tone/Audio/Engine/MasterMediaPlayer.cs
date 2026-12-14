using JuceSharp;
using Ownership = DotCharter.Tone.Audio.Engine.MediaSourceOwnership;

namespace DotCharter.Tone.Audio.Engine;

/// <summary>
///     The song (master) source: which file is open, who owns it, and the loads, restores, frees and swaps that
///     change it. It owns the source, its display path, the load generations, the ownership state, the
///     media gates and the rebuild recovery, and it re-opens the song after an engine rebuild.
///     <para>
///         Lock order: <see cref="LoadGate" />, then the stem load gate, then <see cref="OperationGate" />, then the
///         host's playback gate. Native opens run with only <see cref="LoadGate" /> held.
///     </para>
///     It never sees the playback service. The transport and the mix reach it through the callbacks it is built
///     with: <c>resetPlayheadLocked</c> and <c>stoppedLocked</c> (playhead and play flag), <c>applyMixLocked</c>
///     (gain, pan, pitch and tempo on a new source) and <c>activate</c> (resume after a swap).
/// </summary>
internal sealed class MasterMediaPlayer
{
    private readonly AudioEngineHost _host;
    private readonly object _gate;
    private readonly IAppLogger? _logger;
    private readonly Func<bool> _isDisposing;
    private readonly Action _ensureEngine;
    // The stem player is built after this one (it takes these gates), so it is reached through a getter.
    private readonly Func<StemPlayer> _stems;
    private readonly Action _resetPlayheadLocked;
    private readonly Action<JuceAudioSource> _applyMixLocked;
    private readonly Action<JuceAudioSource, bool> _activate;
    private readonly Action _stoppedLocked;

    private JuceAudioSource? _source;
    private string? _loadedPath;
    private long _mediaLoadGeneration;
    // Explicit loads and frees, not takes: a rebuild's stems belong to the song under a take.
    private long _mediaLineage;
    private MediaLoadRequest _requestedMediaLoad = new(null, 0);
    private MediaLoadRequest _loadedMediaLoad = new(null, 0);
    private Ownership.State _mediaOwnership = new(new(null, 0), new(null, 0));

    internal MasterMediaPlayer(AudioEngineHost host, IAppLogger? logger, Func<bool> isDisposing, Action ensureEngine,
        Func<StemPlayer> stems, Action resetPlayheadLocked, Action<JuceAudioSource> applyMixLocked,
        Action<JuceAudioSource, bool> activate, Action stoppedLocked)
    {
        _host = host;
        _gate = host.Gate;
        _logger = logger;
        _isDisposing = isDisposing;
        _ensureEngine = ensureEngine;
        _stems = stems;
        _resetPlayheadLocked = resetPlayheadLocked;
        _applyMixLocked = applyMixLocked;
        _activate = activate;
        _stoppedLocked = stoppedLocked;
    }

    // Serializes the MASTER media-OPEN work that deliberately runs OUTSIDE the playback gate
    // (SwapMasterSource, the rebuild's song re-open). Only background load paths
    // take it, so it never blocks a UI-thread member the way the playback gate does — its
    // whole job is to stop two loads interleaving their publish steps now that
    // the slow native part between them is unlocked.
    public object LoadGate { get; } = new();

    // Publication and teardown take this outer lock too; native waits never retain the playback gate.
    public object OperationGate { get; } = new();

    /// <summary>The open song source, or null. Read lock-free by the transport and the position tick.</summary>
    public JuceAudioSource? Source => _source;

    /// <summary>The rebuild's media recovery: a song or stem set a failed rebuild still owes.</summary>
    internal MediaRebuildRecovery<StemPlayer.MixerSnapshot> RebuildRecovery { get; } = new(StemPlayer.MergeSnapshots);

    internal MediaLoadRequest RequestedLoad => Volatile.Read(ref _requestedMediaLoad);

    internal MediaLoadRequest LoadedLoad => _loadedMediaLoad;

    internal Ownership.State OwnershipState => _mediaOwnership;

    /// <summary>The open master's display path, empty after native-source teardown.</summary>
    public string CurrentPath { get { lock (_gate) return _loadedPath ?? ""; } }

    public long CurrentGeneration { get { lock (_gate) return _loadedMediaLoad.Generation; } }

    public bool HasPendingRebuild { get { lock (_gate) return RebuildRecovery.HasPending; } }

    /// <summary>Forgets the stems a pending rebuild recovery would restore (the stem player's clear).</summary>
    public void ClearRebuildStems() => RebuildRecovery.ClearStems();

    internal Ownership.Action DecideMedia(Ownership.Event @event, MediaLoadRequest request, MediaLoadRequest? previous = null)
    {
        var decision = Ownership.Decide(_mediaOwnership, @event, request, previous, _loadedPath);
        Volatile.Write(ref _requestedMediaLoad, decision.Next.Requested);
        _loadedMediaLoad = decision.Next.Loaded;
        _mediaOwnership = decision.Next;
        RebuildRecovery.Observe(decision.Next.Requested);
        return decision.Action;
    }

    /// <summary>Test seam: <paramref name="request" /> as the loaded and requested song, with no native source.</summary>
    internal void SeedLoadedForTesting(MediaLoadRequest request)
    {
        lock (_gate)
        {
            _mediaLoadGeneration = request.Generation;
            _requestedMediaLoad = request;
            _loadedMediaLoad = request;
            _mediaOwnership = new Ownership.State(request, request);
            _loadedPath = request.Identity;
        }
    }

    internal MediaLoadRequest RequestMediaLoad(string? identity) => RequestMediaLoad(identity, false, out _);

    internal MediaLoadRequest RequestMediaLoad(string? identity, bool temporary, out MediaLoadRequest previous)
    {
        if (identity is not null && (Path.IsPathFullyQualified(identity) || File.Exists(identity))) identity = Path.GetFullPath(identity);
        lock (OperationGate)
            lock (_gate)
            {
                previous = _requestedMediaLoad;
                var request = new MediaLoadRequest(identity, ++_mediaLoadGeneration);
                if (!temporary) _mediaLineage++;
                DecideMedia(temporary ? Ownership.Event.TakeQueued : Ownership.Event.ExplicitLoadQueued, request);
                return request;
            }
    }

    public bool OwnsMedia(string path, long generation)
    {
        lock (_gate) return OwnsMediaLocked(path, generation);
    }

    private bool OwnsMediaLocked(string path, long generation) => !_isDisposing() && Ownership.Owns(_mediaOwnership, path, generation, _loadedPath);

    // Publication and teardown take this outer lock too; native waits never retain the playback gate.
    public bool RunIfOwned(string path, long generation, Action act)
    {
        lock (OperationGate)
        {
            lock (_gate)
            {
                if (!OwnsMediaLocked(path, generation)) return false;
            }
            act();
            return true;
        }
    }

    public Task LoadTemporaryAsync(string filePath, CancellationToken cancellationToken, out long generation)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var request = RequestMediaLoad(filePath, true, out var previous);
        generation = request.Generation;
        return QueueAudioLoad(filePath, request, cancellationToken, previous);
    }

    /// <summary>
    ///     Hands the song back after a take: stops the transport (<paramref name="stop" />), then releases the master
    ///     or re-opens <paramref name="path" /> and seeks it to <paramref name="position" /> (<paramref name="seekTo" />).
    /// </summary>
    public Task<bool> TryRestoreAsync(string? path, string ownedPath, long generation, double position, Action stop,
        Action<double> seekTo)
    {
        var restore = path is not null && File.Exists(path) ? path : null;
        Task pending;
        MediaLoadRequest request;
        lock (OperationGate)
        {
            Ownership.Action action;
            lock (_gate)
            {
                request = new(restore, ++_mediaLoadGeneration);
                action = _isDisposing() ? Ownership.Action.None : DecideMedia(Ownership.Event.StopHandBack, request, new(ownedPath, generation));
                if (action == Ownership.Action.None) return Task.FromResult(false);
            }
            stop();
            if (action == Ownership.Action.Release)
            {
                JuceAudioSource? previous;
                lock (_gate) previous = DetachMasterLocked();
                try { previous?.Dispose(); } catch { /* ignored */ }
                return Task.FromResult(true);
            }
            pending = QueueAudioLoad(restore!, request, CancellationToken.None, null);
        }
        return FinishRestoreAsync(pending, request, () => seekTo(position));
    }

    private async Task<bool> FinishRestoreAsync(Task pending, MediaLoadRequest request, Action seek)
    {
        await pending.ConfigureAwait(false);
        return RunIfOwned(request.Identity!, request.Generation, seek);
    }

    public Task LoadAsync(string filePath, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return Task.CompletedTask;

        var temporary = cancellationToken.CanBeCanceled;
        var request = RequestMediaLoad(filePath, temporary, out var previousRequest);
        return QueueAudioLoad(filePath, request, cancellationToken, temporary ? previousRequest : null);
    }

    private Task QueueAudioLoad(string filePath, MediaLoadRequest request, CancellationToken cancellationToken, MediaLoadRequest? previousRequest)
        => MediaSourceSwap.Queue(() =>
        {
            _ensureEngine();
            return SwapMasterSource(filePath, request, engine => engine.OpenFile(filePath), cancellationToken, previousRequest);
        }, cancellationToken, _gate, DecideMedia, request, previousRequest, OperationGate);

    public Task LoadFromMemoryAsync(ReadOnlyMemory<byte> bytes, string formatHint, string? displayPath = null)
    {
        if (bytes.IsEmpty) return Task.CompletedTask;
        var label = displayPath ?? $"<memory:{formatHint}:{bytes.Length} bytes>";
        var request = RequestMediaLoad(displayPath ?? $"{label}:{Guid.NewGuid():N}");
        // OpenMemory copies synchronously; callers retain bytes until completion (SongMemoryLoadFootprintTests).
        return Task.Run(() =>
        {
            _ensureEngine();
            SwapMasterSource(label, request, engine => engine.OpenMemory(bytes.Span, formatHint));
        });
    }

    internal bool SwapMasterSource(string label, MediaLoadRequest request, Func<JuceAudioEngine, JuceAudioSource> opener,
        CancellationToken cancellationToken = default, MediaLoadRequest? previousRequest = null)
        => MediaSourceSwap.Run(new MediaSourceSwap.Context
        {
            MediaGate = LoadGate, OperationGate = OperationGate, Gate = _gate, Engine = () => _host.Current,
            Decide = DecideMedia, Source = () => _source,
            MayLoad = () => !_isDisposing(), Open = opener,
            Detach = () =>
            {
                _source = null;
                _loadedPath = null;
                _resetPlayheadLocked();
            },
            Failed = ex =>
            {
                _logger?.Error(AppLogCategory.Audio, $"JUCE failed to open '{label}'.", ex);
                DecideMedia(Ownership.Event.DecodeFail, request, previousRequest);
            },
            Publish = (engine, opened, preservePrevious) =>
            {
                if (preservePrevious) _resetPlayheadLocked();
                _source = opened;
                _loadedPath = label;
                BindSongClock(engine, opened);
                _applyMixLocked(opened);
            },
            Activate = _activate
        }, request, previousRequest, cancellationToken);

    /// <summary>
    ///     Binds <paramref name="song" /> as the engine's song clock — the transport
    ///     the chart source follows. Called wherever the song source is PUBLISHED
    ///     (a load, and the rebuild's re-open), which is what keeps the clock bound
    ///     across both; a disposed source unbinds itself natively.
    /// </summary>
    private void BindSongClock(JuceAudioEngine engine, JuceAudioSource song)
    {
        try { engine.SetSongClockSource(song); }
        catch (Exception ex) when (ex is ObjectDisposedException or JuceAudioException or ArgumentException)
        {
            _logger?.Warning(AppLogCategory.Audio, "Chart synth: binding the song clock failed", ex);
        }
    }

    public void FreeMaster() => FreeMasterFor(RequestMediaLoad(null));

    /// <summary>Releases only while <paramref name="request" /> is still the newest.</summary>
    internal void FreeMasterFor(MediaLoadRequest request)
    {
        JuceAudioSource? previous;
        lock (OperationGate)
            lock (_gate)
            {
                if (!ReferenceEquals(_requestedMediaLoad, request)) return;
                previous = DetachMasterLocked();
                DecideMedia(Ownership.Event.EngineTeardown, _requestedMediaLoad);
                if (!_stems().HasStemsLocked) _stoppedLocked();
            }
        try { previous?.Dispose(); } catch { /* Teardown must not prevent the next master load. */ }
    }

    private JuceAudioSource? DetachMasterLocked()
    {
        var previous = _source;
        _source = null;
        _loadedPath = null;
        _resetPlayheadLocked();
        return previous;
    }

    /// <summary>No clear since the snapshot, and the same song or the song under a handed-back take.</summary>
    private bool KeepsRebuildStems(bool sameSong, long clearGeneration, long lineage)
    {
        lock (_gate) return !_stems().IsClearNewerLocked(clearGeneration) && (sameSong || lineage == _mediaLineage);
    }

    public void Free() => FreeFor(RequestMediaLoad(null));

    /// <summary>Releases only while <paramref name="request" /> is still the newest.</summary>
    internal void FreeFor(MediaLoadRequest request)
    {
        lock (OperationGate)
            lock (_gate)
            {
                if (!ReferenceEquals(_requestedMediaLoad, request)) return;
                FreeLocked();
            }
    }

    /// <summary>Frees the song and the stems. The caller holds <see cref="OperationGate" /> and the playback gate.</summary>
    internal void FreeLocked()
    {
        try { DetachMasterLocked()?.Dispose(); } catch { /* ignored */ }
        DecideMedia(Ownership.Event.EngineTeardown, _requestedMediaLoad);
        _stoppedLocked();
        _stems().ClearLocked();
    }

    /// <summary>What an engine rebuild re-opens: the song, its request and the stem mix, taken before the teardown.</summary>
    internal sealed class RebuildCapture
    {
        public required string? Path { get; init; }
        public required MediaLoadRequest Request { get; init; }
        public required StemPlayer.MixerSnapshot? Stems { get; init; }
        public required MediaRebuildRecovery<StemPlayer.MixerSnapshot>.Snapshot? Recovery { get; init; }
        public required long StemClearGeneration { get; init; }
        public required long Lineage { get; init; }
    }

    /// <summary>
    ///     Snapshots what the rebuild must re-open. <see cref="FreeLocked" /> clears the stem set, so the whole
    ///     mixer state is taken first — otherwise ANY device change, buffer-size change or watchdog recovery would
    ///     silently drop a user's stem mix and dump them back onto the original track. The caller holds the
    ///     playback gate.
    /// </summary>
    internal RebuildCapture CaptureForRebuildLocked()
    {
        var stems = _stems();
        var clearGeneration = stems.ClearGenerationLocked;
        var path = _loadedPath;
        var request = _loadedPath is null ? Volatile.Read(ref _requestedMediaLoad) : _loadedMediaLoad;
        var stemReload = stems.SnapshotLocked();
        var recovery = RebuildRecovery.Capture(path, request, Volatile.Read(ref _requestedMediaLoad), stemReload);
        if (recovery is not null)
        {
            path = recovery.Path;
            request = recovery.Request;
            stemReload = recovery.Stems;
        }
        return new RebuildCapture
        {
            Path = path, Request = request, Stems = stemReload, Recovery = recovery,
            StemClearGeneration = clearGeneration, Lineage = _mediaLineage,
        };
    }

    /// <summary>
    ///     Re-opens the song and its stems on <paramref name="engine" /> after a rebuild. The OpenFile itself runs
    ///     UNLOCKED (1–3 s inside JUCE's format readers on a long file): a device change already froze the UI for
    ///     the whole teardown+rebuild, and this decode must not be tacked onto the end of it while every UI-thread
    ///     transport member waits on the playback gate. Only the publish is locked. The caller is the engine's
    ///     exclusive owner here, so the engine cannot be swapped under it.
    /// </summary>
    internal void ReplayAfterRebuild(RebuildCapture capture, JuceAudioEngine engine)
    {
        var reloadPath = capture.Path;
        var reloadRequest = capture.Request;
        var stems = _stems();
        try
        {
            MediaRebuildReplay.Replay<JuceAudioSource, StemPlayer.MixerSnapshot>(LoadGate, _gate, reloadRequest,
                () => Volatile.Read(ref _requestedMediaLoad), engine, () => _host.Current,
                !string.IsNullOrWhiteSpace(reloadPath) && File.Exists(reloadPath) ? () => engine.OpenFile(reloadPath) : null,
                reopened =>
                {
                    _source = reopened;
                    _loadedPath = reloadPath;
                    DecideMedia(Ownership.Event.Swap, reloadRequest);
                    BindSongClock(engine, reopened);
                    _applyMixLocked(reopened);
                }, () => _source == null && !_isDisposing() &&
                    DecideMedia(Ownership.Event.EngineReplay, reloadRequest) == Ownership.Action.Replay,
                capture.Stems, snapshot => stems.RestoreAfterEngineRebuild(snapshot, capture.StemClearGeneration),
                sameSong => KeepsRebuildStems(sameSong, capture.StemClearGeneration, capture.Lineage), OperationGate);
            lock (_gate)
            {
                if (capture.Recovery is not null)
                {
                    RebuildRecovery.Complete(capture.Recovery,
                        (reloadPath is null || _source is not null)
                        && (capture.Stems is null || stems.IsClearNewerLocked(capture.StemClearGeneration)
                            || capture.Stems.Stems.All(s => stems.ContainsLocked(s.Name))));
                }
            }
        }
        catch (Exception ex)
        {
            _logger?.Error(AppLogCategory.Audio, $"Failed to restore media after engine rebuild ('{reloadPath}').", ex);
        }
    }
}
