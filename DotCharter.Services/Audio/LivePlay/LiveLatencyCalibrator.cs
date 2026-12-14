// LiveLatencyCalibrator: the Live Play judging offset - the loopback calibration session and its clap, the per-device offset and the opt-in refinement from a finished run.

using System.Diagnostics;
using DotCharter.Services.Audio.Calibration;

namespace DotCharter.Services.Audio.LivePlay;

/// <summary>
///     Owns the round-trip latency the judge subtracts from every attack: the measured
///     baseline, the per-device value auto-calibration learns, and the clap calibration
///     session that measures it.
///     <para>
///     THREADING. <see cref="Start" />, <see cref="Cancel" /> and <see cref="UseOffsetForRun" />
///     run on the UI thread under the Live Play session gate; <see cref="Pump" /> and
///     <see cref="OfferOnset" /> run on the detection worker under the same gate. The config
///     writes (<see cref="SaveMeasured" />, <see cref="AutoCalibrateFromRun" />) never run on the worker.
///     </para>
/// </summary>
public sealed class LiveLatencyCalibrator
{
    private readonly IAudioPlaybackService _audio;
    private readonly IConfigurationService _configService;
    private readonly IAppLogger _logger;
    private readonly CalibrationClap _clap;
    private LatencyCalibrationSession? _calibration;
    private double _offsetMs;

    public LiveLatencyCalibrator(IAudioPlaybackService audio, IConfigurationService configService, IAppLogger logger)
    {
        _audio = audio;
        _configService = configService;
        _logger = logger;
        _clap = new CalibrationClap(audio);
        _offsetMs = configService.LoadAppConfig().LivePlayLatencyOffsetMs;
    }

    /// <summary>The offset the judge uses now, in ms.</summary>
    public double OffsetMs => _offsetMs;

    /// <summary>True while a calibration session listens for its claps.</summary>
    public bool IsRunning => _calibration != null;

    /// <summary>Starts a calibration session. Caller holds the session gate.</summary>
    public void Start()
    {
        _calibration = new LatencyCalibrationSession();
        _calibration.Start(Stopwatch.GetTimestamp());
    }

    /// <summary>Drops a running session and its clap. Caller holds the session gate.</summary>
    public void Cancel()
    {
        _calibration?.Cancel();
        _calibration = null;
        _clap.End();
    }

    /// <summary>Silences the clap (the analyzer it was timed against is gone).</summary>
    public void EndClap() => _clap.End();

    /// <summary>Per-device when auto-calibration has learned one for this exact setup,
    /// otherwise the loopback-measured baseline. Read once at run start.</summary>
    public void UseOffsetForRun() => _offsetMs = ResolveLatencyOffset(_configService.LoadAppConfig());

    /// <summary>Worker side: a detected onset the running session may pair with its clap.</summary>
    public void OfferOnset(long hostTicks) => _calibration?.OfferOnset(hostTicks);

    /// <summary>Worker-side calibration drive. Audio emits are engine-safe off
    /// the UI thread; the completion (config save, status text, teardown
    /// decision) is UI work and rides the snapshot as a calibration outcome.</summary>
    public void Pump(LivePlayTickUiState ui)
    {
        if (_calibration is not { } calibration) return;
        var now = Stopwatch.GetTimestamp();

        // Scheduled, timed from when it is audible, at the built-in level (CalibrationClap).
        if (calibration.ShouldEmitClick(now)) _clap.EmitTo(calibration);

        calibration.Advance(now);

        switch (calibration.State)
        {
            case LatencyCalibrationState.Complete when calibration.ResultMs is { } resultMs:
                // The judging offset takes effect immediately (worker state);
                // persisting it is UI-side, in the posted outcome.
                _offsetMs = Math.Round(resultMs, 1);
                _logger.Info(AppLogCategory.Audio,
                    $"Live Play latency calibrated: {_offsetMs:0.0} ms round trip " +
                    $"({calibration.SamplesMs.Count} clicks).");
                _calibration = null; // nulled HERE or the next tick re-fires the outcome
                _clap.End();
                ui.CalibrationFinished = true;
                ui.CalibrationResultMs = _offsetMs;
                break;
            case LatencyCalibrationState.Failed:
                _calibration = null;
                _clap.End();
                ui.CalibrationFinished = true;
                ui.CalibrationResultMs = null;
                break;
        }
    }

    /// <summary>UI side: persists a measured offset as the new baseline.</summary>
    public void SaveMeasured(double ms) =>
        SaveConfig(c =>
        {
            c.LivePlayLatencyOffsetMs = ms;
            // A fresh measurement supersedes whatever this device had LEARNED —
            // otherwise the stale learned value would immediately override the
            // number the player just took the trouble to measure.
            c.LivePlayLatencyOffsetsByDevice.Remove(CurrentDeviceKey(c));
        });

    /// <summary>
    ///     Folds this run's residual timing bias into the judging offset for the current
    ///     device. Opt-in, and heavily guarded — see <see cref="LatencyBiasCalibrator" />
    ///     for why a player who simply drags must not be able to move the goalposts.
    /// </summary>
    public void AutoCalibrateFromRun(LiveTimingReport? timing, double speed)
    {
        var config = _configService.LoadAppConfig();
        if (!config.LivePlayAutoCalibrateTiming) return;

        var decision = LatencyBiasCalibrator.Evaluate(
            _offsetMs, config.LivePlayLatencyOffsetMs, timing, speed);

        if (!decision.Adjusted)
        {
            _logger.Debug(AppLogCategory.Audio, $"Timing auto-calibration skipped: {decision.Reason}.");
            return;
        }

        var key = CurrentDeviceKey(config);
        _offsetMs = decision.NewOffsetMs;
        SaveConfig(c => c.LivePlayLatencyOffsetsByDevice[key] = decision.NewOffsetMs);

        _logger.Info(AppLogCategory.Audio,
            $"Timing auto-calibration: {decision.Reason} (device '{key}').");
    }

    private void SaveConfig(Action<AppConfig> mutate)
    {
        var config = _configService.LoadAppConfig();
        mutate(config);
        _configService.SaveAppConfig(config);
    }

    /// <summary>Identifies the current audio setup, so a learned offset follows the
    /// device it was learned on rather than the app. The drop tuner counts as part of
    /// the setup — it sits in front of the capture ring, so engaging it changes the
    /// true input latency, and a run with it on must not teach ordinary runs.</summary>
    private string CurrentDeviceKey(AppConfig config) => AudioDeviceKey.From(
        config.AudioDriver,
        config.AudioDriver == "ASIO" ? config.AsioInputDeviceName : config.WasapiInputDeviceName,
        config.AudioDriver == "ASIO" ? config.AsioOutputDeviceName : config.WasapiOutputDeviceName,
        _audio.ActiveSampleRate,
        _audio.ActualBufferFrames,
        (int)Math.Round(_audio.InputPitchShiftSemitones),
        _audio.InputPitchShiftMode);

    /// <summary>The offset to judge with: this device's auto-refined value when one
    /// exists, otherwise the loopback-measured baseline.</summary>
    private double ResolveLatencyOffset(AppConfig config) =>
        config.LivePlayAutoCalibrateTiming &&
        config.LivePlayLatencyOffsetsByDevice.TryGetValue(CurrentDeviceKey(config), out var learned)
            ? learned
            : config.LivePlayLatencyOffsetMs;
}
