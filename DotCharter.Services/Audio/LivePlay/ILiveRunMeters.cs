// ILiveRunMeters: what a Live Play run asks of the performance-stake meters (rock meter, crowd meter, fail mark).

namespace DotCharter.Services.Audio.LivePlay;

/// <summary>
///     The rock and crowd meters as the run and its worker tick see them. The worker feeds
///     verdicts and samples the meters for the tick snapshot; the run opens and closes them.
///     Implemented by the app's meters view model, which keeps the bound HUD values.
/// </summary>
public interface ILiveRunMeters
{
    /// <summary>True once the rock meter failed this run.</summary>
    bool RunFailed { get; }

    /// <summary>Hands the meters the session gate their arm/disarm door takes, and the playhead of the active run.</summary>
    void BindSession(object sessionGate, Func<double?> activeRunPlayheadMs);

    /// <summary>A new run may fail on its own account.</summary>
    void BeginRun();

    void DisarmRockMeter();

    void DisarmCrowdMeter();

    void OnVerdict(LivePlayVerdict verdict, int streak, double detectedAtMs);

    void OnTechniqueDowngrade(int streakAtCredit, double nowMs);

    void PumpRockMeter(double playheadMs, bool isPlaying);

    bool TrySampleRockEnergy(double playheadMs, out double energy);

    bool TrySampleCrowdValue(double playheadMs, out double value);
}
