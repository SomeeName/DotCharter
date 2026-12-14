using DotCharter.Tone.Audio.Engine;

namespace DotCharter.Tone.Audio.Midi;

/// <summary>
///     The chart MIDI preview's edge: each playhead tick hands the chart to the preview scan and sends what
///     it decides into the MIDI route, on the engine's render clock when the instrument lives in the engine; a
///     pause, stop or seek flushes what still rings. The scan is <see cref="ChartMidiPreview" />, the sink is
///     <see cref="ChartMidiRoute" />. Gets the route, the preview, the engine host, the plug-in host (the instrument's
///     latency and where it lives), the transport (the render anchor and the speed) and the MIDI offset; never the
///     playback service.
/// </summary>
internal sealed class ChartMidiPlayback
{
    private readonly ChartMidiRoute _midiRoute;
    private readonly ChartMidiPreview _midiPreview;
    private readonly AudioEngineHost _host;
    private readonly PluginHost _plugins;
    private readonly TransportClock _transport;
    private readonly Func<double> _midiOffsetMs;
    private readonly IAppLogger? _logger;

    internal ChartMidiPlayback(ChartMidiRoute midiRoute, ChartMidiPreview midiPreview, AudioEngineHost host,
        PluginHost plugins, TransportClock transport, Func<double> midiOffsetMs, IAppLogger? logger)
    {
        _midiRoute = midiRoute;
        _midiPreview = midiPreview;
        _host = host;
        _plugins = plugins;
        _transport = transport;
        _midiOffsetMs = midiOffsetMs;
        _logger = logger;
    }

    // Every voice off + All Sound Off on all 16 channels, and every NoteOn still
    // parked in the engine for a future frame answered with a NoteOff
    // (MidiPreviewScheduler.Flush). Called from Pause/Stop/SeekTo so the
    // instrument VST doesn't ring out after the user hits pause or scrubs the
    // playhead. resumeAtRawMs is where the transport continues (a seek target)
    // on the RAW axis, so a note exactly there still sounds.
    public void FlushActiveNotes(double? resumeAtRawMs = null)
        => _midiRoute.FlushActiveNotes(resumeAtRawMs + AxisShiftMs(_plugins.InstrumentLatencyMs, _midiOffsetMs()));

    /// <summary>
    ///     How far the MIDI axis runs ahead of the RAW playhead: the instrument's own latency (its note fires that
    ///     much early and the plug-in delays it back) minus the user's MIDI offset.
    /// </summary>
    internal static double AxisShiftMs(double instrumentLatencyMs, double midiOffsetMs) => instrumentLatencyMs - midiOffsetMs;

    // The chart preview's scan, pricing and scheduler live in ChartMidiPreview;
    // this keeps the sink, the engine and the render anchor.
    public void UpdateNotes(double rawPlayheadMs, IList<GuitarNote> activeChartNotes,
        IList<Chord> activeChartChords, Arrangement currentArrangement, double bpm, IList<BeatMarker> beats,
        IList<HandShape>? handShapes = null)
    {
        IMidiOutput midi;
        lock (_midiRoute.Gate) { midi = _midiRoute.SinkLocked; }
        if (midi is null or NullMidiOutput || !midi.IsOpen) return;

        // The RAW axis (see IAudioPlaybackService.UpdateMidiNotes): the song time
        // the engine is writing INTO the output, so a note leaves in the block
        // that carries its song audio. The instrument latency is ADDED, which fires
        // the note that much EARLY — the plugin then delays its own output by
        // exactly that, so the sound still lands on the raw block carrying the
        // song audio for the note.
        var axisShiftMs = AxisShiftMs(_plugins.InstrumentLatencyMs, _midiOffsetMs());
        var nowMs = rawPlayheadMs + axisShiftMs;

        // SAMPLE-ACCURATE for an instrument inside the engine: each
        // event is placed on the engine's render clock (dca_engine_send_midi_at,
        // ABI v34) a short lookahead ahead, instead of "now" from this ~4 ms
        // timer, which was late by up to a buffer plus a tick and jittered note
        // to note. That holds for the out-of-process SANDBOX too (bridge v3):
        // the engine parks a scheduled event until its block
        // and the shared mapping carries its sample offset to the child.
        // Only WinMM / GS Wavetable stays IMMEDIATE — a device outside the
        // engine, with no render clock to place anything on.
        var renderEngine = _host.Current;
        var legato = _midiPreview.PrepareScan(activeChartNotes, activeChartChords, currentArrangement, beats);
        var capo = currentArrangement.Capo;

        try
        {
            lock (_midiRoute.Gate)
            {
                // The sink was swapped (instrument attach/detach) since it was read:
                // the swap flushed, and the next tick starts on the new sink.
                if (!ReferenceEquals(midi, _midiRoute.SinkLocked) || !ReferenceEquals(renderEngine, _host.Current)) return;

                MidiRenderAnchor? anchor = null;
                if (MidiPreviewScheduler.SchedulesOnRenderClock(_plugins.HasInProcessInstrument, _plugins.SandboxInstrumentLoaded, midi)
                    && renderEngine is { } engine && _transport.TryReadRenderAnchor(engine, out var frame, out var rawAtFrameMs))
                {
                    var sr = engine.SampleRate;
                    if (sr > 0)
                    {
                        nowMs = rawAtFrameMs + axisShiftMs;
                        anchor = new MidiRenderAnchor(frame, sr);
                    }
                }

                _midiPreview.Tick(midi, nowMs, _transport.PlaybackSpeed, anchor, activeChartNotes, activeChartChords, capo, bpm,
                    beats, handShapes, legato);
            }
        }
        catch (Exception ex) { _logger?.Error(AppLogCategory.Audio, "MIDI update failed.", ex); }
    }
}
