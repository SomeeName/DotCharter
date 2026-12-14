// DeviceRateRequests: the in-place sample-rate requests a neural amp and the external process insert make, one shot per engine for the neural amp (a collaborator of JuceAudioPlaybackService).
using JuceSharp;

namespace DotCharter.Tone.Audio.Engine;

/// <summary>The service's in-place engine config apply, with its replace fallback switchable.</summary>
internal delegate void EngineConfigApply(JuceEngineConfig cfg, bool allowReplaceFallback);

/// <summary>
///     The two device-rate requests the playback service makes on its own:
///     48 kHz when a neural amp joins the chain, and the ring rate of an external
///     process insert. Both reconfigure the device IN PLACE (never a teardown,
///     never persisted to <see cref="RigConfig" />) and both run under the
///     service's engine-config gate, which is handed in, so the lock order and
///     scope are the service's own. It writes no engine state of its own: the
///     rate lives in the engine config the service applies.
///     <para>
///         48 kHz-for-neural-amp policy. NAM/AIDA-X captures are 48 kHz-native.
///         <b>This is an OPTIMIZATION, not a correctness requirement.</b> `namamp`
///         resamples around the capture itself (windowed-sinc, flat within
///         0.005 dB 20 Hz-16 kHz, ~1.4 ms round trip at 44.1 kHz), so a device
///         that refuses 48 kHz still HEARS the amp — the request just buys back
///         that 1.4 ms and the converter's CPU by letting the capture run at the
///         device rate. Failure is inaudible. Do NOT delete the request to
///         "simplify": zero added latency is still the better outcome when the
///         device can give it, and this path is source-pinned by
///         EngineConfigPolicyTests for the v0.17.1 teardown bug.
///     </para>
/// </summary>
internal sealed class DeviceRateRequests
{
    private const int NeuralAmpSampleRate = 48000;

    private readonly object _engineConfigGate;
    private readonly IAppLogger? _logger;
    private readonly Func<bool> _isDisposing;
    private readonly Func<JuceAudioEngine?> _engine;
    private readonly Func<JuceEngineConfig?> _activeEngineConfig;
    private readonly Func<int> _activeSampleRate;
    private readonly Func<Dsp.IDspChainService?> _dspChain;
    private readonly EngineConfigApply _applyEngineConfig;
    private readonly Action _beginConfigApply;
    private readonly Action _endConfigApply;

    // Reset on every engine (re)create so a fresh device gets exactly one 48 kHz
    // attempt; prevents fighting a device physically stuck at 44.1 kHz.
    // Written from three threads under three different (or no) locks: the
    // NodesChanged handler, the rate-request worker, and ReplaceEngineGated
    // under _gate. volatile so the one-shot guard is actually observed.
    private volatile bool _neuralRateAttempted;

    public DeviceRateRequests(object engineConfigGate, IAppLogger? logger, Func<bool> isDisposing,
        Func<JuceAudioEngine?> engine, Func<JuceEngineConfig?> activeEngineConfig, Func<int> activeSampleRate,
        Func<Dsp.IDspChainService?> dspChain, EngineConfigApply applyEngineConfig,
        Action beginConfigApply, Action endConfigApply)
    {
        _engineConfigGate = engineConfigGate;
        _logger = logger;
        _isDisposing = isDisposing;
        _engine = engine;
        _activeEngineConfig = activeEngineConfig;
        _activeSampleRate = activeSampleRate;
        _dspChain = dspChain;
        _applyEngineConfig = applyEngineConfig;
        _beginConfigApply = beginConfigApply;
        _endConfigApply = endConfigApply;
    }

    /// <summary>A new engine was created: it gets its own one 48 kHz attempt.</summary>
    public void ForgetNeuralRateAttempt() => _neuralRateAttempted = false;

    /// <summary>Chain-composition changed. If a neural-amp (namamp) node is now
    /// present and the device isn't at 48 kHz, request 48 kHz off the UI thread
    /// (an in-place reconfigure can spend 100 ms+ on the device). Throw-free.</summary>
    public void OnDspNodesChanged()
    {
        // Cheap synchronous gate first so the common case (no namamp / already at
        // 48 kHz / already attempted) never spawns a task.
        try
        {
            if (_isDisposing()) return;
            var chain = _dspChain();
            var engine = _engine();
            if (chain == null || engine == null) return;
            if (_neuralRateAttempted) return;
            if (_activeSampleRate() == NeuralAmpSampleRate) { _neuralRateAttempted = true; return; }
            if (!EngineConfigPolicy.ChainHasNeuralAmp(chain)) return;
        }
        catch { return; }

        _ = Task.Run(RequestNeuralAmpSampleRate);
    }

    /// <summary>Best-effort in-place request for the 48 kHz device rate the NAM
    /// models are native to. Serialized (one attempt per engine), never tears the
    /// engine down, never persists to RigConfig, and swallows any failure so a
    /// device that refuses 48 kHz just keeps running at its current rate — where,
    /// the module resamples around the capture rather than bypassing,
    /// so the only cost of a refusal is ~1.4 ms of latency and the converter's
    /// CPU.</summary>
    private void RequestNeuralAmpSampleRate()
    {
        lock (_engineConfigGate)
        {
            try
            {
                if (_isDisposing() || _neuralRateAttempted) return;
                var engine = _engine();
                var active = _activeEngineConfig();
                if (engine == null || active == null) return;
                if (_activeSampleRate() == NeuralAmpSampleRate) { _neuralRateAttempted = true; return; }
                var chain = _dspChain();
                if (chain == null || !EngineConfigPolicy.ChainHasNeuralAmp(chain)) return;

                _neuralRateAttempted = true; // one shot per engine, even if the device refuses
                _logger?.Info(AppLogCategory.Audio,
                    $"Neural-amp (namamp) node present; requesting {NeuralAmpSampleRate} Hz device rate " +
                    $"(engine currently at {_activeSampleRate()} Hz). NAM captures are 48 kHz-native.");

                var cfg = EngineConfigPolicy.CloneWithSampleRate(active, NeuralAmpSampleRate);
                // Cooperate with the device watchdog exactly like a settings apply.
                _beginConfigApply();
                // allowReplaceFallback: false is what makes the "never tears the
                // engine down" promise above actually true. A device pinned to
                // 44.1 kHz (WASAPI exclusive, or an ASIO panel setting) makes
                // Reconfigure throw, and the default fallback answers that by
                // destroying and rebuilding the engine — killing playback,
                // dropping the stems and reloading every VST, because the user
                // added a NAM pedal. ReplaceEngineGated also clears
                // _neuralRateAttempted, so the rebuilt (still-44.1 kHz) engine
                // would do it all again on the next pedal add or remove.
                try { _applyEngineConfig(cfg, allowReplaceFallback: false); }
                finally { _endConfigApply(); }

                if (_activeSampleRate() != NeuralAmpSampleRate)
                {
                    _logger?.Info(AppLogCategory.Audio,
                        $"Device did not honor the {NeuralAmpSampleRate} Hz request (still {_activeSampleRate()} Hz); " +
                        "the neural amp will resample around the capture instead (~1.4 ms extra latency). " +
                        "Select a 48 kHz-capable device / mode in Audio settings to avoid it.");
                }
            }
            catch (Exception ex)
            {
                _logger?.Warning(AppLogCategory.Audio,
                    "48 kHz request for neural amp failed (non-fatal)", ex);
            }
        }
    }

    /// <summary>The external process insert's ring rate (ABI v47): the native side does
    /// not convert, so an insert whose ring runs at another rate than the device asks for
    /// that rate IN PLACE, exactly like the neural-amp request (never a teardown, never
    /// persisted to RigConfig, serialized on the same gate). True when the device now
    /// runs at <paramref name="sampleRate" />; a device that cannot is logged and the
    /// insert's open stays refused with the reason. Never call it under the service's <c>_gate</c>.</summary>
    public bool RequestExternalInsertSampleRate(int sampleRate)
    {
        lock (_engineConfigGate)
        {
            try
            {
                if (_isDisposing() || sampleRate <= 0) return false;
                var active = _activeEngineConfig();
                if (_engine() == null || active == null) return false;
                if (_activeSampleRate() == sampleRate) return true;
                _logger?.Info(AppLogCategory.Audio,
                    $"External process insert: requesting {sampleRate} Hz device rate (engine currently at {_activeSampleRate()} Hz).");
                _beginConfigApply();
                try { _applyEngineConfig(EngineConfigPolicy.CloneWithSampleRate(active, sampleRate), allowReplaceFallback: false); }
                finally { _endConfigApply(); }
                if (_activeSampleRate() == sampleRate) return true;
                _logger?.Warning(AppLogCategory.Audio,
                    $"Device did not honor the {sampleRate} Hz request for the external process insert (still {_activeSampleRate()} Hz). " +
                    "Select a device / mode that runs at that rate in Audio settings.");
                return false;
            }
            catch (Exception ex)
            {
                _logger?.Warning(AppLogCategory.Audio, $"{sampleRate} Hz request for the external process insert failed", ex);
                return false;
            }
        }
    }
}
