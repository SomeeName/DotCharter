// MasterBusOutputs: the streaming mirror and the master-bus limiter the app asks for, and their live engine writes (a collaborator of JuceAudioPlaybackService).
using JuceSharp;

namespace DotCharter.Tone.Audio.Engine;

/// <summary>
///     The two master-bus outputs that are NOT part of <see cref="JuceEngineConfig" />:
///     the streaming mirror device and the master-bus limiter. It keeps what was
///     asked for and pushes it at the running engine. A rebuilt engine gets both
///     back from the service's <c>RegisterEngineStateReplays</c>, which reads
///     <see cref="MirrorDeviceName" /> and <see cref="Limiter" />.
///     <para>
///         The engine comes in as a getter (one volatile read per call, the same
///         read the partial made of <c>_engine</c>); it takes no lock of the service.
///     </para>
/// </summary>
internal sealed class MasterBusOutputs
{
    private readonly IAppLogger? _logger;
    private readonly Func<JuceAudioEngine?> _engine;
    private readonly OutputLatencyCache _latencyCache;

    public MasterBusOutputs(IAppLogger? logger, Func<JuceAudioEngine?> engine, OutputLatencyCache latencyCache)
    {
        _logger = logger;
        _engine = engine;
        _latencyCache = latencyCache;
    }

    /// <summary>Streaming-mirror target; null or empty is off. Restored across engine rebuilds.</summary>
    public string? MirrorDeviceName { get; set; }

    /// <summary>
    ///     Master-bus limiter. The engine ships it OFF (ABI v35), so this is the
    ///     app's opt-in, restored across engine rebuilds like the mirror. It starts
    ///     at the shipped defaults so an engine built before the first
    ///     <c>ApplyAudioConfiguration</c> is bounded too.
    /// </summary>
    public MasterLimiterSetting Limiter { get; set; } = MasterLimiterSetting.Default;

    /// <summary>
    ///     A limiter that REPLACES <see cref="Limiter" /> while it is set (the editor's
    ///     Rocksmith mix holds the sum at the game's ceiling), without touching the
    ///     user's own setting: clearing it brings that back. Replayed on rebuild too.
    /// </summary>
    public MasterLimiterSetting? Override { get; set; }

    /// <summary>What the engine runs: <see cref="Override" /> when set, else <see cref="Limiter" />.</summary>
    public MasterLimiterSetting Effective => Override ?? Limiter;

    /// <summary>Sets (or clears, with null) <see cref="Override" /> and pushes it at the running engine.</summary>
    public void SetOverride(MasterLimiterSetting? setting)
    {
        Override = setting;
        ApplyMasterLimiter();
    }

    /// <summary>The limiter's recent deepest gain reduction (positive dB, poll-only native read); 0 with no engine.</summary>
    public float ReductionDb
    {
        get
        {
            try { return _engine()?.MasterLimiterReductionDb ?? 0f; }
            catch (ObjectDisposedException) { return 0f; }
        }
    }

    public void ApplyMirrorDevice()
    {
        var engine = _engine();
        if (engine == null) return;
        var target = MirrorDeviceName;
        try
        {
            if (engine.SetMirrorDevice(target))
            {
                if (!string.IsNullOrEmpty(target))
                    _logger?.Info(AppLogCategory.Audio, $"Streaming mirror enabled. Device='{target}'.");
                else
                    _logger?.Info(AppLogCategory.Audio, "Streaming mirror disabled.");
            }
            else
            {
                _logger?.Warning(AppLogCategory.Audio,
                    $"Failed to open streaming mirror device '{target ?? "<none>"}'. The mirror will stay off.");
            }
        }
        catch (Exception ex)
        {
            _logger?.Error(AppLogCategory.Audio, "Streaming mirror apply threw.", ex);
        }
    }

    /// <summary>
    ///     Push <see cref="Limiter" /> at the running engine.
    ///     <para>
    ///         <b>The latency cache has to be dropped afterwards.</b> The limiter's
    ///         look-ahead delay line is only in the path while the stage is ON, so
    ///         <c>OutputLatencySamples</c> — and with it the service's
    ///         <c>EstimatedOutputLatencyMs</c>, which the 250 Hz position
    ///         tick and both renderers read — MOVES on a toggle (48 samples at
    ///         48 kHz). The cache expires on its own within
    ///         <c>OutputLatencyCache.RefreshInterval</c>, but a second of the
    ///         playhead reading the other engine's latency is exactly the kind of
    ///         drift nobody would trace back to here.
    ///     </para>
    /// </summary>
    public void ApplyMasterLimiter()
    {
        var engine = _engine();
        if (engine == null) return;
        var limiter = Effective;
        try
        {
            engine.SetMasterLimiter(limiter.Enabled, limiter.CeilingDb, limiter.ReleaseMs);
            _latencyCache.Invalidate();
            _logger?.Info(AppLogCategory.Audio, limiter.Enabled
                ? $"Master limiter enabled. ceiling={limiter.CeilingDb:0.##} dBFS, release={limiter.ReleaseMs:0} ms."
                : "Master limiter disabled; the master bus runs unlimited.");
        }
        catch (Exception ex)
        {
            _logger?.Warning(AppLogCategory.Audio,
                "Master limiter apply failed. The bus runs unlimited.", ex);
        }
    }
}
