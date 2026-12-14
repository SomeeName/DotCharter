using JuceSharp;

namespace DotCharter.Tone.Audio.Engine;

/// <summary>
///     The master bus's plain mixer state: the master, input and monitor gains and the three fixed
///     high/low/band-pass filters. None of it is part of <c>JuceEngineConfig</c>, so a fresh engine
///     starts without it; <see cref="JuceAudioPlaybackService" /> replays it from
///     <c>RegisterEngineStateReplays</c> through <see cref="WriteGainsTo" /> and
///     <see cref="WriteFiltersTo" />, the same two writers every live change goes through, so the
///     live push and the rebuild replay cannot drift apart. Reads the engine through a getter.
/// </summary>
internal sealed class MasterBusMixer(Func<JuceAudioEngine?> engine)
{
    private double _volume = 1.0;
    private double _inputVolume = 1.0;
    private double _monitorVolume = 1.0;
    private double _hpFreq, _hpQ = 0.707;
    private double _lpFreq, _lpQ = 0.707;
    private double _bpFreq, _bpQ = 0.707;

    public double Volume
    {
        get => _volume;
        set { _volume = value; Push(WriteGainsTo); }
    }

    public double InputVolume
    {
        get => _inputVolume;
        set { _inputVolume = value; Push(WriteGainsTo); }
    }

    public double MonitorVolume
    {
        get => _monitorVolume;
        set { _monitorVolume = value; Push(WriteGainsTo); }
    }

    public double HighPassFreq
    {
        get => _hpFreq;
        set { _hpFreq = value; Push(WriteFiltersTo); }
    }

    public double HighPassQ
    {
        get => _hpQ;
        set { _hpQ = value; Push(WriteFiltersTo); }
    }

    public double LowPassFreq
    {
        get => _lpFreq;
        set { _lpFreq = value; Push(WriteFiltersTo); }
    }

    public double LowPassQ
    {
        get => _lpQ;
        set { _lpQ = value; Push(WriteFiltersTo); }
    }

    public double BandPassFreq
    {
        get => _bpFreq;
        set { _bpFreq = value; Push(WriteFiltersTo); }
    }

    public double BandPassQ
    {
        get => _bpQ;
        set { _bpQ = value; Push(WriteFiltersTo); }
    }

    private void Push(Action<JuceAudioEngine> write)
    {
        if (engine() is { } e) write(e);
    }

    /// <summary>The master, input and monitor gains: a live change and the rebuild replay both write here.</summary>
    internal void WriteGainsTo(JuceAudioEngine target)
    {
        target.SetInputGain((float)Math.Clamp(_inputVolume, 0.0, 8.0));
        target.SetMonitorGain((float)Math.Clamp(_monitorVolume, 0.0, 4.0));
        target.SetMasterGain((float)Math.Clamp(_volume, 0.0, 4.0));
    }

    /// <summary>The three fixed master filters: a live change and the rebuild replay both write here.</summary>
    internal void WriteFiltersTo(JuceAudioEngine target)
    {
        target.SetHighPass((float)Math.Max(0.0, _hpFreq), (float)Math.Max(0.05, _hpQ));
        target.SetLowPass((float)Math.Max(0.0, _lpFreq), (float)Math.Max(0.05, _lpQ));
        target.SetBandPass((float)Math.Max(0.0, _bpFreq), (float)Math.Max(0.05, _bpQ));
    }
}
