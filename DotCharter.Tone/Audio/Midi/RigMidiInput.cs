using JuceSharp;

namespace DotCharter.Tone.Audio.Midi;

/// <summary>
///     The rig's MIDI control input: the chosen device, the open input, its last error and the generation
///     that tells a late message from a closed input apart. The input belongs to the engine, so it opens, closes and
///     re-opens under the playback gate, and an engine rebuild re-opens the remembered device
///     (<see cref="RestoreLocked" />). Gets the gate, the engine and a "being torn down?" question; never the
///     playback service.
/// </summary>
internal sealed class RigMidiInput : IRigMidiInputSource
{
    private readonly object _gate;
    private readonly Func<JuceAudioEngine?> _engine;
    private readonly Func<bool> _isDisposing;

    private JuceMidiInput? _rigMidiInput;
    private string? _rigMidiDeviceName;
    private string? _rigMidiInputError;
    private int _rigMidiGeneration;

    internal RigMidiInput(object gate, Func<JuceAudioEngine?> engine, Func<bool> isDisposing)
    {
        _gate = gate;
        _engine = engine;
        _isDisposing = isDisposing;
    }

    public event Action<int, int, int, int>? RigMidiControlReceived;
    public event Action<int, int, int>? RigMidiProgramReceived;
    public event Action<int, int, int, int>? RigMidiNoteReceived;
    public int RigMidiInputGeneration => Volatile.Read(ref _rigMidiGeneration);
    public bool RigMidiInputConnected => Volatile.Read(ref _rigMidiInput) is not null;
    public event Action? RigMidiInputStatusChanged;
    public string? RigMidiInputError { get { lock (_gate) return _rigMidiInputError; } }

    /// <summary>Tells the subscribers the input may have changed (the engine rebuild, after its re-open).</summary>
    public void RaiseStatusChanged() => RigMidiInputStatusChanged?.Invoke();

    public IReadOnlyList<string> GetRigMidiInputs()
    {
        try { return JuceAudioEngine.EnumerateMidiInputs(); }
        catch (Exception ex)
        {
            lock (_gate) _rigMidiInputError = ex.Message;
            RigMidiInputStatusChanged?.Invoke();
            return [];
        }
    }

    public bool SelectRigMidiInput(string? deviceName)
    {
        bool opened;
        lock (_gate)
        {
            if (_isDisposing()) return false;
            _rigMidiDeviceName = string.IsNullOrWhiteSpace(deviceName) ? null : deviceName;
            opened = RestoreLocked(_engine());
        }
        RigMidiInputStatusChanged?.Invoke();
        return opened;
    }

    public void CloseLocked()
    {
        Interlocked.Increment(ref _rigMidiGeneration);
        var input = _rigMidiInput;
        _rigMidiInput = null;
        input?.Dispose();
    }

    public bool RestoreLocked(JuceAudioEngine? engine)
    {
        try
        {
            CloseLocked();
            _rigMidiInputError = null;
            if (_rigMidiDeviceName is null) return true;
            if (engine is null) return false; // selection is replayed when the engine starts
            var devices = JuceAudioEngine.EnumerateMidiInputs();
            var index = devices.ToList().FindIndex(n => string.Equals(n, _rigMidiDeviceName, StringComparison.Ordinal));
            if (index < 0)
            {
                _rigMidiInputError = "MIDI input device is unavailable.";
                return false;
            }
            var generation = Volatile.Read(ref _rigMidiGeneration);
            _rigMidiInput = engine.OpenMidiInput(index, message =>
            {
                // This is the MIDI thread. Subscribers enqueue bounded control updates;
                // they must never acquire the engine gate or touch UI controls here.
                if (generation != Volatile.Read(ref _rigMidiGeneration)) return;
                if (RigMidiControlMessage.TryDecode(message.Data, out var channel, out var controller, out var value))
                    RigMidiControlReceived?.Invoke(generation, channel, controller, value);
                else if (RigMidiProgramMessage.TryDecode(message.Data, out var pcChannel, out var program))
                    RigMidiProgramReceived?.Invoke(generation, pcChannel, program);
                else if (RigMidiNoteMessage.TryDecode(message.Data, out var noteChannel, out var note, out var velocity))
                    RigMidiNoteReceived?.Invoke(generation, noteChannel, note, velocity);
            });
            return true;
        }
        catch (Exception ex)
        {
            _rigMidiInputError = ex.Message;
            return false;
        }
    }
}
