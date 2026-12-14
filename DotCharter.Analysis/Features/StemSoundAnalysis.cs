namespace DotCharter.Analysis.Features;

/// <summary>
///     Only the sound of a clip: the onsets (the plucks) and the frame-by-frame sound, which is all
///     <see cref="SoundOf" /> reads. It leaves out the pitch track, the attack envelope and the fine copy that a full
///     <see cref="StemAnalysis" /> also builds; the pitch track alone is over half of that work. For audio that is read
///     once for its sound and never cached, such as a tone render that is compared with a stem.
///     Pure and deterministic; <see cref="SoundOf" /> gives the same answer as <see cref="StemAnalysis.SoundOf" /> on the
///     same audio.
/// </summary>
public sealed class StemSoundAnalysis
{
    private StemSoundAnalysis(AudioFeatureAnalyzer features, StemSoundProfile sound)
    {
        Features = features;
        Sound = sound;
    }

    /// <summary>The onset strength and onsets.</summary>
    public AudioFeatureAnalyzer Features { get; }

    /// <summary>The level, brightness, drive and so on per frame.</summary>
    public StemSoundProfile Sound { get; }

    /// <summary>Reads the sound of <paramref name="mono" /> and nothing else.</summary>
    public static StemSoundAnalysis Analyze(ReadOnlySpan<float> mono, int sampleRate, CancellationToken ct = default)
    {
        var features = AudioFeatureAnalyzer.Analyze(mono, sampleRate, ct);
        var sound = StemSoundProfile.Analyze(mono, sampleRate, ct);
        return new StemSoundAnalysis(features, sound);
    }

    /// <summary>The sound summary between two times, with the plucks as heard (as <see cref="StemAnalysis.SoundOf" />).</summary>
    public StemSoundSummary? SoundOf(double fromMs, double toMs) => Summarize(Features, Sound, fromMs, toMs);

    /// <summary>The plucks between two times: the onsets over the whole spectrum at least <paramref name="minStrength" /> strong.</summary>
    internal static IReadOnlyList<AudioOnset> Plucks(AudioFeatureAnalyzer features, double fromMs, double toMs, float minStrength)
    {
        var from = Math.Max(0, fromMs);
        var to = Math.Min(features.DurationMs, toMs);
        return to <= from ? [] : features.Onsets(AudioFeatureBand.All, from, to, minStrength);
    }

    /// <summary>The sound summary between two times, with the plucks from a second before to a second after.</summary>
    internal static StemSoundSummary? Summarize(AudioFeatureAnalyzer features, StemSoundProfile sound, double fromMs, double toMs) =>
        sound.Summarize(fromMs, toMs, Plucks(features, fromMs - 1000, toMs + 1000, StemPlucks.DefaultMinStrength));
}
