using DotCharter.Analysis.Features;
using DotCharter.Tone.Audio.Dsp.Spectrum;

namespace DotCharter.Services.Audio.Dsp.Tones;

/// <summary>One frequency band of a <see cref="ToneClipSummary" />: its name, its edges and its level.</summary>
public sealed record ToneClipBand(string Name, double FromHz, double ToHz, double LevelDb);

/// <summary>
///     A few numbers that describe a rendered clip, so an AI app can compare two tones without decoding the WAV files:
///     the level (RMS and peak, dBFS), the spectral centroid (where the sound's weight sits; higher is brighter) and
///     the level of five broad bands.
/// </summary>
public sealed record ToneClipSummary(double RmsDb, double PeakDb, double CentroidHz, IReadOnlyList<ToneClipBand> Bands)
{
    /// <summary>What a silent clip reads, in dB.</summary>
    public const double FloorDb = -120;

    // The same bands the stem sound profile reads, so a clip and a stem compare band by band.
    private static readonly IReadOnlyList<(string Name, double FromHz, double ToHz)> BandEdges = StemSoundProfile.Bands;

    /// <summary>Measures <paramref name="left" /> and <paramref name="right" /> at <paramref name="sampleRate" />.</summary>
    public static ToneClipSummary Measure(ReadOnlySpan<float> left, ReadOnlySpan<float> right, int sampleRate)
    {
        var sum = 0.0;
        var peak = 0f;
        var mid = new float[left.Length];
        for (var i = 0; i < left.Length; i++)
        {
            var l = left[i];
            var r = i < right.Length ? right[i] : l;
            sum += l * (double)l + r * (double)r;
            peak = MathF.Max(peak, MathF.Max(MathF.Abs(l), MathF.Abs(r)));
            mid[i] = 0.5f * (l + r);
        }

        var rms = left.Length == 0 ? 0 : Math.Sqrt(sum / (2.0 * left.Length));
        var power = MagnitudeSpectrum.PowerBins(mid);
        var binHz = (double)sampleRate / MagnitudeSpectrum.FrameSize;
        var weighted = 0.0;
        var total = 0.0;
        var bandPower = new double[BandEdges.Count];
        // The centroid weighs each bin by its magnitude (the usual definition); the bands add up power.
        for (var k = 1; k < power.Length; k++)
        {
            var hz = k * binHz;
            var magnitude = Math.Sqrt(power[k]);
            weighted += hz * magnitude;
            total += magnitude;
            for (var b = 0; b < BandEdges.Count; b++)
            {
                if (hz >= BandEdges[b].FromHz && hz < BandEdges[b].ToHz) bandPower[b] += power[k];
            }
        }

        var bands = BandEdges.Select((e, b) => new ToneClipBand(e.Name, e.FromHz, e.ToHz, Db(bandPower[b], 10))).ToList();
        return new ToneClipSummary(Db(rms, 20), Db(peak, 20), total > 0 ? Math.Round(weighted / total, 1) : 0, bands);
    }

    private static double Db(double value, double factor) =>
        value > 0 ? Math.Round(Math.Max(FloorDb, factor * Math.Log10(value)), 2) : FloorDb;
}
