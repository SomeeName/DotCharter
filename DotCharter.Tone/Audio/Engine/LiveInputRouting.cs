using DotCharter.Tone.Audio.Dsp;
using JuceSharp;

namespace DotCharter.Tone.Audio.Engine;

/// <summary>
///     The live input of every seat: the capture reads, and the ABI v28
///     per-player routing (seat count, channels, monitor trims, drop tune) as
///     state plus its one engine write. <see cref="JuceAudioPlaybackService" />
///     owns one, hands it the engine through a getter and replays it onto a
///     rebuilt engine through <see cref="ReplayTo" /> from
///     <c>RegisterEngineStateReplays</c>.
/// </summary>
internal sealed class LiveInputRouting
{
    private readonly IAppLogger? _logger;
    private readonly Func<JuceAudioEngine?> _engine;
    private readonly Action _chartSeatsChanged;
    private readonly Action<double> _seat0PitchShiftChanged;
    private readonly Action<int> _seat0PitchShiftModeChanged;

    /// <summary>The live-input routing (ABI v28) as state. It is NOT part of
    /// <c>_activeEngineConfig</c>, so this is the only thing that brings the
    /// per-seat routing back across an engine rebuild — see
    /// <c>RegisterEngineStateReplays</c>.</summary>
    private readonly PlayerInputRoutingState _playerRouting =
        new(DspPlayers.MaxPlayers);

    /// <summary>Whether the per-seat routing has ever been written at all. It is
    /// what lets <c>PushRoutingToEngine</c> skip the whole surface while nothing
    /// has left the engine's own defaults, and still push the write that goes
    /// BACK to them when an override ends.
    /// <para>
    /// <c>volatile</c> for the same reason <c>DeviceRateRequests._neuralRateAttempted</c> is: the
    /// baseline is written from a POOL thread (startup, the watchdog's recovery
    /// rebuild) and the override/restore from the UI thread. A stale
    /// <c>false</c> read on the restore path would skip the one write that ends
    /// an override's routing, leaving the callback on its seat count.
    /// </para></summary>
    private volatile bool _routingAssertedOnce;

    // The live seat count the chart synth last saw (one at start, like the engine).
    private int _chartSeatCount = 1;

    internal LiveInputRouting(IAppLogger? logger, Func<JuceAudioEngine?> engine, Action chartSeatsChanged,
        Action<double> seat0PitchShiftChanged, Action<int> seat0PitchShiftModeChanged)
    {
        _logger = logger;
        _engine = engine;
        _chartSeatsChanged = chartSeatsChanged;
        _seat0PitchShiftChanged = seat0PitchShiftChanged;
        _seat0PitchShiftModeChanged = seat0PitchShiftModeChanged;
    }

    internal int PlayerCount => _playerRouting.PlayerCount;

    internal int ReadInputCapture(float[] destination)
    {
        var engine = _engine();
        if (engine == null || destination.Length == 0) return 0;
        // Streaming variant: returns 0 when caught up. The windowed
        // ReadInputCapture always returns a full buffer of the latest
        // window, which deadlocks drain-poll consumers (Live Play froze
        // the UI thread on exactly that).
        try { return engine.ReadInputCaptureStream(destination); }
        catch { return 0; }
    }

    internal int ReadInputCapture(float[] destination, out ulong streamPosition)
    {
        streamPosition = 0;
        var engine = _engine();
        if (engine == null || destination.Length == 0) return 0;
        try { return engine.ReadInputCaptureStream(destination, out streamPosition); }
        catch { return 0; }
    }

    internal int ReadInputCaptureWindow(float[] destination)
    {
        var engine = _engine();
        if (engine == null || destination.Length == 0) return 0;
        // Windowed variant: always re-serves the latest window, no cursor —
        // safe for concurrent tuner + detection consumers.
        try { return engine.ReadInputCapture(destination); }
        catch { return 0; }
    }

    internal bool TryGetInputCaptureSync(out ulong capturedSamples, out long hostTicks)
    {
        capturedSamples = 0;
        hostTicks = 0;
        var engine = _engine();
        if (engine == null) return false;
        try { return engine.TryGetInputCaptureSync(out capturedSamples, out hostTicks); }
        catch { return false; }
    }

    internal int InputSampleRate
    {
        get
        {
            var engine = _engine();
            if (engine == null) return 0;
            try { return engine.SampleRate; }
            catch { return 0; }
        }
    }

    /// <summary>
    ///     The routing half of <c>RegisterEngineStateReplays</c>: the per-seat
    ///     routing re-asserted on a rebuilt engine.
    /// </summary>
    internal void ReplayTo(JuceAudioEngine engine)
    {
        // Nothing has been routed away from the engine's own defaults ⇒ nothing
        // to say. This is the solo path, so an ordinary device change costs no
        // P/Invokes and a pre-v28 DLL is never asked for exports it lacks.
        if (_playerRouting.IsDefault) return;

        // The monitor TRIM travels with the count and the channels: without it a
        // device change mid-song put every seat back to unity, i.e. the balance
        // between two guitars vanished with nothing on screen changing — the
        // exact bug the channels themselves shipped.
        WriteRoutingTo(engine, "re-asserted after engine rebuild");
    }

    /// <summary>
    ///     Records the layout the INPUT CONFIGURATION asks for and pushes it,
    ///     unless an override is currently in force.
    ///     <para>
    ///         Called from <c>ApplyAudioConfigurationCore</c> — startup, every
    ///         settings apply, and the watchdog's recovery rebuild all reach it,
    ///         which is why it lives there rather than at a UI call site that a
    ///         fourth entry point could forget. <b>This is the writer the seat
    ///         count never had.</b> Two guitars on inputs 0 and 1 were only ever
    ///         routed per-seat inside a run-scoped override; outside one the engine
    ///         stayed on its one-seat stereo fill, i.e. one guitar hard left and
    ///         the other hard right.
    ///     </para>
    /// </summary>
    internal void SetLiveInputBaseline(LiveInputSeatLayout layout)
    {
        _playerRouting.AdoptBaseline(layout);
        PushRoutingToEngine("input configuration");
    }

    internal void SetLiveInputOverride(LiveInputSeatLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        // Recorded FIRST and unconditionally: an override can arm before the engine
        // exists (or across a failed rebuild), and the state is what makes the
        // routing come back with the next engine either way.
        _playerRouting.AdoptOverride(layout);
        PushRoutingToEngine("override");
    }

    internal void RestoreLiveInputBaseline()
    {
        _playerRouting.ClearOverride();
        PushRoutingToEngine("override ended, back to the input configuration");
    }

    /// <summary>
    ///     The ONE place the engine's per-seat routing is written. Everything
    ///     above only decides WHICH layout is effective; this is what
    ///     <c>dca_engine_set_player_count</c>, the per-seat channels and the
    ///     per-seat trims are reached from, and
    ///     <see cref="ReplayTo" /> is the same write replayed
    ///     onto a rebuilt engine.
    /// </summary>
    private void PushRoutingToEngine(string reason)
    {
        // The chart sound's seat route is resolved against the live seat
        // count, so a layout change re-pushes it and re-reads its availability.
        NotifyChartSeatsIfChanged();

        // A fresh engine already stands on the defaults, so an app that never
        // leaves them costs no P/Invokes and a pre-v28 DLL is never asked for
        // exports it lacks. The latch is what makes the way BACK still push:
        // clearing an override lands on a default layout, and that write is
        // the one that ends the override's routing.
        if (_playerRouting.IsDefault && !_routingAssertedOnce) return;
        _routingAssertedOnce = true;

        var engine = _engine();
        // No engine yet (an override can arm before one exists, and a settings apply
        // runs alongside the bring-up): the STATE carries the layout, and
        // RegisterEngineStateReplays puts it on the next engine.
        if (engine == null) return;
        WriteRoutingTo(engine, reason);
    }

    private void NotifyChartSeatsIfChanged()
    {
        var seats = _playerRouting.PlayerCount;
        if (Interlocked.Exchange(ref _chartSeatCount, seats) == seats) return;
        _chartSeatsChanged();
    }

    /// <summary>The engine write itself, shared by the live push and the rebuild
    /// replay so the two can never drift into writing different surfaces.</summary>
    private void WriteRoutingTo(JuceAudioEngine engine, string reason)
    {
        try
        {
            engine.SetPlayerCount(Math.Clamp(_playerRouting.PlayerCount, 1, DspPlayers.MaxPlayers));
            for (var player = 0; player < _playerRouting.Channels.Count; player++)
                engine.SetPlayerInputChannel(player, _playerRouting.Channels[player]);
            for (var player = 0; player < _playerRouting.MonitorGains.Count; player++)
                engine.SetPlayerMonitorGain(player, _playerRouting.MonitorGains[player]);
            // …and each seat's DROP TUNE (ABI v31), which is the fourth piece of
            // per-seat state that appears in no config. Without it a device
            // change mid-run hands the player back a guitar a whole step out of
            // tune with the song, with nothing on screen changing — the same
            // shape the count, the channels and the trims each shipped with.
            for (var player = 0; player < _playerRouting.PitchShiftSemitones.Count; player++)
            {
                engine.SetInputPitchShiftMode(player, (JuceDropTuneMode)_playerRouting.PitchShiftModes[player]);
                engine.SetInputPitchShift(player, _playerRouting.PitchShiftSemitones[player]);
            }

            _logger?.Info(AppLogCategory.Audio,
                $"Live-input routing ({reason}): {_playerRouting.PlayerCount} rig(s), " +
                $"channels [{string.Join(", ", _playerRouting.Channels)}], " +
                $"monitor gains [{string.Join(", ", _playerRouting.MonitorGains)}], " +
                $"drop tune [{string.Join(", ", _playerRouting.PitchShiftSemitones)}] semis.");
        }
        catch (Exception ex)
        {
            _logger?.Warning(AppLogCategory.Audio,
                $"Writing the live-input routing failed ({reason})", ex);
        }
    }

    internal void SetPlayerInputPitchShift(int player, double semitones)
    {
        if (!DspPlayers.IsValid(player)) return;
        // Down only: the native CSVD shifter clamps a positive shift to 0 and
        // still answers OK, so an upward request would read as applied.
        var clamped = Math.Clamp(semitones, -24.0, 0.0);
        // Recorded FIRST and unconditionally, like the count / channel / trim:
        // this is engine state no config carries, so the record is what brings a
        // drop tune back across a device change, the NAM 48 kHz request or a
        // watchdog recovery. A dropped drop tune is the loudest of the four —
        // the guitar comes back a whole step out of tune with the song, mid-run.
        _playerRouting.RecordPitchShiftSemitones(player, (float)clamped);
        if (player == 0) _seat0PitchShiftChanged(clamped);
        var engine = _engine();
        if (engine == null) return;
        try { engine.SetInputPitchShift(player, (float)clamped); }
        catch (Exception ex)
        {
            _logger?.Warning(AppLogCategory.Audio,
                $"Setting player {player + 1}'s drop tune failed", ex);
        }
    }

    internal void SetPlayerInputPitchShiftMode(int player, int mode)
    {
        if (!DspPlayers.IsValid(player)) return;
        // 0..2 (Tight / Balanced / Smooth). The native export REJECTS anything
        // else, so a wider value here would be a write the engine silently
        // refuses — and this property's old `value == 1 ? 1 : 0` was exactly
        // that for Smooth.
        var clamped = Math.Clamp(mode, 0, 2);
        _playerRouting.RecordPitchShiftMode(player, clamped);
        if (player == 0) _seat0PitchShiftModeChanged(clamped);
        var engine = _engine();
        if (engine == null) return;
        try { engine.SetInputPitchShiftMode(player, (JuceDropTuneMode)clamped); }
        catch (Exception ex)
        {
            _logger?.Warning(AppLogCategory.Audio,
                $"Setting player {player + 1}'s drop-tune mode failed", ex);
        }
    }

    internal int ReadPlayerInputCaptureStream(int player, Span<float> destination, out ulong streamPosition)
    {
        streamPosition = 0;
        var engine = _engine();
        if (engine == null || !DspPlayers.IsValid(player)) return 0;
        try { return engine.ReadInputCaptureStream(player, destination, out streamPosition); }
        catch { return 0; }
    }

    internal int ReadPlayerInputCaptureWindow(int player, float[] destination)
    {
        var engine = _engine();
        if (engine == null || destination.Length == 0 || !DspPlayers.IsValid(player)) return 0;
        // Windowed variant — the seat's own no-cursor read. Deliberately NOT
        // ReadInputCaptureStream: the tuner must not drain the samples
        // a streaming reader may be scoring that same seat from.
        try { return engine.ReadInputCapture(player, destination); }
        catch { return 0; }
    }

    internal bool TryGetPlayerInputCaptureSync(int player, out ulong capturedSamples, out long hostTicks)
    {
        capturedSamples = 0;
        hostTicks = 0;
        var engine = _engine();
        if (engine == null || !DspPlayers.IsValid(player)) return false;
        try { return engine.TryGetInputCaptureSync(player, out capturedSamples, out hostTicks); }
        catch { return false; }
    }

    internal float GetAndResetPlayerInputPeak(int player)
    {
        var engine = _engine();
        if (engine == null || !DspPlayers.IsValid(player)) return 0f;
        try { return engine.GetAndResetPlayerInputPeak(player); }
        catch { return 0f; }
    }
}
