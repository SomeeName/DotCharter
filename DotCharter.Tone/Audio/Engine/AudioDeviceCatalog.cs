// AudioDeviceCatalog: device lists and probing (ASIO + WASAPI), channel counts, the process priority row and the RigConfig -> JuceEngineConfig translation (a collaborator of JuceAudioPlaybackService).
using JuceSharp;
using JuceDriver = JuceSharp.AudioDriver;

namespace DotCharter.Tone.Audio.Engine;

/// <summary>
///     The device side of <see cref="JuceAudioPlaybackService" />: which ASIO and
///     WASAPI devices exist, how many channels each one has, the "Process priority"
///     row, and how a saved <see cref="RigConfig" /> becomes the
///     <see cref="JuceEngineConfig" /> the engine opens.
///     <para>
///         It writes no engine state. The engine comes in as a getter (one volatile
///         read per call, the same read the partial made of <c>_engine</c>), so
///         nothing here needs a rebuild replay, and it takes no lock of the service.
///     </para>
/// </summary>
internal sealed class AudioDeviceCatalog
{
    private readonly IAppLogger? _logger;
    private readonly Func<JuceAudioEngine?> _engine;
    private readonly DeviceChannelCountMemory _channelCountMemory = new();

    public AudioDeviceCatalog(IAppLogger? logger, Func<JuceAudioEngine?> engine)
    {
        _logger = logger;
        _engine = engine;
    }

    /// <summary>The probed ASIO and WASAPI device lists.</summary>
    public DeviceManager DeviceManager { get; private set; } = new();

    /// <summary>
    ///     Puts the process on the class the "Process priority" row asks for —
    ///     the row's only consumer; see <see cref="ProcessPriorityPolicy" /> for
    ///     what it promised and how long it promised it for nothing.
    ///     <para>
    ///         Best-effort by design: a hardened / containerised host can refuse
    ///         the write, and losing a latency optimisation must never cost the
    ///         user their audio device.
    ///     </para>
    /// </summary>
    public void ApplyProcessPriority(bool enableHigh)
    {
        var desired = ProcessPriorityPolicy.DesiredFor(enableHigh);
        try
        {
            using var self = System.Diagnostics.Process.GetCurrentProcess();
            if (!ProcessPriorityPolicy.ShouldApply(self.PriorityClass, desired)) return;
            self.PriorityClass = desired;
            _logger?.Info(AppLogCategory.Audio, $"Process priority set to {desired}.");
        }
        catch (Exception ex)
        {
            _logger?.Warning(AppLogCategory.Audio,
                $"Could not set the process priority to {desired}", ex);
        }
    }

    public void EnsureAsioDevicesProbed()
    {
        var e = _engine();
        if (e == null) return;
        var outs = e.EnumerateOutputDevicesLive()
            .Where(d => d.Driver == JuceDriver.Asio).Select(d => d.Name).ToArray();
        var ins = e.EnumerateInputDevicesLive()
            .Where(d => d.Driver == JuceDriver.Asio).Select(d => d.Name).ToArray();
        DeviceManager = DeviceManager with { AsioOutputDevices = outs, AsioInputDevices = ins };
    }

    public void EnsureWasapiDevicesProbed()
    {
        var e = _engine();
        if (e == null) return;
        var outs = WasapiDeviceLabels.LabelWasapiModes(e.EnumerateOutputDevicesLive()
            .Where(d => d.Driver == JuceDriver.Wasapi));
        var ins = WasapiDeviceLabels.LabelWasapiModes(e.EnumerateInputDevicesLive()
            .Where(d => d.Driver == JuceDriver.Wasapi));
        DeviceManager = DeviceManager with { WasapiOutputDevices = outs, WasapiInputDevices = ins };
    }

    public List<string> GetWasapiOutputDevices()
        => WasapiDeviceLabels.LabelWasapiModes(Outputs().Where(d => d.Driver == JuceDriver.Wasapi)).ToList();

    public List<string> GetAsioDevices()
        => WasapiDeviceLabels.DedupeDeviceNames(Outputs().Where(d => d.Driver == JuceDriver.Asio).Select(d => d.Name)).ToList();

    public List<string> GetWasapiInputDevices()
        => WasapiDeviceLabels.LabelWasapiModes(Inputs().Where(d => d.Driver == JuceDriver.Wasapi)).ToList();

    public List<string> GetAsioInputDevices()
        => WasapiDeviceLabels.DedupeDeviceNames(Inputs().Where(d => d.Driver == JuceDriver.Asio).Select(d => d.Name)).ToList();

    public int GetInputDeviceChannelCount(string driver, string deviceName) =>
        DeviceChannelCounts.Input(_engine(), driver, deviceName);

    public int GetOutputDeviceChannelCount(string driver, string deviceName) =>
        DeviceChannelCounts.Output(_engine(), driver, deviceName);

    public IReadOnlyList<string> GetChannelNames(string driver, string deviceName, bool input) =>
        DeviceChannelCounts.Names(_engine(), driver, deviceName, input);

    /// <summary>
    ///     The engine config a saved <paramref name="config" /> asks for, and the
    ///     input device's channel count it was built against.
    ///     <paramref name="reuseRememberedChannelCounts" /> is the watchdog's
    ///     recovery rebuild: its engine is dead, so it reuses the remembered counts
    ///     instead of a live rescan (see <see cref="ChannelCountForApply" />).
    /// </summary>
    public JuceEngineConfig BuildEngineConfig(RigConfig config, bool reuseRememberedChannelCounts, out int inputCount)
    {
        var driver = config.AudioDriver.Equals("ASIO", StringComparison.OrdinalIgnoreCase)
            ? JuceDriver.Asio
            : JuceDriver.Wasapi;

        var outputDeviceId = EngineConfigPolicy.ResolveOutputDeviceId(config, driver);
        var inputDeviceId = config.EnableInput
            ? EngineConfigPolicy.ResolveInputDeviceId(config, driver)
            : string.Empty;

        // ASIO is single-driver-exclusive on Windows: only one ASIO driver
        // can be active at a time, so the input and output device names MUST
        // refer to the same physical interface. If the user has e.g.
        // output='Focusrite USB ASIO' / input='Focusrite Thunderbolt ASIO'
        // (typical when two interfaces are plugged in and the saved config
        // mixed them), the open will fail with "No such device". Force the
        // input to match the output here so monitoring still works on the
        // same interface; the user can flip them via the settings UI.
        if (driver == JuceDriver.Asio
            && !string.IsNullOrEmpty(outputDeviceId)
            && !string.IsNullOrEmpty(inputDeviceId)
            && !string.Equals(outputDeviceId, inputDeviceId, StringComparison.OrdinalIgnoreCase))
        {
            _logger?.Warning(AppLogCategory.Audio,
                $"ASIO requires the same driver for input and output. " +
                $"Saved input='{inputDeviceId}' differs from output='{outputDeviceId}'. " +
                $"Forcing input to '{outputDeviceId}' for this engine instance.");
            inputDeviceId = outputDeviceId;
        }

        inputCount = ChannelCountForApply(config.AudioDriver, inputDeviceId, input: true, reuseRememberedChannelCounts);
        if (GuitarInputChannels.JackPastDevice(config, inputCount))
            _logger?.Warning(AppLogCategory.Audio, GuitarInputChannels.PastDeviceMessage(config, inputDeviceId, inputCount));

        var outputCount = ChannelCountForApply(config.AudioDriver, outputDeviceId, input: false, reuseRememberedChannelCounts);
        if (OutputChannelPairs.PairPastDevice(config, outputCount))
            _logger?.Warning(AppLogCategory.Audio, OutputChannelPairs.PastDeviceMessage(config, outputDeviceId, outputCount));

        // WASAPI device labels carry an optional " (Exclusive)" / " (Low Latency)"
        // suffix (see LabelWasapiModes). Split it off so OutputDeviceId is the
        // bare JUCE device name and OutputTypeName is the matching
        // AudioIODeviceType ("Windows Audio (Exclusive Mode)" etc.).
        var outputTypeName = string.Empty;
        var inputTypeName = string.Empty;
        if (driver == JuceDriver.Wasapi)
        {
            (outputDeviceId, outputTypeName) = WasapiDeviceLabels.ParseWasapiLabel(outputDeviceId);
            (inputDeviceId, inputTypeName) = WasapiDeviceLabels.ParseWasapiLabel(inputDeviceId);
        }

        return new JuceEngineConfig
        {
            PreferredDriver = driver,
            SampleRate = config.AudioSampleRate,
            BufferFrames = config.AudioBufferFrames,
            OutputChannels = 2,
            // ONE expression, shared with every consumer that has to know how
            // many input channels are open — see LiveInputSeatLayout.OpenInputChannels.
            InputChannels = LiveInputSeatLayout.OpenInputChannels(config),
            OutputChannelMask = OutputChannelPairs.ChannelMask(config, outputCount),
            InputChannelMask = GuitarInputChannels.InputChannelMask(config, inputCount),
            OutputDeviceId = outputDeviceId,
            InputDeviceId = inputDeviceId,
            OutputTypeName = outputTypeName,
            InputTypeName = inputTypeName,
        };
    }

    /// <summary>
    /// A device's channel count for a settings apply. A normal apply asks the
    /// engine (a live enumeration of every driver) and remembers the answer; the
    /// watchdog's recovery rebuild reuses what was remembered, because its engine
    /// is dead and the rescan only costs time. Falls back to asking when
    /// nothing is remembered for that device.
    /// </summary>
    private int ChannelCountForApply(string driver, string deviceName, bool input, bool reuseRemembered)
    {
        if (reuseRemembered && _channelCountMemory.TryRecall(driver, deviceName, input, out var remembered))
            return remembered;
        var count = input
            ? GetInputDeviceChannelCount(driver, deviceName)
            : GetOutputDeviceChannelCount(driver, deviceName);
        _channelCountMemory.Remember(driver, deviceName, input, count);
        return count;
    }

    private IEnumerable<JuceAudioDevice> Outputs() => _engine()?.EnumerateOutputDevicesLive() ?? [];

    private IEnumerable<JuceAudioDevice> Inputs() => _engine()?.EnumerateInputDevicesLive() ?? [];
}
