using JuceSharp;

namespace DotCharter.Tone.Audio;

/// <summary>
///     Keeps a device reopen that never returns from the driver from holding the audio service and
///     the app's exit. A reopen started a quarter second after an ASIO driver reset once sat in the
///     driver for good: the watchdog stayed busy, the dispose waited on it, the closed app never
///     exited and its native memory grew to 80 GB.
///     <list type="bullet">
///         <item>The reopen waits until the device has been seen back on
///         <see cref="ReplugSettleProbes" /> probes in a row, about two seconds.</item>
///         <item><see cref="Run" /> gives the reopen its own background thread and
///         <see cref="ReopenBudget" />. On expiry the reopen is abandoned: the thread stays
///         parked in the driver and keeps the config gate, recovery stops for the session (every
///         later device call needs the same native message thread), and the dispose leaves the
///         engine alone.</item>
///         <item><see cref="NativeCallLeftRunning" /> tells the app's shutdown to end the process
///         rather than walk teardown that can wait on that thread.</item>
///     </list>
/// </summary>
internal sealed class DeviceReopenGuard(IAppLogger? logger)
{
    /// <summary>Consecutive one-second probes that must see the device back before the reopen.</summary>
    internal const int ReplugSettleProbes = 3;

    /// <summary>How long the watchdog waits for the native reopen before it gives up on it.</summary>
    internal static readonly TimeSpan ReopenBudget = TimeSpan.FromSeconds(15);

    private volatile bool _abandoned;
    private volatile bool _watchdogStuck;

    /// <summary>A reopen did not come back; no device call may be tried again this session.</summary>
    public bool ReopenAbandoned => _abandoned;

    /// <summary>The dispose found a native call still running (an abandoned reopen, or a watchdog
    /// tick that did not finish in time).</summary>
    public bool NativeCallLeftRunning => _abandoned || _watchdogStuck;

    /// <summary>Runs <paramref name="reopen" /> with <see cref="ReopenBudget" />.</summary>
    public JuceDeviceReopenResult Run(Func<JuceDeviceReopenResult> reopen)
    {
        var call = BoundedNativeCall.Run(reopen, ReopenBudget, "Audio device reopen");
        if (call.Completed) return call.Result;
        MarkAbandoned();
        return JuceDeviceReopenResult.NotOpened;
    }

    public void MarkAbandoned()
    {
        _abandoned = true;
        logger?.Error(AppLogCategory.Audio,
            $"Audio device watchdog: the audio driver did not finish reopening the device within {ReopenBudget.TotalSeconds:0} s. "
            + "Audio stays off until DotCharter is restarted; unplug and replug the interface, then restart DotCharter.");
    }

    /// <summary>How long the dispose waits for a running watchdog tick; settable for tests.</summary>
    internal TimeSpan WatchdogDrainBudget { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Bounded wait for an in-flight watchdog tick to leave its handler
    /// (<paramref name="busy" /> back at 0). <c>Timer.Stop()</c>/<c>Dispose()</c> only stops
    /// FUTURE ticks; a recovery already running walks the full engine-rebuild path, so the
    /// dispose has to see the tick finish before it destroys the engine. Returns false when the
    /// budget expires (a wedged native probe); the caller proceeds anyway, because the
    /// <c>IsDisposing</c> bails in <c>ReplaceEngineGated</c> keep a late tick from publishing an
    /// engine regardless.
    /// </summary>
    public bool WaitForIdle(Func<int> busy, TimeSpan budget)
    {
        var deadline = Environment.TickCount64 + (long)budget.TotalMilliseconds;
        while (busy() != 0)
        {
            if (Environment.TickCount64 >= deadline)
            {
                logger?.Warning(AppLogCategory.Audio,
                    $"Audio device watchdog still busy after {budget.TotalSeconds:0.#} s at dispose; continuing.");
                return false;
            }
            Thread.Sleep(5);
        }
        return true;
    }

    /// <summary>The dispose's wait for the watchdog tick ran out.</summary>
    public void MarkWatchdogStuck() => _watchdogStuck = true;

    /// <summary>Destroying the engine needs the native message thread the stuck call holds, so the
    /// dispose leaves it; the process exit reclaims it.</summary>
    public void LogEngineLeftAlive() =>
        logger?.Warning(AppLogCategory.Audio,
            "Audio engine left alive at dispose: a device call is still stuck in the driver, and destroying the engine "
            + "would wait on the same native thread. The process exit reclaims it.");
}
