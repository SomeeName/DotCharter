namespace DotCharter.Tone.Audio.Abstractions;

/// <summary>
///     What a disposed audio service left behind in native code. A device reopen once wedged inside
///     an ASIO driver on the native message thread; the dispose gave up waiting for it and left the
///     engine alive. Every later call that needs that thread would wait forever, so the app's
///     shutdown reads this and ends the process instead of walking the rest of its teardown.
/// </summary>
public interface INativeTeardownOutcome
{
    /// <summary>True when the dispose gave up on a native call that was still running.</summary>
    bool TeardownLeftNativeCallRunning { get; }
}
