using System.Diagnostics;
using DotCharter.Services.Audio.LivePlay;

namespace DotCharter.Services.Audio.Calibration;

/// <summary>
///     The reference clap a latency calibration plays, and its level. The clap goes
///     out on the sample-accurate scheduled path and the session times the round
///     trip from when it is audible; the trigger-now fallback (one output latency
///     early) is used only until the render clock is up. From the first clap until
///     <see cref="End" /> the clap plays at the built-in level, so a low clap volume
///     cannot hide the echo; <see cref="End" /> gives the user's level back.
/// </summary>
public sealed class CalibrationClap(IAudioPlaybackService audio)
{
    private IDisposable? _fullLevel;

    /// <summary>True while the clap is held at the built-in level.</summary>
    public bool IsHoldingFullLevel => _fullLevel != null;

    /// <summary>Plays one clap and tells <paramref name="session" /> when it is audible.</summary>
    public void EmitTo(LatencyCalibrationSession session)
    {
        _fullLevel ??= audio.HoldFullClapLevel();
        if (audio.TryScheduleCalibrationClap(out var audibleTicks))
        {
            session.NotifyClickEmitted(audibleTicks);
            return;
        }

        audio.PlayClap();
        session.NotifyClickEmitted(Stopwatch.GetTimestamp());
    }

    /// <summary>Gives the clap the user's level back; safe to call when nothing is held.</summary>
    public void End()
    {
        _fullLevel?.Dispose();
        _fullLevel = null;
    }
}
