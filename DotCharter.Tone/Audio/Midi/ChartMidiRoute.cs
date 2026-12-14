using JuceSharp;

namespace DotCharter.Tone.Audio.Midi;

/// <summary>
///     Where the chart's MIDI goes: the open sink (a WinMM device, the engine's instrument bus, or nothing),
///     the WinMM device the user picked, the GM program and the one-time instrument channel set-up. Every sink
///     swap happens under <see cref="Gate" />, so a preview tick that read the old sink sees the swap and skips.
///     It gets the chart preview it flushes, a way to the engine for the RPN burst, and two questions: whether
///     an instrument plug-in holds the route, and whether the service is being torn down.
/// </summary>
internal sealed class ChartMidiRoute(ChartMidiPreview preview, Func<JuceAudioEngine?> engine,
    Func<bool> instrumentHoldsRoute, Func<bool> isDisposing, IAppLogger? logger)
{
    private IMidiOutput _sink = new NullMidiOutput();

    private int _deviceIndex = int.MinValue; // sentinel for "not yet configured"

    private int _program = -1;

    private bool _channelsSetup;

    /// <summary>Taken for every sink read or swap. Lock order: the playback gate first, then this.</summary>
    public object Gate { get; } = new();

    /// <summary>The open sink. The caller holds <see cref="Gate" />.</summary>
    public IMidiOutput SinkLocked => _sink;

    /// <summary>True once a WinMM device was chosen (the mapper counts).</summary>
    public bool HasDevice => _deviceIndex != int.MinValue;

    /// <summary>The WinMM index to open for <paramref name="config"/>: the saved name wins over the
    /// saved index (indices shift when devices come and go), and a missing device falls back to
    /// the mapper with a logged reason.</summary>
    public int ResolveDeviceIndex(RigConfig config)
    {
        if (!WinMMMidiOutput.IsSupported) return config.MidiOutputDevice;
        var resolution = MidiDeviceResolver.Resolve(
            config.MidiOutputDevice, config.MidiOutputDeviceName, WinMMMidiOutput.EnumerateDevices());
        if (resolution.FallbackReason is { } reason) logger?.Warning(AppLogCategory.Audio, reason);
        return resolution.Index;
    }

    public void ApplyDevice(int deviceIndex)
    {
        if (!WinMMMidiOutput.IsSupported) return;
        lock (Gate)
        {
            _deviceIndex = deviceIndex;
            // While an internal VSTi is attached (in-proc or in the sandbox
            // child), MIDI is routed there; don't tear it down — just
            // remember the desired WinMM index for when it is detached.
            if (instrumentHoldsRoute()) return;
            if (_sink is WinMMMidiOutput existing && existing.IsOpen && existing.DeviceIndex == deviceIndex)
                return;
            try { _sink.Dispose(); } catch { /* ignored */ }
            _sink = new NullMidiOutput();
            try
            {
                var sink = new WinMMMidiOutput(deviceIndex);
                sink.Open();
                _sink = sink;
                logger?.Info(AppLogCategory.Audio, $"MIDI output opened (device index={deviceIndex}).");
                if (_program >= 0)
                {
                    try { _sink.ProgramChange(0, _program); _sink.ChannelVolume(0, 100); } catch { /* ignored */ }
                }
            }
            catch (Exception ex)
            {
                logger?.Warning(AppLogCategory.Audio, $"Failed to open MIDI output device {deviceIndex}", ex);
            }
        }
    }

    /// <summary>Switch MIDI route back to the configured WinMM device - unless we
    /// are tearing down the service entirely (avoid opening winmm right
    /// before the engine destroy that may also close it).</summary>
    public void ReturnToDevice()
    {
        if (!isDisposing() && _deviceIndex != int.MinValue)
            ApplyDevice(_deviceIndex);
    }

    /// <summary>Routes chart MIDI to the engine's internal instrument bus (an in-process VSTi, or the
    /// sandbox child through the native shared-memory bridge).</summary>
    public void BindInstrumentBus(JuceAudioEngine target)
    {
        lock (Gate)
        {
            try { _sink.Dispose(); } catch { /* ignored */ }
            var sink = new JuceInstrumentMidiOutput(target);
            sink.Open();
            _sink = sink;
            _channelsSetup = false;
            SetupInstrumentChannelsLocked(sink);
            if (_program >= 0)
                try { _sink.ProgramChange(0, _program); _sink.ChannelVolume(0, 100); } catch { /* ignored */ }
        }
    }

    /// <summary>A new instrument is attaching: its channels need the set-up burst again and the
    /// preview's per-channel notes belong to the old one.</summary>
    public void ForgetInstrumentChannels()
    {
        _channelsSetup = false;
        lock (Gate) { preview.ForgetChannelNotes(); }
    }

    /// <summary>
    ///     Flush stuck notes through the VSTi route, then *atomically swap*
    ///     the MIDI sink to a NullMidiOutput BEFORE the plugin is torn down.
    ///     Otherwise any in-flight UpdateMidiNotes / AllSoundOff on another
    ///     thread would call into the now-unloaded plugin handle and AV.
    /// </summary>
    public void ReleaseToNull()
    {
        _channelsSetup = false;
        try
        {
            lock (Gate)
            {
                preview.Flush(_sink);

                // Swap sink *before* the plugin is unloaded so subsequent
                // MIDI traffic is a no-op rather than a use-after-free.
                var oldSink = _sink;
                _sink = new NullMidiOutput();
                try { oldSink.Dispose(); } catch { /* ignored */ }
            }
        }
        catch { /* ignored */ }
    }

    // Send the per-channel init burst that Ample Guitar / general GM
    // instruments expect: program change (clean electric guitar), CC7
    // volume 127, RPN pitch-bend range 12 semitones. Called under Gate.
    private void SetupInstrumentChannelsLocked(IMidiOutput sink)
    {
        if (_channelsSetup) return;
        _channelsSetup = true;
        for (var ch = 0; ch < 16; ch++)
        {
            try
            {
                sink.ProgramChange(ch, 27);   // GM 28 - electric guitar (clean)
                sink.ChannelVolume(ch, 127);
                // RPN: Pitch Bend Range = 12 semitones.
                engine()?.SendMidi((byte)(0xB0 | ch), 101, 0);
                engine()?.SendMidi((byte)(0xB0 | ch), 100, 0);
                engine()?.SendMidi((byte)(0xB0 | ch), 6, 12);
            }
            catch { /* ignored */ }
        }
    }

    public void SetProgram(int program)
    {
        _program = program;
        try
        {
            lock (Gate)
            {
                _sink.ProgramChange(0, Math.Clamp(program, 0, 127));
                _sink.ChannelVolume(0, 100);
            }
        }
        catch (Exception ex) { logger?.Error(AppLogCategory.Audio, "MIDI ProgramChange failed.", ex); }
    }

    // Every voice off + All Sound Off on all 16 channels, and every NoteOn still
    // parked in the engine for a future frame answered with a NoteOff
    // (MidiPreviewScheduler.Flush). Called from Pause/Stop/SeekTo so the
    // instrument VST doesn't ring out after the user hits pause or scrubs the
    // playhead. resumeAtMs is where the transport continues, already on the
    // preview's axis, so a note exactly there still sounds.
    public void FlushActiveNotes(double? resumeAtMs)
    {
        try
        {
            lock (Gate) FlushActiveNotesLocked(resumeAtMs);
        }
        catch { /* ignored */ }
    }

    /// <summary>The engine is about to be replaced: flush, then forget the scheduler's engine-bound state.
    /// The caller holds <see cref="Gate" />.</summary>
    public void ResetForEngineLocked()
    {
        try { FlushActiveNotesLocked(null); } catch { /* ignored */ }
        preview.ResetForEngine();
    }

    private void FlushActiveNotesLocked(double? resumeAtMs) =>
        preview.Flush(_sink is null or NullMidiOutput ? null : _sink, resumeAtMs);

    /// <summary>Closes the sink for good (service teardown).</summary>
    public void Close()
    {
        lock (Gate)
        {
            try { _sink.Dispose(); } catch { /* ignored */ }
            _sink = new NullMidiOutput();
        }
    }
}
