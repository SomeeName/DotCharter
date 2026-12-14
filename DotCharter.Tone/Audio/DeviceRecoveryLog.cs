using JuceDriver = JuceSharp.AudioDriver;

namespace DotCharter.Tone.Audio;

/// <summary>
/// The device watchdog's log lines and its safe event raise: the loss, why the
/// device counts as silent, failed attempts, the user's Retry, and the moment
/// the timed retries stop. Kept out of the playback service so it does not grow for text.
/// </summary>
internal static class DeviceRecoveryLog
{
    internal static void Silent(IAppLogger? logger, AudioDeviceSilence why) =>
        logger?.Warning(AppLogCategory.Audio, why == AudioDeviceSilence.CallbackStopped
            ? $"Audio device watchdog: the device is still open but its audio callback has not run for {AudioCallbackSilenceDetector.StoppedMs} ms; " +
              "treating it as stuck and checking the device now."
            : "Audio device watchdog: the engine reported its device closed and no audio callback followed; checking the device now.");

    internal static void Lost(IAppLogger? logger, string desired, JuceDriver driver) =>
        logger?.Warning(AppLogCategory.Audio,
            $"Audio device lost (driver={driver}, output='{desired}'). " +
            "Playback paused; the engine will be restarted automatically when the device returns.");

    internal static void AttemptFailed(IAppLogger? logger, string desired, JuceDriver driver) =>
        logger?.Warning(AppLogCategory.Audio,
            $"Audio device watchdog: engine restart did not land on '{desired}' ({driver}); backing off before the next attempt.");

    internal static void RetryRequested(IAppLogger? logger) =>
        logger?.Info(AppLogCategory.Audio, "Audio device watchdog: the user asked to retry the reconnect.");

    internal static void GaveUp(IAppLogger? logger, string desired, JuceDriver driver) =>
        logger?.Error(AppLogCategory.Audio,
            $"Audio device watchdog: could not reconnect '{desired}' ({driver}) after several attempts. " +
            "Timed retries stopped; replugging the interface or pressing Retry starts the next attempt.");

    /// <summary>Raises a watchdog event; a subscriber that throws is logged, never fatal to the watchdog.</summary>
    internal static void Raise<T>(IAppLogger? logger, EventHandler<T>? handler, object sender, T args, string name)
    {
        try { handler?.Invoke(sender, args); }
        catch (Exception ex)
        {
            logger?.Warning(AppLogCategory.Audio, $"{name} subscriber threw", ex);
        }
    }

    internal static void Raise(IAppLogger? logger, EventHandler? handler, object sender, string name) =>
        Raise<EventArgs>(logger, handler is null ? null : (s, e) => handler(s, e), sender, EventArgs.Empty, name);
}
