using JuceSharp;

namespace DotCharter.Tone.Audio.Engine;

/// <summary>
///     The transport and its playhead: play, pause, stop and seek over the song and its stems, the playback
///     speed, the 4 ms position clock, the interpolated and latency-compensated playhead, and the render-clock click
///     scheduling (which aims at <see cref="RawPlayheadMs" />, never the compensated playhead).
///     <para>
///         It never sees the playback service. It reads the song through <c>master</c> (the media player's source),
///         the stems through the stem player, and it reports through two callbacks: <c>flushMidi</c> (silence the
///         chart MIDI at a pause, stop or seek) and <c>positionChanged</c> (the service's event). The native engine
///         stays the clock: the tick only reads it, at up to 250 Hz, without allocating.
///     </para>
/// </summary>
internal sealed class TransportClock
{
    private const int PositionTimerPeriodMs = 4;

    private readonly AudioEngineHost _host;
    private readonly OutputLatencyCache _latencyCache;
    private readonly Func<JuceAudioSource?> _master;
    private readonly StemPlayer _stems;
    private readonly IAppLogger? _logger;
    private readonly Func<bool> _isDisposing;
    private readonly Action<double?> _flushMidi;
    private readonly Action<double> _positionChanged;

    /// <summary>
    ///     The 4 ms position clock. A <c>System.Threading.Timer</c>, not the
    ///     <c>System.Timers.Timer</c> the watchdog uses: that one constructs an
    ///     <c>ElapsedEventArgs</c> stamped with <c>DateTime.Now</c> (a local-time
    ///     conversion) on every raise, which at 250 Hz was 250 discarded objects
    ///     and 250 time-zone lookups a second for the whole of playback (static
    ///     perf audit). This one passes a state object and
    ///     allocates nothing per tick. Armed by <c>Play</c>, parked by
    ///     <c>Pause</c>/<c>Stop</c> (<see cref="StartPositionTimer" /> /
    ///     <see cref="StopPositionTimer" />).
    /// </summary>
    private readonly Timer _positionTimer;

    // The playhead follows the audio clock, unfiltered: each 250 Hz tick
    // publishes the engine's audible position with the render clock's host time
    // of that block, and CurrentTimeMs reads that ONE immutable sample + elapsed
    // × speed (Engine/PlayheadInterpolator), minus the output latency.
    private readonly PlayheadInterpolator _playhead = new();

    // Cached last-known length + position, used so CurrentTimeMs can keep
    // returning a sensible value during a race with LoadAudioAsync (which
    // disposes the song source on a worker thread while the render thread is still
    // reading the playhead). Without this, the renderer throws
    // ObjectDisposedException and brings the whole app down. The position is
    // stamped with the interpolator's epoch, so a read that straddles a seek
    // cannot put the pre-seek position back.
    private readonly PlayheadFloor _lastKnownPosition = new();

    private double _lastKnownLengthMs;

    // The same playhead BEFORE latency compensation: the song time the engine is
    // currently writing INTO the output buffer, i.e. one output latency ahead of
    // what the user hears. Refreshed by the position tick, and it is what the
    // click scheduler anchors on — see TryScheduleClick.
    private double _rawPlayheadMs;

    private readonly Func<double, double> _latencyCompensator;

    private double _playbackSpeed = 1.0;

    // Monotonic seek evidence for tick-loop consumers (Live Play stall-vs-seek
    // discrimination): bumped on every deliberate transport seek,
    // read lock-free from any thread. A playhead jump with an unchanged
    // generation is a stalled reader, not a seek.
    private long _seekGeneration;

    internal TransportClock(AudioEngineHost host, OutputLatencyCache latencyCache, Func<JuceAudioSource?> master,
        StemPlayer stems, IAppLogger? logger, Func<bool> isDisposing, Action<double?> flushMidi, Action<double> positionChanged)
    {
        _host = host;
        _latencyCache = latencyCache;
        _master = master;
        _stems = stems;
        _logger = logger;
        _isDisposing = isDisposing;
        _flushMidi = flushMidi;
        _positionChanged = positionChanged;
        _latencyCompensator = ApplyLatencyCompensation;
        // 4 ms instead of 10 ms: the timer is now the drift-correction
        // source rather than the primary position clock. Higher cadence
        // keeps the low-pass error window small so the smoothed playhead
        // tracks the audio thread tightly without ever overshooting by a
        // perceptible amount.
        _positionTimer = new Timer(static state => ((TransportClock)state!).PositionTick(), this, Timeout.Infinite,
            Timeout.Infinite);
    }

    public double PlaybackSpeed
    {
        get => _playbackSpeed;
        set
        {
            _playhead.ChangeSpeed(value <= 0.0 ? 1.0 : value, System.Diagnostics.Stopwatch.GetTimestamp());
            _playbackSpeed = value <= 0.0 ? 1.0 : value;
            var v = (float)_playbackSpeed;
            // Already-queued clicks were mapped to render frames using the OLD
            // speed, so their frames do not correspond to their chart times.
            // Drop them; the coordinator re-schedules from the new playhead.
            ClearScheduledClicks();
            try { _master()?.TempoRatio = v; } catch { /* ignored */ }
            _stems.SetGroupTempo(v);
        }
    }

    /// <summary>The tempo ratio a source should run at: the playback speed, never zero or below.</summary>
    public float TempoRatio => (float)(_playbackSpeed <= 0 ? 1.0 : _playbackSpeed);

    public bool IsPlaying { get; private set; }

    public long SeekGeneration => Interlocked.Read(ref _seekGeneration);

    public double AudioDelayMs { get; set; }

    public double RawPlayheadMs => _rawPlayheadMs;

    private void StartPositionTimer() => _positionTimer.Change(0, PositionTimerPeriodMs);

    private void StopPositionTimer() => _positionTimer.Change(Timeout.Infinite, Timeout.Infinite);

    /// <summary>Parks the clock and disposes its timer (the service's Dispose).</summary>
    public void DisposeTimer()
    {
        StopPositionTimer();
        _positionTimer.Dispose();
    }

    /// <summary>Test seam: the transport reads as playing without a song to play.</summary>
    internal void MarkPlayingForTesting() => IsPlaying = true;

    /// <summary>The media player's free: the song is gone, so nothing plays.</summary>
    public void MarkStopped() => IsPlaying = false;

    /// <summary>A detached or replaced song: forget its length and start the playhead over at zero.</summary>
    public void ResetPlayhead()
    {
        _lastKnownLengthMs = 0.0;
        _playhead.Reset();
        _lastKnownPosition.Reset(0.0, _playhead.Epoch);
    }

    /// <summary>A song swapped in: resume it where the transport is.</summary>
    public void ActivateSwapped(JuceAudioSource opened, bool preserve)
    {
        if (MediaSourceSwap.Resume(opened, IsPlaying, preserve, _stems.SnapshotSources())) _playhead.Reset();
    }

    public double TotalLengthMs() => MediaSourceSwap.Length(_master(), ref _lastKnownLengthMs);

    /// <summary>One position tick — see <see cref="_positionTimer" />.</summary>
    private void PositionTick()
    {
        // Timer.Dispose() without a wait handle is NOT a barrier: a tick already
        // inside this handler keeps running concurrently with DisposeCore,
        // touching a source that is being disposed and an engine that is
        // being destroyed. It survived only incidentally — the handler
        // catches ObjectDisposedException and swallows everything else, and
        // NativeHandleOwner drains. Checking the flag makes the survival
        // designed rather than lucky, and costs one volatile read.
        if (_isDisposing()) return;
        try
        {
            var src = _master();
            if (src == null) return;
            // Read BEFORE the native position: a seek that lands after this
            // line moves the epoch, and TryTick then refuses the reading
            // instead of publishing the pre-seek position as the new burst.
            var epoch = _playhead.Epoch;
            var speed = _playbackSpeed <= 0 ? 1.0 : _playbackSpeed;
            double nativeMs;
            double lengthMs;
            long anchorTicks;
            try
            {
                // The audio clock: the song leaving the time stretcher (the engine's audible
                // position minus the stretcher's own delay) and the host time it was true at.
                nativeMs = PlayheadReadback.ReadAudioClock(_host.Current, src, _playhead, speed, out anchorTicks);
                lengthMs = src.Length.TotalMilliseconds;
            }
            catch (ObjectDisposedException)
            {
                // Race with LoadAudioAsync/FreeAudio. Bail this tick;
                // the next tick will see the fresh source (or null).
                return;
            }
            if (lengthMs > 0) _lastKnownLengthMs = lengthMs;
            // No filter: publish the engine reading, read back as reading + elapsed
            // × speed (PlayheadInterpolator, pinned by PlayheadInterpolatorTests).
            var nowTicks = System.Diagnostics.Stopwatch.GetTimestamp();
            if (!_playhead.TryTick(nativeMs, anchorTicks, nowTicks, speed, epoch, out var reportMs)) return;
            // Publish the pre-compensation value: it is the song time being
            // rendered right now, which is what anything scheduling INTO the
            // output stream (the click scheduler) must aim at.
            _rawPlayheadMs = reportMs;
            // Compensate for the audio that's still sitting in the device
            // output buffer + driver/hardware delay + any user-tunable
            // offset. Without this the on-screen playhead leads what the
            // user actually hears by ~2 ms (ASIO low-buffer) to ~50 ms
            // (Steam Streaming Speakers mirror).
            var lat = _playhead.TryReadAudible(nowTicks, speed, EstimatedOutputLatencyMs + AudioDelayMs, out var heard, out _)
                ? Math.Max(0.0, heard) : ApplyLatencyCompensation(reportMs);
            // Clamp to the known song length so the playhead never runs
            // past the end of the audio (the native side keeps ticking
            // its transport position even after EOF, and stems may
            // disagree on length, so we clamp using the master length
            // and stop the timer once we've reached the end).
            if (lengthMs > 0 && lat >= lengthMs)
            {
                // EOF: pause everything, similar to a natural transport
                // end, so the user can hit Play again to restart instead
                // of being stuck with a phantom-playing playhead beyond
                // the audio.
                //
                // BEFORE the publish, and that ordering is load-bearing: this is
                // the LAST PositionChanged of the pass (Pause stops this timer),
                // so a subscriber that reads IsPlaying in response to it gets no
                // second chance. Raising first left AudioPlaybackCoordinator's
                // coalesced UI publish racing a flag that was about to become
                // false, and the transport bar could stay stuck on "playing"
                // for the rest of the session. PauseAt raises it.
                try { PauseAt(lengthMs); } catch { /* ignored */ }
                return;
            }
            lat = PlayheadReadback.PublishTick(_lastKnownPosition, lat, epoch);
            _positionChanged(lat);
        }
        catch { /* swallow during teardown */ }
    }

    public void Play()
    {
        var src = _master();
        var stems = _stems.SnapshotSources();
        if (src == null && stems.Length == 0) return;
        try
        {
            // Re-sync every source to the master's current position before
            // starting. This covers the case where stems were loaded while
            // paused (Source positions can drift independently after a
            // Seek/Load); without it, stems start at their last seeked or
            // zero frame while the master resumes at its real position.
            if (src != null && stems.Length > 0)
            {
                var pos = src.Position;
                try { src.Seek(pos); } catch { /* ignored */ }
                foreach (var s in stems)
                {
                    try { s.Seek(pos); } catch { /* ignored */ }
                }
            }

            src?.Play();
            foreach (var s in stems) { try { s.Play(); } catch { /* ignored */ } }
            IsPlaying = true;
            StartPositionTimer();
        }
        catch (Exception ex) { _logger?.Error(AppLogCategory.Audio, "JUCE play failed.", ex); }
    }

    public void Pause() => PauseAt(CurrentTimeMs);

    // Parks playhead and sources at timeMs; SeekCore drops clicks and MIDI.
    public void PauseAt(double timeMs)
    {
        try { _master()?.Pause(); } catch { /* ignored */ }
        foreach (var s in _stems.SnapshotSources()) { try { s.Pause(); } catch { /* ignored */ } }
        // Before IsPlaying drops, so no read sees the old burst.
        PlayheadReadback.Park(_playhead, _lastKnownPosition, Math.Max(0.0, timeMs));
        IsPlaying = false;
        StopPositionTimer();
        SeekCore(timeMs);
    }

    // Stops the managed transport and its playhead without touching the native
    // sources. The device-loss path runs this first: pausing a source whose
    // device has stopped calling back can take seconds (see DeclareDeviceLost).
    public void StopClock()
    {
        IsPlaying = false;
        StopPositionTimer();
        _playhead.Reset();
    }

    public void Stop()
    {
        var src = _master();
        if (src != null) { try { src.Stop(); } catch { /* ignored */ } }
        foreach (var s in _stems.SnapshotSources()) { try { s.Stop(); } catch { /* ignored */ } }
        IsPlaying = false;
        StopPositionTimer();
        PlayheadReadback.Park(_playhead, _lastKnownPosition, 0.0);
        _rawPlayheadMs = 0.0;
        ClearScheduledClicks();
        _flushMidi(0.0);
        _positionChanged(0.0);
    }

    public void SeekTo(double timeMs)
    {
        Interlocked.Increment(ref _seekGeneration);
        SeekCore(timeMs);
    }

    // PauseAt parks through here; not a SeekGeneration seek.
    private void SeekCore(double timeMs)
    {
        var pos = TimeSpan.FromMilliseconds(Math.Max(0.0, timeMs));
        var src = _master();
        var stems = _stems.SnapshotSources();
        if (src != null) { try { src.Seek(pos); } catch { /* ignored */ } }
        foreach (var s in stems) { try { s.Seek(pos); } catch { /* ignored */ } }
        // Interpolator first, then the floor with the epoch that reset made: a
        // render read still holding the pre-seek sample is then from an OLDER
        // epoch and reports the target instead of writing the old position
        // back over it.
        PlayheadReadback.Park(_playhead, _lastKnownPosition, Math.Max(0.0, timeMs));
        // Seeking sets the transport to timeMs, so that is the song time the very
        // next block will render — the raw playhead, before compensation.
        _rawPlayheadMs = Math.Max(0.0, timeMs);
        // Clicks queued for the position we just left must not sound at the new one.
        ClearScheduledClicks();
        // ...and neither must MIDI parked for it; a note exactly on the target still sounds.
        _flushMidi(_rawPlayheadMs);
        // After a seek, re-assert the playing state on every source so the
        // transport keeps producing audio. Native AudioTransportSource keeps
        // its play flag across setPosition, but some seek paths (especially
        // when stems are present) can leave individual sources in a state
        // where they appear playing but never deliver audio until the user
        // toggles Pause/Play. Explicitly Play() everyone if we were playing.
        if (IsPlaying)
        {
            try { src?.Play(); } catch { /* ignored */ }
            foreach (var s in stems) { try { s.Play(); } catch { /* ignored */ } }
        }
        _positionChanged(timeMs);
    }

    private double ApplyLatencyCompensation(double rawMs) =>
        PlayheadReadback.CompensateLatency(rawMs, EstimatedOutputLatencyMs + AudioDelayMs, _playbackSpeed);

    public double CurrentTimeMs =>
        PlayheadReadback.Read(_master(), _playhead, _lastKnownPosition, _playbackSpeed,
            _lastKnownLengthMs, _latencyCompensator, System.Diagnostics.Stopwatch.GetTimestamp(),
            EstimatedOutputLatencyMs + AudioDelayMs);

    public double AudibleSpanMs(double wallMs) => _playhead.AudibleSpanMs(System.Diagnostics.Stopwatch.GetTimestamp(),
        _playbackSpeed, EstimatedOutputLatencyMs + AudioDelayMs, wallMs);

    public double EstimatedOutputLatencyMs =>
        PlayheadReadback.EstimateOutputLatency(_host.Current, _latencyCache, System.Diagnostics.Stopwatch.GetTimestamp());

    // --- Sample-accurate click scheduling (ABI v26) -------------------------
    //
    // Why this exists. PlayClick fires the voice at the next audio block, so a
    // click triggered when the LATENCY-COMPENSATED playhead crossed a note was
    // late TWICE over: the crossing was detected against what the user is already
    // HEARING (the note's audio had left the engine one output latency ago), and
    // the click we then fired had to traverse that same output buffer again. Net
    // result: every clap landed ~EstimatedOutputLatencyMs BEHIND the note it was
    // marking — a systematic bias, not noise, so it would be baked straight into
    // any attempt to use the claps to measure one's own playing latency.
    //
    // The fix is to place the click on the engine's OUTPUT RENDER CLOCK, anchored
    // on the RAW transport position:
    //
    //     renderFrames  = index of the next sample the device will render
    //     rawMs         = the song time of that very sample (AudiblePosition is
    //                     the position the transport has emitted INTO the output
    //                     buffer — pre-compensation, i.e. not yet heard)
    //
    //     frame(T) = renderFrames + (T - rawMs) / speed * sampleRate / 1000
    //
    // Output latency does not appear in that formula, and that IS the point: the
    // click is written into the same output samples that carry the note's audio,
    // so both travel through the identical device buffer, driver and hardware
    // delay and hit the ear together — whatever that delay is, and even if our
    // estimate of it is wrong. (Anchor on the compensated playhead instead and you
    // must add the latency back in by hand, re-importing every error in the
    // estimate. Anchoring on RAW makes the estimate irrelevant.)
    //
    // Sign check, concretely: rawMs runs AHEAD of the audible playhead. A note at
    // chart time T that the user has not heard yet has T > rawMs, so the frame
    // delta is POSITIVE — we schedule into the future. If we had used the audible
    // playhead the same note would already be behind us and the delta would be
    // negative: that is precisely today's "always late" behaviour.
    public bool TryScheduleClick(int clickType, double transportMs)
    {
        var engine = _host.Current;
        var src = _master();
        if (engine == null || src == null) return false;

        try
        {
            var sr = engine.SampleRate;
            if (sr <= 0) return false;

            if (!TryReadRenderAnchor(engine, out var frames, out var rawMs)) return false;

            var speed = _playbackSpeed <= 0.0 ? 1.0 : _playbackSpeed;
            // Chart-ms delta -> wall-clock delta (playback speed) -> output frames.
            var frame = frames + (long)Math.Round((transportMs - rawMs) / speed * sr / 1000.0);
            engine.ScheduleClick((JuceClickType)clickType, frame);
            return true;
        }
        catch (ObjectDisposedException) { return false; } // raced LoadAudioAsync/FreeAudio
        catch { return false; }
    }

    // {render frame, song position} as one consistent pair: what the click
    // scheduler and the sample-accurate MIDI preview anchor on. The position is
    // the song leaving the time stretcher at that frame.
    public bool TryReadRenderAnchor(JuceAudioEngine engine, out long frames, out double rawMs)
    {
        frames = 0;
        rawMs = 0.0;
        var src = _master();
        if (src == null) return false;
        var speed = _playbackSpeed <= 0.0 ? 1.0 : _playbackSpeed;
        try { return PlayheadReadback.TryReadRenderAnchor(engine, src, _playhead, speed, out frames, out rawMs, out _); }
        catch (ObjectDisposedException) { return false; } // raced LoadAudioAsync/FreeAudio
    }

    public void ClearScheduledClicks()
    {
        try { _host.Current?.ClearScheduledClicks(); } catch { /* ignored */ }
    }

    public bool TryScheduleCalibrationClap(out long audibleHostTicks)
    {
        audibleHostTicks = 0;
        var engine = _host.Current;
        if (engine == null) return false;

        try
        {
            var sr = engine.SampleRate;
            if (sr <= 0) return false;

            // {frame currently at the callback boundary, QPC ticks at that boundary}.
            // The tick timebase is Stopwatch.GetTimestamp (same axis as the input
            // capture sync detection is stamped on), so the two ends of a loopback
            // measurement are directly comparable.
            if (!engine.TryGetRenderClock(out var frames, out var hostTicks)) return false;

            // A fixed lead ahead of that frame, so the clap is not already rendered;
            // it is mixed into the click bus at that exact sample.
            const double leadMs = 40.0;
            var leadFrames = (long)Math.Round(leadMs / 1000.0 * sr);
            engine.ScheduleClick(JuceClickType.Clap, frames + leadFrames);

            // Host time that frame is handed to the driver = hostTicks + the lead;
            // it becomes AUDIBLE one output latency later. Add both so the returned
            // tick is the emit-at-the-speaker instant, not the call instant — which
            // is exactly the output-latency bias PlayClap cannot avoid.
            var freq = System.Diagnostics.Stopwatch.Frequency;
            var leadTicks = (long)Math.Round(leadFrames / (double)sr * freq);
            var outLatencyTicks = (long)Math.Round(EstimatedOutputLatencyMs / 1000.0 * freq);
            audibleHostTicks = hostTicks + leadTicks + outLatencyTicks;
            return true;
        }
        catch (ObjectDisposedException) { return false; } // raced FreeAudio/dispose
        catch { return false; }
    }
}
