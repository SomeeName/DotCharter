namespace DotCharter.Analysis.Features;

/// <summary>
///     Everything the stem checks read from one stem, from one decode: the semitone pitch track (<see cref="Pitch" />),
///     the onsets, which are the plucks (<see cref="Features" />, the same spectral-flux reader as the MCP's audio reads),
///     a decimated copy for fine pitch readings in cents (<see cref="FinePitch" />, <see cref="PitchCurve" />), the frame-by-frame sound for tone
///     placement (<see cref="Sound" />), the level envelope every note's attack is read from (<see cref="Attacks" />: loudness,
///     brightness, sharpness) and, on a drum stem, the kick and snare hits (<see cref="DrumHits" />). Cached as one entry per stem
///     file version and options, so a note check, a pitch probe and a gap search on the same stem decode it once.
///     Pure and deterministic.
/// </summary>
public sealed class StemAnalysis
{
    private readonly float[] _fine;
    private readonly int _fineRate;

    private StemAnalysis(StemPitchTrack pitch, AudioFeatureAnalyzer features, StemSoundProfile sound, StemAttackEnvelope attacks, float[] fine, int fineRate)
    {
        Pitch = pitch;
        Features = features;
        Sound = sound;
        Attacks = attacks;
        _fine = fine;
        _fineRate = fineRate;
    }

    /// <summary>The semitone levels per frame.</summary>
    public StemPitchTrack Pitch { get; }

    /// <summary>The onset strength and onsets.</summary>
    public AudioFeatureAnalyzer Features { get; }

    /// <summary>The level, brightness, drive and so on per frame.</summary>
    public StemSoundProfile Sound { get; }

    /// <summary>The level envelope each note's attack is read from.</summary>
    public StemAttackEnvelope Attacks { get; }

    /// <summary>Reads <paramref name="mono" /> once into every part.</summary>
    public static StemAnalysis Analyze(ReadOnlySpan<float> mono, int sampleRate, StemPitchTrackOptions? options = null, CancellationToken ct = default)
    {
        var pitch = StemPitchTrack.Analyze(mono, sampleRate, options, ct);
        var features = AudioFeatureAnalyzer.Analyze(mono, sampleRate, ct);
        var sound = StemSoundProfile.Analyze(mono, sampleRate, ct);
        ct.ThrowIfCancellationRequested();
        var attacks = StemAttackEnvelope.Build(mono, sampleRate);
        var (fine, rate) = StemFinePitch.Decimate(mono, sampleRate);
        return new StemAnalysis(pitch, features, sound, attacks, fine, rate);
    }

    /// <summary>The plucks between two times: the onsets over the whole spectrum at least <paramref name="minStrength" /> strong.</summary>
    public IReadOnlyList<AudioOnset> Plucks(double fromMs, double toMs, float minStrength = StemPlucks.DefaultMinStrength) =>
        StemSoundAnalysis.Plucks(Features, fromMs, toMs, minStrength);

    /// <summary>The kick and snare hits between two times (<see cref="StemDrumHits.Find" />).</summary>
    public IReadOnlyList<DrumHit> DrumHits(double fromMs, double toMs, float minStrength = StemDrumHits.DefaultMinStrength) =>
        StemDrumHits.Find(Features, Math.Max(0, fromMs), Math.Min(Features.DurationMs, toMs), minStrength);

    /// <summary>The sound summary between two times (<see cref="StemSoundProfile.Summarize" />), with the plucks as heard.</summary>
    public StemSoundSummary? SoundOf(double fromMs, double toMs) => StemSoundAnalysis.Summarize(Features, Sound, fromMs, toMs);

    /// <summary>The fine pitch of the window starting at <paramref name="fromMs" /> (<see cref="StemFinePitch.Measure" />).</summary>
    public StemFineReading? FinePitch(double fromMs, double windowMs = 40) => StemFinePitch.Measure(_fine, _fineRate, fromMs, windowMs);

    /// <summary>
    ///     The pitch every <paramref name="stepMs" /> from <paramref name="fromMs" /> to <paramref name="toMs" />, each a 40 ms
    ///     YIN reading centred on its time, no lower than <paramref name="minMidi" />; readings less clear than
    ///     <paramref name="minClarity" /> are left out.
    /// </summary>
    public List<(double Ms, double Midi)> PitchCurve(double fromMs, double toMs, double stepMs, double minMidi, double minClarity = 0.5)
    {
        var curve = new List<(double Ms, double Midi)>();
        var minHz = StemPitchTrack.Hz(minMidi);
        for (var ms = fromMs; ms <= toMs; ms += stepMs)
        {
            if (StemFinePitch.Measure(_fine, _fineRate, ms - 20, 40, minHz) is { } r && r.Clarity >= minClarity) curve.Add((ms, r.Midi));
        }

        return curve;
    }
}
