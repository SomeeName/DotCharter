using JuceSharp;
using JuceDriver = JuceSharp.AudioDriver;

namespace DotCharter.Tone.Audio.Engine;

/// <summary>The playback service's pure engine-config decisions: which saved device a driver opens, the
/// mirror's bare device name, whether a config change can reconfigure in place, and whether the DSP chain
/// holds a neural amp. Stateless; it never touches the engine.</summary>
internal static class EngineConfigPolicy
{
    private const string NeuralAmpModuleTypeId = "namamp";

    /// <summary>
    ///     The BARE JUCE device name the streaming mirror should open, or
    ///     <c>null</c> for "closed".
    ///     <para>
    ///         <b>The mode suffix has to come off here.</b> The mirror dropdown is
    ///         filled from <see cref="JuceAudioPlaybackService.GetWasapiOutputDevices" />, i.e. from
    ///         <c>WasapiDeviceLabels.LabelWasapiModes</c>, so a device JUCE registers under more than
    ///         one WASAPI type reaches the config as
    ///         <c>"Speakers (Realtek) (Exclusive)"</c> — a LABEL, not a device.
    ///         <c>MirrorOutput::open</c> assigns it straight to
    ///         <c>AudioDeviceSetup.outputDeviceName</c>, so the open failed with
    ///         "No such device" and the mirror silently stayed off for exactly the
    ///         users whose interface exposes several modes. The suffix could not
    ///         have meant anything to it either: the mirror always forces the
    ///         shared "Windows Audio" type (ASIO would deadlock against the
    ///         primary engine on the same hardware), so the MODE is the primary
    ///         device's business and only the NAME is the mirror's.
    ///     </para>
    /// </summary>
    internal static string? ResolveMirrorDeviceName(RigConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (!config.EnableStreamingMirror) return null;
        var label = config.StreamingMirrorDeviceName;
        if (string.IsNullOrWhiteSpace(label)) return null;
        var bare = WasapiDeviceLabels.ParseWasapiLabel(label).DeviceName;
        return string.IsNullOrWhiteSpace(bare) ? null : bare;
    }

    internal static string ResolveOutputDeviceId(RigConfig cfg, JuceDriver driver)
    {
        return driver == JuceDriver.Asio
            ? cfg.AsioOutputDeviceName
            : cfg.WasapiOutputDeviceName;
    }

    internal static string ResolveInputDeviceId(RigConfig cfg, JuceDriver driver)
    {
        return driver == JuceDriver.Asio
            ? cfg.AsioInputDeviceName
            : cfg.WasapiInputDeviceName;
    }

    internal static bool ChainHasNeuralAmp(Dsp.IDspChainService chain)
    {
        try
        {
            foreach (var n in chain.GetNodes())
            {
                if (string.Equals(n.ModuleTypeId, NeuralAmpModuleTypeId, StringComparison.Ordinal))
                    return true;
            }
        }
        catch { /* ignored */ }
        return false;
    }

    /// <summary>Copies an engine config with only the sample rate changed — so
    /// <see cref="CanReconfigureInPlace"/> sees a rate-only delta and takes the
    /// in-place <c>engine.Reconfigure</c> path (JuceEngineConfig is init-only and
    /// lives in the submodule, so we can't add a <c>with</c> there).
    /// <para>
    /// <b>Every property must be carried over.</b> A field this forgets shows up
    /// as a delta to <see cref="CanReconfigureInPlace"/>, which turns the NAM
    /// 48 kHz request into a full engine REPLACE the moment anyone drops the
    /// <c>allowReplaceFallback: false</c> guard. Pinned property-by-property by
    /// <c>EngineConfigPolicyTests</c> so a new field on the submodule's config
    /// cannot be missed here.
    /// </para></summary>
    internal static JuceEngineConfig CloneWithSampleRate(JuceEngineConfig c, int sampleRate) => new()
    {
        EnableConsoleLog = c.EnableConsoleLog,
        PreferredDriver = c.PreferredDriver,
        SampleRate = sampleRate,
        BufferFrames = c.BufferFrames,
        OutputChannels = c.OutputChannels,
        InputChannels = c.InputChannels,
        OutputChannelMask = c.OutputChannelMask,
        InputChannelMask = c.InputChannelMask,
        OutputDeviceId = c.OutputDeviceId,
        InputDeviceId = c.InputDeviceId,
        OutputTypeName = c.OutputTypeName,
        InputTypeName = c.InputTypeName,
    };

    internal static bool CanReconfigureInPlace(JuceEngineConfig active, JuceEngineConfig incoming)
    {
        // Anything that touches the driver type, channel layout or channel
        // mask requires JUCE to re-init the AudioIODeviceType from scratch.
        // setAudioDeviceSetup() can change the active device + SR + buffer
        // on the same type, but switching types (WASAPI ↔ ASIO ↔
        // DirectSound) reliably needs a full destroy + create.
        if (active.PreferredDriver != incoming.PreferredDriver) return false;
        if (active.OutputChannels != incoming.OutputChannels) return false;
        if (active.InputChannels != incoming.InputChannels) return false;
        if (active.OutputChannelMask != incoming.OutputChannelMask) return false;
        if (active.InputChannelMask != incoming.InputChannelMask) return false;
        if (!string.Equals(active.OutputTypeName,
                           incoming.OutputTypeName, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!string.Equals(active.InputTypeName,
                           incoming.InputTypeName, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return true;
    }
}
