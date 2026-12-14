using JuceSharp;
using JuceSharp.AudioIo;

namespace DotCharter.Tone.Audio.Engine;

/// <summary>
///     The stem mixer: the loaded stem set, the user's per-stem gain/mute/solo, the
///     "original mix muted" flag, the clear generation, the stem load gate and the
///     snapshot/restore an engine rebuild carries across.
///     <see cref="JuceAudioPlaybackService" /> owns one and hands it the engine through
///     a getter, its playback <c>_gate</c> (every stem field is read and written under
///     it, exactly as before the move), the master source and transport flag it syncs a
///     fresh set to, and <c>ApplyGain</c>, which sets the master's own volume from
///     <see cref="SilencesMasterLocked" /> and then calls <see cref="ApplyGainsLocked" />.
/// </summary>
internal sealed class StemPlayer
{
    private sealed class StemEntry
    {
        // ReSharper disable UnusedAutoPropertyAccessor.Local -- used in object initializers + diagnostics.
        public required string Name { get; init; }
        public required string Path { get; init; }
        public double OffsetMs { get; init; }
        // ReSharper restore UnusedAutoPropertyAccessor.Local
        public JuceAudioSource? Source;
        public double UserVolume = 1.0;
        public bool UserMuted;
        public bool UserSoloed;
    }

    /// <summary>
    /// The mixer state an engine rebuild has to carry across: which stems were
    /// loaded, from where, and the user's per-stem gain/mute/solo plus whether
    /// they had un-muted the original mix.
    /// </summary>
    internal sealed record MixerSnapshot(
        IReadOnlyList<(string Name, string Path, double Volume, bool Muted, bool Soloed, double OffsetMs)> Stems,
        bool MasterMixMuted);

    /// <summary>The playback stretch settings a freshly published set joins: pan, pitch and tempo, already clamped.</summary>
    internal readonly record struct GroupSettings(float Pan, float PitchSemitones, float Tempo);

    // --- Stem mixer ------------------------------------------------------
    private readonly Dictionary<string, StemEntry> _stems = new(StringComparer.OrdinalIgnoreCase);

    private readonly object _gate;
    private readonly object _mediaOperationGate;
    private readonly IAppLogger? _logger;
    private readonly Func<JuceAudioEngine?> _engine;
    private readonly Action _ensureEngine;
    private readonly Func<JuceAudioSource?> _master;
    private readonly Func<bool> _isPlaying;
    private readonly Func<GroupSettings> _groupSettings;
    private readonly Action _applyGainLocked;
    private readonly Action _clearedLocked;

    private bool _masterMixMuted;

    // Explicit ClearStems calls: a rebuild restores no stems once it moved past its snapshot's.
    private long _stemClearGeneration;

    internal StemPlayer(object gate, object mediaOperationGate, IAppLogger? logger, Func<JuceAudioEngine?> engine,
        Action ensureEngine, Func<JuceAudioSource?> master, Func<bool> isPlaying, Func<GroupSettings> groupSettings,
        Action applyGainLocked, Action clearedLocked)
    {
        _gate = gate;
        _mediaOperationGate = mediaOperationGate;
        _logger = logger;
        _engine = engine;
        _ensureEngine = ensureEngine;
        _master = master;
        _isPlaying = isPlaying;
        _groupSettings = groupSettings;
        _applyGainLocked = applyGainLocked;
        _clearedLocked = clearedLocked;
    }

    // The same for a STEM set (LoadStemsCore), kept apart from _mediaLoadGate so a
    // project's stems open WHILE its song decodes instead of after it: the two
    // publish into different fields under _gate, and sharing one gate made every
    // project open wait out the master decode first (450-820 ms of a 1-1.9 s
    // time-to-playable). ReplaceEngine takes both, media first.
    internal object LoadGate { get; } = new();

    // Test observer: a stem set opened, not yet published.
    internal Action? OpenedHook { get; set; }

    internal static MixerSnapshot MergeSnapshots(MixerSnapshot retained, MixerSnapshot current)
    {
        var stems = retained.Stems.ToDictionary(s => s.Name, StringComparer.OrdinalIgnoreCase);
        foreach (var stem in current.Stems) stems[stem.Name] = stem;
        return new MixerSnapshot(stems.Values.ToArray(), current.MasterMixMuted);
    }

    /// <summary>Call under <c>_gate</c>. Null when no stems are loaded.</summary>
    internal MixerSnapshot? SnapshotLocked()
    {
        if (_stems.Count == 0) return null;
        var entries = new List<(string, string, double, bool, bool, double)>(_stems.Count);
        foreach (var s in _stems.Values)
            entries.Add((s.Name, s.Path, s.UserVolume, s.UserMuted, s.UserSoloed, s.OffsetMs));
        return new MixerSnapshot(entries, _masterMixMuted);
    }

    /// <summary>
    /// Re-issues a snapshot taken before an engine teardown.
    /// <para>
    /// `ReplaceEngineGated` rehydrates the song, the instrument VSTi, the guitar
    /// chain and the mirror device — the stem set was the one thing it dropped,
    /// while the device watchdog's own class comment claimed stems were among
    /// the things "restored by the existing ReplaceEngine rehydration logic".
    /// So after any device change, buffer-size change or watchdog recovery a
    /// user mixing stems silently lost them and was handed the original mix back
    /// (the master un-mutes on clear, which is correct on its own but is exactly
    /// what made the loss quiet rather than obvious).
    /// </para>
    /// <para>
    /// Only runs with a live engine: a FAILED rebuild leaves <c>_engine</c> null,
    /// and <c>LoadStemsCore</c> would then call <c>EnsureEngine</c> → a nested
    /// <c>ReplaceEngineCore</c>, which would block on the non-reentrant
    /// <c>_vstGate</c> our caller is still holding.
    /// </para>
    /// </summary>
    internal void RestoreAfterEngineRebuild(MixerSnapshot? snapshot, long? clearGeneration = null)
    {
        if (snapshot == null || snapshot.Stems.Count == 0 || IsClearNewer(clearGeneration)) return;
        if (_engine() == null)
        {
            _logger?.Warning(AppLogCategory.Audio,
                $"Engine rebuild failed; {snapshot.Stems.Count} stem(s) could not be restored.");
            return;
        }

        var requests = new List<StemLoadRequest>(snapshot.Stems.Count);
        foreach (var (name, path, _, _, _, offsetMs) in snapshot.Stems)
            requests.Add(new StemLoadRequest(name, path, offsetMs));

        LoadStemsCore(requests, clearGeneration);

        lock (_gate)
        {
            // A clear during the reload wins: no master mute without the stems.
            if (IsClearNewerLocked(clearGeneration)) return;
            foreach (var (name, _, volume, muted, soloed, _) in snapshot.Stems)
            {
                if (!_stems.TryGetValue(name, out var entry)) continue;
                entry.UserVolume = volume;
                entry.UserMuted = muted;
                entry.UserSoloed = soloed;
            }
            // LoadStemsCore re-derives this as "stems present ⇒ mute the master";
            // the user may have turned the original mix back on.
            _masterMixMuted = snapshot.MasterMixMuted;
            _applyGainLocked();
        }
        _logger?.Info(AppLogCategory.Audio,
            $"Restored {requests.Count} stem(s) after the engine rebuild.");
    }

    /// <summary>
    /// Un-groups and disposes a detached stem set. Safe to call UNLOCKED, and
    /// <see cref="LoadStemsCore" /> does: the entries are already out of
    /// <c>_stems</c>, so nothing managed can reach them, exactly as
    /// <c>SwapMasterSource</c> argues for the master source.
    /// </summary>
    private static void DisposeStemEntries(IEnumerable<StemEntry> entries)
    {
        foreach (var s in entries)
        {
            // Un-group BEFORE disposing so the engine's stem-group sub-mixer
            // releases its raw pointer to the source's panner. Disposing
            // while still grouped left a dangling AudioSource* in the
            // sub-mixer that the audio thread then dereferenced — instant
            // 0xC0000005 access violation.
            try { s.Source?.StemGrouped = false; } catch { /* ignored */ }
            try { s.Source?.Dispose(); } catch { /* ignored */ }
            s.Source = null;
        }
    }

    /// <summary>Call under <c>_gate</c>: the clear generation a rebuild snapshot is taken at.</summary>
    internal long ClearGenerationLocked => _stemClearGeneration;

    private bool IsClearNewer(long? clearGeneration)
    {
        lock (_gate) return IsClearNewerLocked(clearGeneration);
    }

    internal bool IsClearNewerLocked(long? clearGeneration) =>
        clearGeneration is { } generation && generation != _stemClearGeneration;

    /// <summary>Call under <c>_gate</c>.</summary>
    internal bool ContainsLocked(string name) => _stems.ContainsKey(name);

    /// <summary>Call under <c>_gate</c>.</summary>
    internal bool HasStemsLocked => _stems.Count > 0;

    /// <summary>Call under <c>_gate</c>: the original mix is silenced by the user's toggle or by any solo.</summary>
    internal bool SilencesMasterLocked => _masterMixMuted || AnySoloLocked();

    internal void ClearLocked()
    {
        DisposeStemEntries(_stems.Values);
        _stems.Clear();

        // The master mix is only muted BECAUSE stems are playing in its place (see
        // LoadStemsAsync: `_masterMixMuted = _stems.Count > 0`). With the stems gone
        // there is nothing left to mute it for, and leaving it set silences the
        // original track.
        //
        // This bit lives here rather than in the public ClearStems() because
        // FreeAudioLocked() — the ENGINE TEARDOWN path — calls straight into this
        // method. Changing audio device while stems were loaded therefore destroyed the
        // stems, kept the master muted, and brought the song back completely silent.
        _masterMixMuted = false;
    }

    // _stems is mutated under _gate by LoadStemsAsync/ClearStems on a worker
    // thread, so the transport methods must never enumerate it directly:
    // a Dictionary mutated mid-enumeration throws, or worse, reads a torn entry.
    // We copy the sources under the lock and the caller iterates the copy OUTSIDE it — never
    // holding _gate across a native call, and never raising PositionChanged with
    // the lock held (a subscriber re-entering the service would deadlock).
    // A stem disposed between the snapshot and the call surfaces as
    // ObjectDisposedException from NativeHandleOwner, which the callers catch.
    internal JuceAudioSource[] SnapshotSources()
    {
        lock (_gate)
        {
            if (_stems.Count == 0) return [];
            var sources = new List<JuceAudioSource>(_stems.Count);
            foreach (var s in _stems.Values) if (s.Source is { } src) sources.Add(src);
            return sources.ToArray();
        }
    }

    /// <summary>Stops every stem's transport (the dispose path, before the plug-ins go).</summary>
    internal void StopAll()
    {
        lock (_gate)
        {
            foreach (var s in _stems.Values) { try { s.Source?.Stop(); } catch { /* ignored */ } }
        }
    }

    internal void SetPan(float pan)
    {
        lock (_gate)
        {
            foreach (var s in _stems.Values) { try { s.Source?.Pan = pan; } catch { /* ignored */ } }
        }
    }

    internal void SetGroupPitch(float semitones)
    {
        lock (_gate)
        {
            // Stems share a single Rubber Band stretcher on the engine
            // so tempo/pitch are applied to their SUM (phase-coherent).
            if (_stems.Count > 0 && _engine() is { } engine)
            {
                try { engine.StemGroupPitchSemitones = semitones; } catch { /* ignored */ }
            }
        }
    }

    internal void SetGroupTempo(float tempo)
    {
        lock (_gate)
        {
            if (_stems.Count > 0 && _engine() is { } engine)
            {
                try { engine.StemGroupTempo = tempo; } catch { /* ignored */ }
            }
        }
    }

    private bool AnySoloLocked()
    {
        foreach (var s in _stems.Values) if (s.UserSoloed) return true;
        return false;
    }

    /// <summary>Call under <c>_gate</c>: every stem's gain from its own fader, mute and solo, times the song master.</summary>
    internal void ApplyGainsLocked(double songVolume)
    {
        if (_stems.Count == 0) return;
        var anySolo = AnySoloLocked();
        // Stems must also respond to the song-master slider. Applying _songVolume to
        // _source alone would leave the master fader without effect when stems are active and the
        // master mix is auto-muted.
        var master = (float)Math.Clamp(songVolume, 0.0, 4.0);
        foreach (var s in _stems.Values)
        {
            var src = s.Source;
            if (src == null) continue;
            var silenced = s.UserMuted || (anySolo && !s.UserSoloed);
            var g = silenced ? 0f : (float)Math.Clamp(s.UserVolume, 0.0, 4.0) * master;
            try { src.Volume = g; } catch { /* ignored */ }
        }
    }

    // ----- Multi-track stem mixer ---------------------------------------
    internal bool HasStems
    {
        get { lock (_gate) return _stems.Count > 0; }
    }

    internal IReadOnlyList<string> LoadedStemNames
    {
        get { lock (_gate) return _stems.Keys.ToArray(); }
    }

    /// <summary>
    /// Loads the stem set. Genuinely asynchronous: the body below can create an
    /// engine (an ASIO/WASAPI device open, with a 250 ms sleep between retries)
    /// and takes _gate, which ReplaceEngineGated holds across a full engine
    /// teardown + rebuild. It has an await and a Task.Run: without them
    /// awaiting it from StemMixerViewModel.Rebuild — on the UI thread — would freeze
    /// the window for the length of an engine rebuild, and the freeze would be
    /// invisible because that rebuild runs as a DISCARDED task whose inner
    /// RebuildOnceAsync catches and degrades to "no stems". (It is neither an async void
    /// nor a silent swallow — the inner handler logs at Error.)
    /// </summary>
    internal Task LoadAsync(IReadOnlyList<StemLoadRequest> stems)
    {
        lock (_gate)
        {
            var clearGeneration = _stemClearGeneration;
            return Task.Run(() => LoadStemsCore(stems, clearGeneration));
        }
    }

    /// <summary>
    /// Opens a stem set and publishes it as the mixer's sources.
    /// <para>
    /// <b>The 4–6 native decodes happen OUTSIDE <c>_gate</c>.</b> They are the
    /// single longest thing this service could do under the lock — seconds of
    /// JUCE format reading, per stem — while <c>SnapshotSources()</c> (and hence
    /// every one of Play/Pause/Stop/SeekTo) plus <c>HasStems</c>,
    /// <c>LoadedStemNames</c> and the volume setters block on the same gate from
    /// the UI thread. Pressing Space while a song's stems loaded would freeze the window
    /// for the whole set. Phase split, as in <c>SwapMasterSource</c>: read the
    /// engine + mix state under the lock, open unlocked, publish under the lock.
    /// </para>
    /// <para>
    /// <b>The OUTGOING stem set is released BEFORE the decode, never after it.</b>
    /// Since JuceSharp <c>3db99e7</c> every source that fits the engine's preload budget
    /// decodes into RAM whole, so a stem costs its full float32 length — a 5-minute
    /// stereo stem is ~106 MB. Opening the incoming set while the outgoing one was still
    /// held therefore made a project switch peak at DOUBLE the resting audio memory
    /// (measured headless, 7 sources of 60.6 MB each: 965.7 MB peak against 492.7 MB when
    /// the old set goes first), and that peak is most of the working set the owner sees
    /// during a switch. Worse than the peak: <c>AudioEngine::reservePreloadBytes</c> is an
    /// engine-WIDE budget, so holding both sets can push the INCOMING stems over it — they
    /// then fall back to <c>BufferingAudioSource</c> and stay there for the life of the
    /// source, silently reinstating the audio-thread decode-lock stall the preload path
    /// exists to remove. Reproduced headless: with two 34-source sets one incoming source
    /// was forced to stream; disposing first, none were. <c>SwapMasterSource</c> already
    /// releases the previous MASTER source in this order — this is the same order for the
    /// stems. Pinned by <c>Services/Audio/StemSwapReleaseOrderTests</c>.
    /// </para>
    /// <para>
    /// <b>The opens go through <see cref="StemSetOpener" />, never a loop of
    /// <c>OpenFile</c> calls.</b> One after another, six 64 MB stems kept the
    /// mixer silent for 3.6 s after the project opened; the opener reads the files in
    /// order and overlaps the decodes. Pinned by
    /// <c>Services/Audio/StemSetOpenerTests</c>.
    /// </para>
    /// </summary>
    private void LoadStemsCore(IReadOnlyList<StemLoadRequest> stems, long? clearGeneration = null)
    {
        if (stems.Count == 0) { Clear(); return; }

        var total = System.Diagnostics.Stopwatch.StartNew();
        _ensureEngine();
        // Flip Rubber Band to the lighter R2 (Faster) engine BEFORE the
        // stem sources are opened so the freshly constructed stretchers
        // pick up the new quality on their first prepareToPlay. Five
        // concurrent R3 (Finer) stretchers (master + 4 stems) was
        // overwhelming the audio thread on typical user CPUs and produced
        // heavy artifacting whenever the user changed tempo or pitch.
        try { _engine()?.SetStretchQuality(faster: true); } catch { /* ignored */ }

        var engineReadyAt = total.Elapsed;
        TimeSpan gateHeldAt, releasedAt, openedAt;
        StemSetOpener.Outcome<JuceAudioSource>[] outcomes;
        StemLoadRequest[] candidates;
        // The STEM gate, not _mediaLoadGate: the set opens while the song decodes.
        lock (LoadGate)
        {
            gateHeldAt = total.Elapsed;
            JuceAudioEngine? engine;
            StemEntry[] outgoing = [];
            lock (_gate)
            {
                engine = _engine();

                // Detach the OUTGOING stem set here — it is disposed below, BEFORE the
                // decode, not after it. See the phase-order remarks on the method.
                if (engine != null && _stems.Count > 0)
                {
                    outgoing = _stems.Values.ToArray();
                    _stems.Clear();
                    // Same reasoning as ClearStemsLocked's: the master is only muted
                    // BECAUSE stems play in its place, and there are none for the length
                    // of the decode. LoadStemsCore re-mutes it when the new set publishes.
                    _masterMixMuted = false;
                    _applyGainLocked();
                }
            }
            if (engine == null)
            {
                _logger?.Warning(AppLogCategory.Audio, "No audio engine to load stems into.");
                return;
            }

            // Unlocked, and BEFORE the opens below — see the method remarks.
            DisposeStemEntries(outgoing);
            releasedAt = total.Elapsed;

            candidates = stems.Where(IsOpenable).ToArray();

            // Unlocked: the expensive part. NOT a loop of OpenFile calls — the reads
            // run one after another and the native decodes overlap them; see
            // StemSetOpener for why it is neither sequential nor plain-parallel.
            outcomes = StemSetOpener.OpenAll(
                candidates,
                request => StemSetOpener.PrefetchIntoFileCache(request.Path),
                request => StemPlaybackOffset.Open(request, path => engine.OpenFile(path),
                    JuceAudioDecoder.Decode, bytes => engine.OpenMemory(bytes, "wav")),
                StemSetOpener.DefaultMaxOpensInFlight);
            openedAt = total.Elapsed;
            OpenedHook?.Invoke();

            // Request order, whatever order the opens finished in: it is the mixer's
            // channel order.
            var opened = new List<StemEntry>(candidates.Length);
            for (var i = 0; i < candidates.Length; i++)
            {
                var req = candidates[i];
                if (outcomes[i].Source is { } src)
                    opened.Add(new StemEntry { Name = req.Name, Path = req.Path, OffsetMs = req.OffsetMs, Source = src });
                else
                    _logger?.Error(AppLogCategory.Audio, $"Failed to open stem '{req.Name}' from '{req.Path}'.", outcomes[i].Error);
            }

            // The operation gate too: the master's Activate (MediaSourceSwap.Run) runs
            // under it, not _gate, and also pauses, seeks and plays every source. Now that
            // no load gate separates the two, without it a set published
            // mid-activate starts at the position the master just left.
            lock (_mediaOperationGate)
                lock (_gate)
                    if (!PublishLocked(engine, opened, clearGeneration)) return;
        }
        _logger?.Info(AppLogCategory.Audio | AppLogCategory.Performance,
            DescribeStemLoad(candidates, outcomes, engineReadyAt, gateHeldAt, releasedAt, openedAt, total.Elapsed));
        _logger?.Info(AppLogCategory.Audio,
            $"Stem mixer loaded {stems.Count} stem(s): [{string.Join(", ", stems.Select(s => s.Name))}].");
    }

    /// <summary>Call under the operation gate and <c>_gate</c>: publishes an opened set into the mixer, or discards
    /// it when the engine was replaced or the stems were cleared meanwhile (false).</summary>
    private bool PublishLocked(JuceAudioEngine engine, List<StemEntry> opened, long? clearGeneration)
    {
        if (!ReferenceEquals(_engine(), engine))
        {
            // A device change destroyed the engine we opened against.
            // These sources belong to it; publishing them would hand the
            // mixer pointers into freed native memory. The OUTGOING set is
            // already gone (released above, before the decode) and could not
            // have been kept anyway: it belonged to the destroyed engine.
            // ReplaceEngineGated's RestoreStemsAfterEngineRebuild is what
            // brings the user's stems back on the new engine.
            _logger?.Warning(AppLogCategory.Audio,
                "Engine was replaced while opening stems; discarding the stale stem sources.");
            foreach (var e in opened)
            {
                try { e.Source?.Dispose(); } catch { /* ignored */ }
            }
            return false;
        }

        if (IsClearNewerLocked(clearGeneration))
        {
            _logger?.Info(AppLogCategory.Audio, "Stems cleared while opening; discarding the stale set.");
            DisposeStemEntries(opened);
            return false;
        }

        // Normally a no-op — the outgoing set was released before the decode.
        // Kept because _stems is only guaranteed empty on the path THIS call
        // took: FreeAudioLocked / ClearStems can run against a different
        // engine while we are unlocked, and publishing over a non-empty
        // dictionary would drop those sources without un-grouping them.
        ClearLocked();

        // Read at PUBLICATION, not before the decode: the setters skip
        // the stem group while _stems is empty, so a speed, pitch or pan change
        // made during the decode would otherwise be overwritten with the old
        // value. They write the field before taking _gate, so a change racing
        // this block is either read here or applied by its setter afterwards.
        var group = _groupSettings();
        var panV = group.Pan;
        var pitchV = group.PitchSemitones;
        var tempoV = group.Tempo;

        foreach (var entry in opened)
        {
            // Route the stem into the engine's shared stem-group bus
            // BEFORE setting per-stem tempo/pitch — once grouped, the
            // per-source stretcher is bypassed and tempo/pitch flow
            // through the shared group stretcher (set below). Both are
            // cheap setters, unlike the decode above.
            try { entry.Source!.StemGrouped = true; } catch { /* ignored */ }
            try { entry.Source!.Pan = panV; } catch { /* ignored */ }
            _stems[entry.Name] = entry;
        }

        // Apply the current tempo / pitch to the shared stem-group
        // stretcher so all freshly-loaded stems are in step with the
        // master playback right away (the stems just joined the bus;
        // the bus was lazily created on the first StemGrouped=true).
        if (_stems.Count > 0)
        {
            try { engine.StemGroupTempo = tempoV; } catch { /* ignored */ }
            try { engine.StemGroupPitchSemitones = pitchV; } catch { /* ignored */ }
        }

        // Auto-mute the original mix when stems are present, the stems are
        // now the user's mix. They can toggle the master back on from the UI.
        _masterMixMuted = _stems.Count > 0;
        _applyGainLocked();

        SyncToMasterLocked();
        return true;
    }

    /// <summary>Call under <c>_gate</c>: lines every stem up with the master's position.</summary>
    private void SyncToMasterLocked()
    {
        // Snap every newly-loaded stem to the current master position
        // so that when the user starts (or is already) playing, they
        // are in sample-accurate sync. Stems left at frame 0
        // until Play() is invoked would hard de-sync if
        // the transport is paused at e.g. 1:20 or playing mid-song
        // (the master keeps advancing during the per-stem Seek+Play
        // loop), and only Stop + Play would recover.
        var master = _master();
        var syncPos = master?.Position ?? TimeSpan.Zero;
        foreach (var s in _stems.Values)
        {
            try { s.Source?.Seek(syncPos); } catch { /* ignored */ }
        }

        // If transport is already playing, briefly pause the master so
        // all sources resume from the same frame, then resume them
        // together. Without this, the master keeps streaming during
        // the per-stem Play() loop and the last stem starts measurably
        // behind the first.
        if (_isPlaying() && master != null)
        {
            try { master.Pause(); } catch { /* ignored */ }
            var pos = master.Position;
            try { master.Seek(pos); } catch { /* ignored */ }
            foreach (var s in _stems.Values)
            {
                try { s.Source?.Seek(pos); } catch { /* ignored */ }
            }
            try { master.Play(); } catch { /* ignored */ }
            foreach (var s in _stems.Values)
            {
                try { s.Source?.Play(); } catch { /* ignored */ }
            }
        }
    }

    private bool IsOpenable(StemLoadRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.Name) || string.IsNullOrWhiteSpace(req.Path)) return false;
        if (File.Exists(req.Path)) return true;
        _logger?.Warning(AppLogCategory.Audio, $"Stem missing on disk: '{req.Path}'.");
        return false;
    }

    /// <summary>
    ///     The per-step timing line: how long the engine and the stem
    ///     gate kept the load waiting, then each stem's read and native open, then the
    ///     publish. A slow READ is a cold or slow disk; a slow OPEN is decode + resample.
    /// </summary>
    private static string DescribeStemLoad(StemLoadRequest[] stems, StemSetOpener.Outcome<JuceAudioSource>[] outcomes,
        TimeSpan engineReadyAt, TimeSpan gateHeldAt, TimeSpan releasedAt, TimeSpan openedAt, TimeSpan doneAt)
    {
        var perStem = stems.Select((s, i) =>
            $"{s.Name} read {outcomes[i].BytesRead / (1024.0 * 1024.0):0.#} MB in {outcomes[i].ReadTime.TotalMilliseconds:0} ms"
            + $" + open {outcomes[i].OpenTime.TotalMilliseconds:0} ms");
        return $"Stem load: engine ready at {engineReadyAt.TotalMilliseconds:0} ms, stem gate at {gateHeldAt.TotalMilliseconds:0} ms, "
               + $"outgoing set released at {releasedAt.TotalMilliseconds:0} ms, "
               + $"{stems.Length} stem(s) read + opened in {(openedAt - releasedAt).TotalMilliseconds:0} ms "
               + $"({StemSetOpener.DefaultMaxOpensInFlight} open(s) in flight) [{string.Join("; ", perStem)}], "
               + $"published at {doneAt.TotalMilliseconds:0} ms.";
    }

    public void Clear()
    {
        lock (_gate)
        {
            _stemClearGeneration++;
            _clearedLocked();
            if (_stems.Count == 0 && !_masterMixMuted) return;
            ClearLocked(); // also un-mutes the master — see its remarks
            _applyGainLocked();
        }
        // Stems are gone � restore the higher-quality R3 (Finer) engine
        // so future single-source playback regains full fidelity.
        try { _engine()?.SetStretchQuality(faster: false); } catch { /* ignored */ }
    }

    public void SetVolume(string name, double linearGain, double songVolume)
    {
        lock (_gate)
        {
            if (_stems.TryGetValue(name, out var s))
            {
                s.UserVolume = Math.Clamp(linearGain, 0.0, 4.0);
                ApplyGainsLocked(songVolume);
            }
        }
    }

    public void SetMute(string name, bool muted, double songVolume)
    {
        lock (_gate)
        {
            if (_stems.TryGetValue(name, out var s))
            {
                s.UserMuted = muted;
                ApplyGainsLocked(songVolume);
            }
        }
    }

    public void SetSolo(string name, bool soloed)
    {
        lock (_gate)
        {
            if (_stems.TryGetValue(name, out var s))
            {
                s.UserSoloed = soloed;
                // ApplyGain (not ApplyGainsLocked) so that the master mix
                // is also re-evaluated against the new solo state.
                _applyGainLocked();
            }
        }
    }

    public void SetMasterMixMuted(bool muted)
    {
        lock (_gate)
        {
            _masterMixMuted = muted;
            _applyGainLocked();
        }
    }

    /// <summary>Test seam: puts a stem entry with no source in the set, as a decode that published nothing playable.</summary>
    internal void AddUnopenedForTesting(string name, string path, double offsetMs)
    {
        lock (_gate) _stems[name] = new StemEntry { Name = name, Path = path, OffsetMs = offsetMs };
    }
}
