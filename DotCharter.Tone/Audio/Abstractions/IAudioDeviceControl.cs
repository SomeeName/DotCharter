using DotCharter.Tone.Audio.Engine;
using DotCharter.Tone.Audio.Midi;

namespace DotCharter.Tone.Audio.Abstractions;

/// <summary>
///     The audio device: which drivers and devices exist, what the open one
///     runs at (sample rate, buffer, latency), the latency offsets the user
///     calibrates, applying a new configuration — and whether the device is
///     still there. One of the focused seams <see cref="IAudioPlaybackService" />
///     is made of (docs/agents/services/audio-engine.md, "Focused interfaces for
///     view models").
///     <para>
///         <b>Health lives here, not in an interface of its own.</b> The draft
///         plan had a separate <c>IPlaybackHealth</c>; every caller that reads
///         the device-lost state also reads the device's rate and buffer
///         (<c>StatusBarViewModel</c>, <c>DiagnosticsViewModel</c>), so the split
///         bought nothing but a second constructor parameter.
///     </para>
///     <para>
///         <b>Threading.</b> <see cref="DeviceLost" />,
///         <see cref="DeviceReconnected" /> and
///         <see cref="DeviceBufferFramesChanged" /> may arrive on any thread (the
///         device watchdog's timer, an engine rebuild) — marshal before touching
///         UI state. <see cref="ApplyAudioConfiguration" />,
///         the two probes and <see cref="TryOpenAsioControlPanel" /> may rebuild or
///         stop the engine and are slow — never call them on a hot path.
///     </para>
/// </summary>
public interface IAudioDeviceControl
{
    double AudioDelayMs { get; set; }
    double EstimatedOutputLatencyMs { get; }
    double MeasuredOutputLatencyMs { get; }
    int ActiveSampleRate { get; }
    int ActualBufferFrames { get; }
    double MidiOffsetMs { get; set; }
    bool IsDeviceLost { get; }

    /// <summary>Audio dropout bursts the health monitor has detected since the engine started (0 when
    /// nothing is monitored). The status rail shows its full audio readout while this keeps rising.</summary>
    long DropoutCount => 0;

    /// <summary>
    ///     The audio callback's load, measured INSIDE the callback by the native
    ///     engine (<c>dca_engine_get_callback_load</c>, ABI v46): what the rig's
    ///     CPU readout shows. False when no engine is running, or the
    ///     implementation has no callback to measure — the readout then says so
    ///     instead of printing a number nothing computed. Two atomic loads; safe
    ///     to poll from the UI thread.
    /// </summary>
    bool TryGetCallbackLoad(out AudioCallbackLoad load)
    {
        load = default;
        return false;
    }

    event EventHandler<int>? DeviceBufferFramesChanged;
    event EventHandler? DeviceLost;
    event EventHandler<AudioDeviceReconnectedEventArgs>? DeviceReconnected;

    /// <summary>
    ///     True after the device watchdog gave up reconnecting a lost device on its own
    ///    : the user is asked to replug it and can press Retry.
    /// </summary>
    bool IsDeviceRecoveryGaveUp => false;

    /// <summary>Raised once when the watchdog gives up its timed reconnect attempts. Any thread.</summary>
    event EventHandler? DeviceRecoveryGaveUp
    {
        add { }
        remove { }
    }

    /// <summary>
    ///     The USB device behind the configured output device, for the "Restart audio device"
    ///     fallback (<see cref="AudioDeviceRestartPlan" />). Null when none or several match.
    /// </summary>
    Task<PnpAudioDevice?> FindRestartableDeviceAsync() => Task.FromResult<PnpAudioDevice?>(null);

    /// <summary>Restarts that USB device through one Windows admin prompt. Only on the user's click.</summary>
    Task<bool> RestartDeviceAsync(PnpAudioDevice device) => Task.FromResult(false);

    /// <summary>Asks the watchdog to try reconnecting the lost device now. Returns at once.</summary>
    void RetryDeviceRecovery()
    {
    }

    void ApplyAudioConfiguration(RigConfig config);

    /// <summary>
    ///     Sets the master-bus limiter on the running engine at once, with no device
    ///     restart. The service keeps the value and replays it on every engine rebuild.
    /// </summary>
    void SetMasterLimiter(MasterLimiterSetting setting);

    /// <summary>
    ///     A limiter that replaces the user's one until it is cleared with null (the
    ///     editor's Rocksmith mix). The user's setting is kept untouched; both are
    ///     replayed on every engine rebuild.
    /// </summary>
    void SetMasterLimiterOverride(MasterLimiterSetting? setting)
    {
    }

    /// <summary>The master limiter's recent deepest gain reduction in positive dB; 0 while idle or off.</summary>
    float MasterLimiterReductionDb => 0f;
    void EnsureAsioDevicesProbed(RigConfig config);
    void EnsureWasapiDevicesProbed(RigConfig config);

    /// <summary>
    /// Stops the engine, opens the native ASIO control panel for the
    /// configured device, then restarts the engine.
    /// </summary>
    bool TryOpenAsioControlPanel(IntPtr parentWindowHandle, out string? error);

    List<string> GetWasapiOutputDevices();
    List<string> GetAsioDevices();
    List<string> GetWasapiInputDevices();
    List<string> GetAsioInputDevices();

    /// <summary>
    ///     How many input JACKS the named capture device exposes
    ///     (<c>MaxInputChannels</c> from the live enumeration), or 0 when the
    ///     engine is down or the device is not found. Feeds the guitar-input jack
    ///     pickers (<see cref="GuitarInputChannels.JackOptions" />); a 0 makes
    ///     them fall back to a generic list rather than to nothing.
    /// </summary>
    int GetInputDeviceChannelCount(string driver, string deviceName);

    /// <summary>
    ///     How many OUTPUT channels the named playback device exposes
    ///     (<c>MaxOutputChannels</c> from the live enumeration), or 0 when the
    ///     engine is down or the device is not found. Feeds the output-pair
    ///     pickers (<see cref="OutputChannelPairs.PairOptions" />) and the engine
    ///     config's past-the-device fallback; a 0 makes the picker fall back to a
    ///     generic list and leaves the mask alone.
    /// </summary>
    int GetOutputDeviceChannelCount(string driver, string deviceName);

    /// <summary>
    ///     The driver's names for the named playback device's outputs, entry i
    ///     naming output i, or an empty list when that device is not the OPEN one
    ///     (only an open device can be asked without opening it), the engine is
    ///     down or the driver gives none. A message-thread round trip, so call it
    ///     off the UI thread. Labels the output-pair rows (<see cref="ChannelNames" />).
    /// </summary>
    IReadOnlyList<string> GetOutputChannelNames(string driver, string deviceName);

    /// <summary>The input twin of <see cref="GetOutputChannelNames" />: the names
    /// of the capture device's jacks, for the guitar-input pickers.</summary>
    IReadOnlyList<string> GetInputChannelNames(string driver, string deviceName);

    /// <summary>
    ///     The MIDI output ports, row 0 the MIDI Mapper at device index -1. A live
    ///     winmm enumeration, so call it off the UI thread; on the seam so a test
    ///     never round-trips the machine's real MIDI drivers.
    /// </summary>
    IReadOnlyList<MidiOutputDeviceInfo> GetMidiOutputDevices();
}
