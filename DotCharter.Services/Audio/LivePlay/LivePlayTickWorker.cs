// LivePlayTickWorker: the Live Play detection worker's tick - capture read, analyzer, CQT mirror, judging, input watches, tuning drift, the completion clock - composing one UI snapshot per tick.

using System.Collections.Concurrent;
using DotCharter.Localization;
using DotCharter.Services.Audio.LivePlay.Takes;
using DotCharter.Services.Gameplay;
using DotCharter.Services.State;

namespace DotCharter.Services.Audio.LivePlay;

/// <summary>
///     Everything the dedicated detection worker does on one ~30 Hz tick: drains the
///     capture ring into the analyzer (and the CQT verifier and the take tee), offers the
///     detected attacks to the session, advances it, and writes what the UI must show into
///     one <see cref="LivePlayTickUiState" />. It never raises <c>PropertyChanged</c>: the
///     view model applies the snapshot on the UI thread.
///     <para>
///     THREADING. <see cref="Tick" /> runs on the worker with the session gate held; every
///     other member that touches the session or the analysis state is called with the same
///     gate held (or takes it itself). Per tick it allocates nothing beyond the snapshot: the
///     capture buffer and the tick result are reused. Two outputs skip the snapshot because
///     the render thread reads them directly: <see cref="FeedbackEvents" /> and
///     <see cref="ResolvedThroughMs" />.
///     </para>
/// </summary>
public sealed class LivePlayTickWorker
{
    /// <summary>Detection monitor lines kept, newest first.</summary>
    public const int DetectionLogCap = 80;

    /// <summary>Mistake-replay lines kept.</summary>
    public const int MissListCap = 8;

    private const int FeedbackQueueCap = 256;

    private readonly IAudioPlaybackService _audio;
    private readonly ProjectState _projectState;
    private readonly ILocalizationService _localization;
    private readonly object _gate;
    private readonly ILiveJudgingSession _session;
    private readonly LivePlayCompletion _completion;
    private readonly LiveEventClockMapper _clockMapper;
    private readonly LiveLatencyCalibrator _calibrator;
    private readonly ILiveRunMeters _meters;
    private readonly Action _publishGameplayLevel;

    /// <summary>The passive tuning-drift watchdog over the live input. Worker-confined
    /// like the session: checked from the tick, reset at run start and stop.</summary>
    private readonly LiveTuningDriftMonitor _tuningDrift;

    // Wide enough to drain a full native capture ring in a single read even
    // after the reader was stalled, so a burst never leaves a backlog that
    // would force the ring to skip (and the analyzer to lose its onset
    // history) on the following tick.
    private readonly float[] _captureBuffer = new float[32768];
    private readonly float[] _levelProbeBuffer = new float[2048];

    // Reused across the 30 Hz session ticks (HandleTick Reset()s it) — a
    // fresh result + its Events list per tick was measurable GC churn.
    private readonly LivePlayTickResult _tickResult = new();
    private long _lastSeekGeneration;

    private GuitarInputAnalyzer? _analyzer;

    // Per-string detector certainty for the analysis monitor. WORKER-CONFINED like the
    // session: recorded in OnJudged, sampled into the tick snapshot, cleared at run start.
    private readonly LiveStringConfidenceTracker _stringConfidence = new();

    // The readings last put in a snapshot, and that snapshot's epoch: an unchanged strip is not
    // re-posted 30 times a second. Null while the monitor is hidden, so showing it republishes.
    private LiveStringConfidenceReading[]? _lastStringConfidence;
    private int _lastStringConfidenceEpoch;
    // Worker-only: the dead-input and starved-reader watches (LiveInputSignalWatch).
    private readonly LiveInputSignalWatch _inputWatch;

    /// <summary>The pre-first-note count-in clicks of this run and which of them
    /// the engine already has. Armed by <see cref="ArmFirstNoteCountIn" />, walked by
    /// the tick, disarmed at run stop — all under the gate.</summary>
    private readonly FirstNoteCountInSchedule _firstNoteCountIn = new();

    // Detection v8: the rolling CQT verifier, when the mode is enabled. Fed the same
    // capture PCM as the analyzer, on its RAW capture-stream axis; the chart time is
    // mapped into that axis at Verify time via an anchor re-taken every playing tick.
    // (Pushing "on the transport axis" via a speed-scaled position would
    // violate JuceConstantQ.Push's write-cursor contract and reset the transform on
    // every push, so detection would confirm NOTHING at any speed != 1.0.)
    private LiveCqtVerifier? _cqtVerifier;

    /// <summary>This run's take tee: written by the tick, detached at run stop, both under the gate.</summary>
    private LiveTakeRecorder? _takeRecorder;

    /// <summary>Post-run timing analysis (rushing/dragging). Fed from the single
    /// judgment funnel; a separate consumer by design — it never touches scoring.</summary>
    private readonly LiveTimingCollector _timing = new();

    /// <summary>Judgments one attack made BEYOND the one <c>Offer</c> returns —
    /// a double stop the chart spells as two notes is one onset resolving two
    /// expected sounds. Worker-confined and reused: <c>Offer</c> clears it.</summary>
    private readonly List<LivePlayEvent> _simultaneousJudged = [];
    private readonly List<LivePlayGrade> _graded = [];
    private double _songEndMs;

    /// <summary>Session epoch, bumped at every run start and stop (under the gate). A posted
    /// snapshot stamped with an older epoch is stale and is dropped on apply.</summary>
    private int _epoch;
    private volatile bool _monitorVisible;
    private volatile bool _runArmed;

    // Chart time through which every sound is already judged (the matcher's
    // cursor horizon). Read by the 3D render thread to draw a resume-rewind
    // replay's dead notes dimmed, so it is published as a raw bit pattern:
    // a plain double field is not spec-guaranteed atomic.
    private long _resolvedThroughBits = BitConverter.DoubleToInt64Bits(double.NegativeInfinity);

    public LivePlayTickWorker(IAudioPlaybackService audio, ProjectState projectState, ILocalizationService localization,
        IAppLogger logger, object gate, ILiveJudgingSession session, LivePlayCompletion completion,
        LiveLatencyCalibrator calibrator, ILiveRunMeters meters, LiveTuningDriftMonitor tuningDrift,
        Action publishGameplayLevel)
    {
        _audio = audio;
        _projectState = projectState;
        _localization = localization;
        _gate = gate;
        _session = session;
        _completion = completion;
        _clockMapper = new LiveEventClockMapper(audio, completion);
        _calibrator = calibrator;
        _meters = meters;
        _tuningDrift = tuningDrift;
        _publishGameplayLevel = publishGameplayLevel;
        _inputWatch = new LiveInputSignalWatch(logger);
    }

    /// <summary>Judged sounds pending pickup by the 3D preview, which drains
    /// them into its frame snapshot on the render thread. Bounded so a hidden
    /// 3D view can't accumulate a whole session's worth of verdicts.</summary>
    public ConcurrentQueue<LivePlayFeedbackEvent> FeedbackEvents { get; } = new();

    /// <summary>Chart time through which every sound is resolved and can never be
    /// re-judged this run. Thread-safe (the render thread reads it);
    /// <see cref="double.NegativeInfinity"/> when nothing is judged.</summary>
    public double ResolvedThroughMs => BitConverter.Int64BitsToDouble(Volatile.Read(ref _resolvedThroughBits));

    /// <summary>The current run epoch (see <see cref="BumpEpoch" />).</summary>
    public int Epoch => Volatile.Read(ref _epoch);

    /// <summary>True while the detection monitor shows: the tick then composes its lines.</summary>
    public bool MonitorVisible { get => _monitorVisible; set => _monitorVisible = value; }

    /// <summary>The view model's "Live Play is on" flag, mirrored for the transport checks.</summary>
    public bool RunArmed { get => _runArmed; set => _runArmed = value; }

    /// <summary>True while an analyzer exists (a run, the monitor or a calibration wants it).</summary>
    public bool HasAnalyzer => _analyzer != null;

    /// <summary>The analyzer's sample rate. Only valid while <see cref="HasAnalyzer" />.</summary>
    public int SampleRate => _analyzer!.SampleRate;

    /// <summary>Stale worker snapshots die here. Caller holds the gate.</summary>
    public void BumpEpoch() => Volatile.Write(ref _epoch, _epoch + 1);

    public void PublishResolvedThrough(double value) =>
        Volatile.Write(ref _resolvedThroughBits, BitConverter.DoubleToInt64Bits(value));

    /// <summary>Creates the analyzer when input is available. Caller holds the gate.
    /// Returns false when there is no input; true when an analyzer exists now.</summary>
    public bool TryAttachAnalyzer()
    {
        if (_analyzer != null) return true;

        var sampleRate = _audio.InputSampleRate;
        if (sampleRate <= 0) return false;

        _analyzer = new GuitarInputAnalyzer(sampleRate);
        _inputWatch.AttachMonitor(sampleRate);
        // Drain whatever sat in the ring before activation so stale audio
        // can't score the first notes. Iteration-capped defensively: an
        // unbounded drain of a misbehaving source pins the caller.
        // No race with the worker: the pump only runs while an analyzer
        // exists, and the caller holds the gate.
        for (var i = 0; i < 8 && _audio.ReadInputCapture(_captureBuffer) > 0; i++) { }
        return true;
    }

    /// <summary>Drops the analysis state. Only after the pump was JOINED: no tick is running or will run.</summary>
    public void DetachAnalyzer()
    {
        _analyzer = null;
        _calibrator.EndClap();
        _inputWatch.DetachMonitor();
        _inputWatch.ResetSilence();
    }

    /// <summary>Run start, before anything else: no song end, no pending completion, a new epoch.</summary>
    public void ResetRunClock()
    {
        _songEndMs = 0;
        _completion.Reset();
        BumpEpoch(); // stale worker snapshots die here
    }

    /// <summary>Detection v8: builds the CQT verifier when the mode is on (else drops it).</summary>
    public LiveCqtVerifier? UseCqtVerifier(bool enabled, LiveHitWindowPreset preset,
        LiveChordVoicingStrictness strictness, double centOffset)
    {
        // Lenient is also the forgiving detection mode.
        _cqtVerifier = enabled ? LiveCqtVerifier.ForPreset(_analyzer!.SampleRate, preset, strictness, centOffset) : null;
        return _cqtVerifier;
    }

    /// <summary>Per-run worker state at run start, after the session started.</summary>
    public void BeginRun(LiveTakeRecorder? takeRecorder, double centOffset)
    {
        _stringConfidence.Clear();
        // Opt-in take recorder: tee the dry input capture of this run to disk.
        _takeRecorder = takeRecorder;
        // The verdict is about the CURRENT tuning, so a new run starts with no
        // evidence — and picks up this arrangement's authored cent offset.
        _tuningDrift.Reset(centOffset);
        FeedbackEvents.Clear();
        _timing.Reset();
        // The input-silence watch is per-RUN state too: its counter and its
        // ever-saw-signal memory. Leaving the counter behind made a run that
        // follows a silent one trip the ~4 s warning a fraction of a second in.
        _inputWatch.ResetSilence();
    }

    /// <summary>Detaches the take tee before the session tears down so no further tick writes into it.</summary>
    public LiveTakeRecorder? DetachTake()
    {
        var takeRecorder = _takeRecorder;
        _takeRecorder = null;
        return takeRecorder;
    }

    public LiveTimingReport? BuildTimingReport(IReadOnlyList<SectionResult> sections) => _timing.BuildReport(sections);

    /// <summary>Run stop, after the session stopped: no count-in, no drift nudge, no dead notes.</summary>
    public void EndRun()
    {
        _firstNoteCountIn.Disarm(); // no run, no pre-note count-in
        _tuningDrift.Reset(0.0); // no run, no drift nudge
        PublishResolvedThrough(double.NegativeInfinity); // no run, no dead notes
    }

    /// <summary>Arms the pre-first-note count-in for this run. Empty disarms.</summary>
    public void ArmFirstNoteCountIn(FirstNoteCountInPlan.Click[] clicks)
    {
        lock (_gate) // the worker walks these arrays every tick
        {
            _firstNoteCountIn.Arm(clicks);
        }
    }

    /// <summary>Peak of the latest captured input window (non-destructive
    /// read — safe alongside the streaming detection consumer).</summary>
    public float ReadInputPeak()
    {
        var read = _audio.ReadInputCaptureWindow(_levelProbeBuffer);
        var peak = 0f;
        for (var i = 0; i < read; i++)
        {
            var a = Math.Abs(_levelProbeBuffer[i]);
            if (a > peak) peak = a;
        }

        return peak;
    }

    // ---- song completion ------------------------------------------------------

    public void RearmCompletion()
    {
        lock (_gate)
        {
            _songEndMs = _completion.Arm(RunArmed && _session.IsActive,
                _projectState.TotalAudioLengthMs, _session.Loop?.EndMs);
        }
    }

    public void ArmSongEnd(double endMs)
    {
        lock (_gate)
        {
            _songEndMs = Math.Max(0, endMs);
            if (_songEndMs == 0) _completion.Reset();
        }
    }

    public bool CanApplyTransport((int Epoch, long Seek) snapshot, double boundaryMs = 0, bool allowPlaying = false)
    {
        var current = (Epoch: Volatile.Read(ref _epoch), Seek: _audio.SeekGeneration);
        return _completion.AllowTransport(_songEndMs, RunArmed && _session.IsActive, snapshot, current,
            boundaryMs, _audio.CurrentTimeMs, allowPlaying && _audio.IsPlaying);
    }

    public void BeginSongCompletion(double endMs)
    {
        if (_analyzer is not { } analyzer) return;
        _completion.Begin(endMs, analyzer.StreamPosition, analyzer.SampleRate, analyzer.LatencySamples,
            _session.Matcher?.HitWindowLateMs ?? 0, _calibrator.OffsetMs, _audio.PlaybackSpeed);
    }

    /// <summary>False while capture evidence up to the song end is still due.</summary>
    public bool CompletionSettled() =>
        !(_analyzer is { } analyzer && _session.Matcher is { Expected.Count: > 0 } &&
          !_audio.IsDeviceLost && _audio.InputSampleRate > 0 && !_completion.HasEvidence(analyzer.StreamPosition));

    /// <summary>Settles every judgment still open at the song end.</summary>
    public void JudgeCompletion(double endMs)
    {
        var ui = new LivePlayTickUiState { Epoch = Volatile.Read(ref _epoch) };
        var tick = _session.CompleteAt(endMs);
        foreach (var judged in tick.Events) OnJudged(judged, ui);
        foreach (var grade in tick.Grades) OnGraded(grade, ui);
        foreach (var check in tick.TechniqueJudgments) OnTechniqueJudged(check, endMs, ui);
    }

    // ---- tick loop -------------------------------------------------------------

    private (double PlayheadMs, bool IsPlaying) ReadJudgingClock()
    {
        if (_completion.IsPending && _audio.SeekGeneration != _lastSeekGeneration) _completion.Reset();
        var endMs = _projectState.TotalAudioLengthMs;
        if (_songEndMs > 0 && _session.IsActive && !_audio.IsPlaying && _audio.CurrentTimeMs >= endMs)
            BeginSongCompletion(endMs);
        return (_completion.IsPending ? _completion.EndMs : _audio.CurrentTimeMs, _audio.IsPlaying || _completion.IsPending);
    }

    private void ObserveCompletionClock(ulong streamPos, int read, double playheadMs, bool isPlaying)
    {
        if (!isPlaying)
        {
            _completion.ObservePaused(streamPos, read, LiveTimeMapping.ToTransportMs(playheadMs, _calibrator.OffsetMs, _audio.PlaybackSpeed));
            return;
        }
        var edge = streamPos + (ulong)read;
        TryMapStreamPosToTransportMs(edge, playheadMs, out var edgeMs);
        _completion.Observe(edge, edgeMs, _analyzer!.SampleRate, _audio.PlaybackSpeed, streamPos != _analyzer.StreamPosition);
    }

    private void CompleteLoopTransport(double seekTo, (int Epoch, long Seek) snapshot)
    {
        lock (_gate)
        {
            if (!CanApplyTransport(snapshot, allowPlaying: true) || _session.Loop == null)
            {
                _completion.Reset();
                _tickResult.SeekToMs = null;
                return;
            }
            _session.CommitLoopPass(_tickResult);
            RearmCompletion();
            _audio.SeekTo(seekTo);
            if (!_audio.IsPlaying && CanApplyTransport((snapshot.Epoch, _audio.SeekGeneration))) _audio.Play();
        }
    }

    private LivePlayTickResult AdvanceSession(double playheadMs, bool isPlaying, long seekGen)
    {
        var sawSeek = seekGen != _lastSeekGeneration;
        _lastSeekGeneration = seekGen;
        if (sawSeek && !isPlaying) _completion.Reset();
        if (isPlaying) ScheduleFirstNoteCountIn(sawSeek);
        return _session.HandleCapturedTick(playheadMs, isPlaying, _tickResult, sawSeek, _completion.IsPending);
    }

    /// <summary>Hands the engine any count-in click that has come within the
    /// lookahead (<see cref="FirstNoteCountInSchedule" /> decides which). On a seek
    /// (e.g. the resume rewind, which clears the engine's scheduled clicks) any
    /// click still ahead of the new playhead is re-armed.</summary>
    private void ScheduleFirstNoteCountIn(bool sawSeek)
    {
        if (!_firstNoteCountIn.IsArmed)
        {
            return;
        }

        var rawMs = _audio.RawPlayheadMs;
        if (sawSeek)
        {
            _firstNoteCountIn.RearmAfterSeek(rawMs);
        }

        while (_firstNoteCountIn.TryTakeDue(rawMs, out var click))
        {
            _audio.TryScheduleClick(click.Accent ? 1 : 0, click.TimeMs);
        }
    }

    private void JudgeDetectionEvent(in LiveDetectionEvent ev, double playheadMs, bool isPlaying, LivePlayTickUiState ui)
    {
        if (MonitorVisible) LogEvent(ev, playheadMs, ui);

        if (_calibrator.IsRunning && _clockMapper.TryGetEventHostTicks(ev, _analyzer?.SampleRate ?? 0, out var hostTicks))
            _calibrator.OfferOnset(hostTicks);

        // Paused noodling judges nothing.
        var playingMs = isPlaying ? _clockMapper.MapEvent(ev, playheadMs, _analyzer?.SampleRate ?? 0, _calibrator.OffsetMs) : 0;
        if (!_session.IsActive || !_completion.TryMapDetection(ev.StreamSamplePosition, isPlaying, playingMs, out var detectedMs)) return;
        var result = _session.Offer(ev.Pitches, ev.Chroma, detectedMs, ev.Techniques,
            ev.SpectralCentroidHz, _simultaneousJudged, _graded, ev.DetectorSamplePosition);
        if (result is { } judged) OnJudged(judged, ui);
        // One attack can resolve more than one expected sound (a double
        // stop the chart spells as two notes). The session has already
        // tallied them; this is what puts them on the HUD, the rock
        // meter and the 3D feedback queue like any other verdict.
        foreach (var extra in _simultaneousJudged) OnJudged(extra, ui);
        // CQT mode: this onset may time hits already credited (and shown)
        // when the CQT confirmed them. Timing cues only - see OnGraded.
        foreach (var grade in _graded) OnGraded(grade, ui);
    }

    private bool TryMapStreamPosToTransportMs(ulong streamPos, double playheadMs, out double ms) =>
        _clockMapper.TryMapStreamPos(streamPos, playheadMs, _analyzer?.SampleRate ?? 0, _calibrator.OffsetMs, out ms);

    /// <summary>One worker tick. Caller holds the gate. Null when no analyzer exists.</summary>
    public LivePlayTickUiState? Tick()
    {
        var analyzer = _analyzer;
        if (analyzer == null) return null;

        var ui = new LivePlayTickUiState { Epoch = Volatile.Read(ref _epoch) };
        var transportSnapshot = (ui.Epoch, Seek: _audio.SeekGeneration);

        // Ordinary scoring uses main's engine expiry clock; only natural EOF drains final capture.
        var (playheadMs, isPlaying) = ReadJudgingClock();

        // Capture keeps streaming while paused to keep the detector and noise floor warm.

        _calibrator.Pump(ui);

        // Iteration-capped drain: at 30 Hz a tick produces ~1.6k samples, so
        // one 16k read normally suffices; the cap guarantees a hostile or
        // buggy source can only cost us a few reads per tick, never a hang.
        for (var drain = 0; drain < 8; drain++)
        {
            var read = _audio.ReadInputCapture(_captureBuffer, out var streamPos);
            if (read <= 0) break;

            // Watch for a stream-position jump: the native ring skipped ahead
            // because we fell behind (stem/CPU load), meaning detection lost
            // audio. Accounted here, surfaced by LiveInputSignalWatch.EndTick below.
            _inputWatch.Monitor?.OnRead(streamPos, read);
            ObserveCompletionClock(streamPos, read, playheadMs, isPlaying);

            if (_inputWatch.TrackSilence(_captureBuffer.AsSpan(0, read), _session.IsActive) is { } silent)
                ui.InputSilent = silent;

            // Take-recorder tee: bounded SPSC ring, drop-don't-block,
            // allocation-free — mirrors the PCM without touching the pump.
            _takeRecorder?.Write(_captureBuffer.AsSpan(0, read), _audio.InputSampleRate);

            var events = analyzer.Push(_captureBuffer.AsSpan(0, read), streamPos);

            // Detection v8: mirror the same PCM into the rolling CQT.
            //
            // Push it on its RAW capture-stream axis. The CQT's position parameter is a
            // write cursor, not a label — it advances by span.Length per push, and any
            // other position is treated as a stream discontinuity that wipes every
            // buffered frame. The old code scaled the position by playback speed, so at
            // ANY speed != 1.0 every push reset the ring; it never accumulated the 4096
            // samples a frame needs, stayed permanently empty, and — because a pitched
            // note has no evidence path other than the CQT in verify mode — judged 100%
            // of them Miss. That was "note detection doesn't work at 50%".
            //
            // The chart time is mapped INTO this axis at Verify time instead (the anchor
            // below). Re-anchoring every tick means there is no projection to drift, and
            // seek / pause / speed-change all need no special handling.
            if (_cqtVerifier is { } cqt)
            {
                cqt.Push(_captureBuffer.AsSpan(0, read), (long)streamPos);
                if (isPlaying && TryMapStreamPosToTransportMs(streamPos, playheadMs, out var tms))
                    cqt.SetAnchor((long)streamPos, tms, _audio.PlaybackSpeed);
            }

            // Provisional onsets BEFORE the events: one may finalize in this same read.
            foreach (var notice in analyzer.OnsetNotices)
            {
                if (!_session.IsActive || !isPlaying) continue;
                TryMapStreamPosToTransportMs(notice.StreamSamplePosition, playheadMs, out var noticeMs);
                _session.OfferOnsetNotice(notice, noticeMs, _graded);
                foreach (var grade in _graded) OnGraded(grade, ui);
            }

            foreach (var ev in events) JudgeDetectionEvent(ev, playheadMs, isPlaying, ui);

            if (read < _captureBuffer.Length) break;
        }

        if (_inputWatch.EndTick(_session.IsActive) is { } starved) ui.InputStarved = starved;

        if (!_session.IsActive) return WithStringConfidence(ui, playheadMs);

        PollTuningDrift(isPlaying, ui);

        var tick = AdvanceSession(playheadMs, isPlaying, transportSnapshot.Seek);
        foreach (var missed in tick.Events) OnJudged(missed, ui);
        foreach (var grade in tick.Grades) OnGraded(grade, ui);   // provisional cues
        foreach (var check in tick.TechniqueJudgments) OnTechniqueJudged(check, playheadMs, ui);

        // After the verdicts of this tick: advance the stakes clock (drift +
        // fail debounce). May post RockMeterFailed — never inline.
        _meters.PumpRockMeter(playheadMs, isPlaying);

        // Loop pre-roll: metronome count-in + remaining-beats display.
        // PlayMetronomeTick is a trigger-now engine call, thread-agnostic.
        for (var i = 0; i < tick.CountInTicks; i++) _audio.PlayMetronomeTick(i == 0);
        ui.HasCountIn = true;
        ui.CountInRemaining = tick.InCountIn ? _session.CountInBeatsRemaining(playheadMs) : 0;

        if (tick.SeekToMs is { } seekTo) CompleteLoopTransport(seekTo, transportSnapshot);
        if (tick.PassCompleted) ReportPass(tick, playheadMs, ui);
        if (tick.SpeedChange is { } speed) ui.SpeedRequest = speed;

        if (tick.DifficultyChanged)
        {
            ui.SectionsChanged = true;
            _publishGameplayLevel();
        }

        ComposeStats(ui, playheadMs);
        return WithStringConfidence(ui, playheadMs);
    }

    /// <summary>While the monitor shows, a tick carries the per-string confidence at the playhead
    /// whenever it changed — or the epoch did, since a Start/Stop drops the snapshot that
    /// carried the last one.</summary>
    private LivePlayTickUiState WithStringConfidence(LivePlayTickUiState ui, double playheadMs)
    {
        if (!MonitorVisible)
        {
            _lastStringConfidence = null;
            return ui;
        }

        var readings = _stringConfidence.Sample(playheadMs);
        if (_lastStringConfidence is { } last && _lastStringConfidenceEpoch == ui.Epoch &&
            last.AsSpan().SequenceEqual(readings))
        {
            return ui;
        }

        _lastStringConfidence = readings;
        _lastStringConfidenceEpoch = ui.Epoch;
        ui.StringConfidence = readings;
        return ui;
    }

    /// <summary>The tuning-drift watchdog paces itself (4 Hz) and reads the
    /// capture tap non-destructively; a flipped verdict rides the snapshot.</summary>
    private void PollTuningDrift(bool isPlaying, LivePlayTickUiState ui)
    {
        if (isPlaying && _tuningDrift.Poll(Environment.TickCount64, _audio.InputSampleRate, _audio) is { } hint)
            ui.TuningDriftHint = hint;
    }

    /// <summary>A loop pass ended: its summary and mistake-replay lines
    /// (<see cref="LivePassReport" />) replace what the HUD showed.</summary>
    private void ReportPass(LivePlayTickResult tick, double playheadMs, LivePlayTickUiState ui)
    {
        ui.PassSummary = LivePassReport.Summary(_localization["LivePlay_PassSummary"], _session.PassCount,
            tick.PassAccuracy);
        ui.MissReset = LivePassReport.MissLines(_session.LastPassMisses, MissListCap);
        ui.MissLines = null; // the reset supersedes anything queued this tick
        if (MonitorVisible)
            AddDetectionEntry(ui, LivePassReport.MonitorLine(playheadMs, _session.PassCount, tick));
    }

    // ---- judging funnel ----------------------------------------------------------

    /// <summary>Worker-side judgment funnel: the lock-free consumers (timing
    /// collector, rock meter, 3D feedback queue) are fed directly; everything
    /// UI-bound (verdict labels, miss list, monitor lines) rides the snapshot.</summary>
    private void OnJudged(LivePlayEvent ev, LivePlayTickUiState ui)
    {
        // Timing analytics ride the same funnel as feedback. Add() itself drops
        // misses (their DetectedAtMs is window expiry, not a real hit time).
        _timing.Add(ev);

        // Performance stakes ride the same funnel: every judged sound, misses
        // from silent stretches included. Streak is read AFTER the verdict.
        // The crowd HUD's meter rides the identical funnel (0.28 Band night).
        _meters.OnVerdict(ev.Verdict, _session.Stats?.Streak ?? 0, ev.DetectedAtMs);

        EnqueueFeedback(LivePlayFeedbackEvent.ForJudgment(ev));
        _stringConfidence.Record(ev);

        ui.HasVerdict = true;
        ui.LastWasHit = ev.Verdict != LivePlayVerdict.Miss;
        ui.LastFeedback = ev.Verdict switch
        {
            LivePlayVerdict.Hit => _localization["LivePlay_Hit"],
            LivePlayVerdict.HitWrongTechnique => _localization["LivePlay_HitWrongTechnique"],
            _ => _localization["LivePlay_Miss"]
        };

        SetTimingCue(ev.Direction, ui);

        // The loop is on exactly while the session holds one (set and cleared with it, under the gate).
        if (_session.Loop == null && ev.Verdict == LivePlayVerdict.Miss)
        {
            ui.MissLines ??= new List<string>(4);
            ui.MissLines.Add($"{LiveMonitorText.TimeLabel(ev.Sound.TimeMs)}  {ev.Sound.Label}");
        }

        if (MonitorVisible)
        {
            var tag = ev.Verdict switch
            {
                LivePlayVerdict.Hit => "HIT ",
                LivePlayVerdict.HitWrongTechnique => "HIT~",
                _ => "MISS"
            };
            // A miss shows the evidence the verifier DID find; a hit, its confidence.
            var confidence = ev.Verdict != LivePlayVerdict.Miss ? $"  conf {ev.Confidence:0.00}"
                : ev.MissEvidence is { } evidence ? $"  evid {evidence:0.00}" : string.Empty;
            AddDetectionEntry(ui,
                $"{LiveMonitorText.TimeTag(ev.Sound.TimeMs)} {tag}  {ev.Sound.Label}{confidence}",
                ev.Verdict != LivePlayVerdict.Miss,
                ev.Verdict == LivePlayVerdict.Miss,
                LiveDetectionCertainty.IsUnsureMiss(ev));
        }
    }

    /// <summary>
    ///     Worker-side funnel for the late timing GRADE of a hit already credited and shown
    /// (CQT mode): the hit was counted — streak, meters, marker, "Hit" — by
    ///     <see cref="OnJudged" /> when the CQT confirmed it. This feeds what only the attack
    ///     onset could say: the timing collector (and through it the latency calibrator), the
    ///     tier flash and the EARLY/LATE cue. The tier counters ride the stats snapshot.
    /// A provisional grade is a cue only; a confirming one only collects.
    /// </summary>
    private void OnGraded(in LivePlayGrade grade, LivePlayTickUiState ui)
    {
        if (grade.Stage != LivePlayGradeStage.Provisional) _timing.Add(grade.AsTimedHit());
        if (grade.ShowsCue)
        {
            EnqueueFeedback(LivePlayFeedbackEvent.ForGrade(grade));
            SetTimingCue(grade.Direction, ui);
        }

        if (MonitorVisible)
        {
            var delta = grade.AttackAtMs - grade.Sound.TimeMs;
            AddDetectionEntry(ui,
                $"{LiveMonitorText.TimeTag(grade.Sound.TimeMs)} TIME  {grade.Sound.Label}  {grade.Tier} {delta:+0;-0;0} ms {grade.Stage}", isHit: true);
        }
    }

    /// <summary>The contour judge's ruling on a hit already shown. A NotMet is shown the
    /// way a palm mute played open is: the verdict label turns to "Hit (check technique)", the
    /// rock and crowd meters give back the hit's extra over a half hit, and the 3D highway
    /// flashes the wrong-technique marker. It is never a new judgment — the hit and the
    /// streak stand.</summary>
    private void OnTechniqueJudged(in LiveTechniqueJudgment check, double playheadMs, LivePlayTickUiState ui)
    {
        if (check.Verdict == TechniqueContourVerdict.NotMet)
        {
            _meters.OnTechniqueDowngrade(check.StreakAtCredit, playheadMs);
            EnqueueFeedback(LivePlayFeedbackEvent.ForTechniqueDowngrade(check, playheadMs));
            ui.HasVerdict = true;
            ui.LastWasHit = true;
            ui.LastFeedback = _localization["LivePlay_HitWrongTechnique"];
        }

        if (MonitorVisible)
            AddDetectionEntry(ui, $"{LiveMonitorText.TimeTag(check.Sound.TimeMs)} TECH  {check.Sound.Label}  {check.Verdict}", isHit: true);
    }

    private void EnqueueFeedback(LivePlayFeedbackEvent feedback)
    {
        // ConcurrentQueue: cross-thread-safe by construction — the render
        // driver drains it on the render thread (verified, Preview3DRenderDriver).
        FeedbackEvents.Enqueue(feedback);
        while (FeedbackEvents.Count > FeedbackQueueCap && FeedbackEvents.TryDequeue(out _)) { }
    }

    /// <summary>Only a hit that landed OUTSIDE the on-time band gets a timing label:
    /// an on-time hit needs no correction, and Direction is None wherever no real
    /// attack timestamp exists, so those stay blank rather than lying.</summary>
    private void SetTimingCue(LiveTimingDirection direction, LivePlayTickUiState ui)
    {
        ui.HasTiming = true;
        ui.TimingEarly = direction == LiveTimingDirection.Early;
        ui.TimingLate = direction == LiveTimingDirection.Late;
        ui.TimingLabel = direction switch
        {
            LiveTimingDirection.Early => _localization["LivePlay_Early"],
            LiveTimingDirection.Late => _localization["LivePlay_Late"],
            _ => string.Empty
        };
    }

    private void LogEvent(in LiveDetectionEvent ev, double playheadMs, LivePlayTickUiState ui)
    {
        var kind = ev.IsLegato ? "leg " : "note";
        var pitches = ev.Pitches.Length == 0 ? $"~{LiveMonitorText.TopChroma(ev.Chroma)}" : LiveMonitorText.PitchSet(ev.Pitches);
        AddDetectionEntry(ui,
            $"{LiveMonitorText.TimeTag(playheadMs)} {kind}  {pitches,-15} {ev.TopFrequencyHz,7:0.0} Hz  " +
            $"cent {ev.SpectralCentroidHz,5:0}  rms {ev.Rms:0.0000}  decay {ev.DecayRatio:0.00}  {LiveMonitorText.FlagText(ev.Techniques)}");
    }

    /// <summary>Queues a monitor line into the tick snapshot (chronological
    /// order; the UI apply inserts newest-first). Bounded at the log cap so a
    /// backed-up UI thread can never accumulate an unbounded pending list.</summary>
    private static void AddDetectionEntry(LivePlayTickUiState ui, string text, bool isHit = false, bool isMiss = false,
        bool isUnsure = false)
    {
        ui.LogLines ??= new List<LiveDetectionEntry>(8);
        ui.LogLines.Add(new LiveDetectionEntry(text, isHit, isMiss, isUnsure));
        if (ui.LogLines.Count > DetectionLogCap) ui.LogLines.RemoveAt(0);
    }

    /// <summary>Worker-side sibling of the UI-thread stats publish: copies the
    /// session stats into the tick snapshot and publishes the render-thread
    /// horizon directly (it is lock-free and never touches bindings).</summary>
    private void ComposeStats(LivePlayTickUiState ui, double playheadMs)
    {
        var stats = _session.Stats;
        if (stats != null)
        {
            ui.HasStats = true;
            ui.Score = stats.Score;
            ui.Streak = stats.Streak;
            ui.BestStreak = stats.BestStreak;
            ui.Multiplier = stats.Multiplier;
            ui.Hits = stats.Hits;
            ui.Misses = stats.Misses;
            ui.TotalSounds = stats.TotalSounds;
            ui.PerfectCount = stats.PerfectCount;
            ui.GreatCount = stats.GreatCount;
            ui.GoodCount = stats.GoodCount;
            ui.AccuracyPercent = Math.Round(stats.Accuracy * 100.0, 1);
            ui.SectionsVersion = _session.SectionsVersion;
        }

        if (_meters.TrySampleRockEnergy(playheadMs, out var energy))
        {
            ui.HasRockMeter = true;
            ui.RockEnergy = energy;
        }

        if (_meters.TrySampleCrowdValue(playheadMs, out var crowd))
        {
            ui.HasCrowdMeter = true;
            ui.CrowdValue = crowd;
        }

        PublishResolvedThrough(_session.Matcher?.ResolvedThroughMs ?? double.NegativeInfinity);
    }
}
