using JuceSharp;

namespace DotCharter.Tone.Audio;

/// <summary>Which way a replug recovery got the audio back.</summary>
internal enum DeviceRecoveryPath
{
    /// <summary>Neither way worked. The watchdog backs off and tries again later.</summary>
    Failed,

    /// <summary>The same engine reopened its device. Sources, stems and plug-ins stayed loaded.</summary>
    ReopenedInPlace,

    /// <summary>The reopen did not work, so a new engine was built from the saved settings.</summary>
    Replaced,
}

/// <summary>
/// The order a replug recovery tries things in. First the engine reopens
/// its own device, which keeps everything loaded and is quick. Only when that
/// fails, the driver opens a different device than the one asked for, or the
/// device opens but the audio callback never runs, is the whole engine
/// replaced, which reloads the song, the stems and the plug-ins.
/// <para>
/// Pure: each step is passed in, so the order is tested without a device.
/// </para>
/// </summary>
internal static class DeviceRecoveryAttempt
{
    /// <summary>
    /// Runs the recovery. <paramref name="isRecovered"/> must check that the
    /// audio callback really runs on the desired device: an open device alone is
    /// not enough, because a driver can open an interface that is still missing.
    /// It is not asked after a reopen that landed on another device: that is
    /// never a recovery, whatever the saved settings say.
    /// A reopen that throws counts as a failed reopen and is handed to
    /// <paramref name="onReopenFailed"/>; a replace that throws is left to the caller.
    /// </summary>
    internal static DeviceRecoveryPath Run(
        Func<JuceDeviceReopenResult> tryReopenInPlace,
        Func<bool> isRecovered,
        Action replaceEngine,
        Action<Exception?> onReopenFailed)
    {
        Exception? error = null;
        var result = JuceDeviceReopenResult.NotOpened;
        try { result = tryReopenInPlace(); }
        catch (Exception ex) { error = ex; }

        if (result == JuceDeviceReopenResult.Reopened && isRecovered()) return DeviceRecoveryPath.ReopenedInPlace;

        onReopenFailed(error);
        replaceEngine();
        return isRecovered() ? DeviceRecoveryPath.Replaced : DeviceRecoveryPath.Failed;
    }
}
