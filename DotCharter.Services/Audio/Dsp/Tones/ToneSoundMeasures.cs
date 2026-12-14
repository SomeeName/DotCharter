namespace DotCharter.Services.Audio.Dsp.Tones;

/// <summary>
///     How a tone sounds on one clip, made from the measures the app already has: level, centroid and the five bands of
///     <see cref="ToneClipSummary" />, and drive (0 clean to 1 heavily driven) from <see cref="ToneDriveMeter" />: how much the
///     tone squeezes the loudness swings of the clip that went in. Used for the game's recording of a tone and for
///     DotCharter's own render of it, so the two compare like for like.
/// </summary>
public sealed record ToneSoundMeasures(double RmsDb, double PeakDb, double CentroidHz, IReadOnlyList<ToneClipBand> Bands, double Drive)
{
    /// <summary>
    ///     Measures a stereo clip that <paramref name="dry" /> went in to make (the same start); a mono clip passes the same
    ///     samples twice. Drive is 0 when the clip changes too little in loudness to tell.
    /// </summary>
    public static ToneSoundMeasures Measure(ReadOnlySpan<float> left, ReadOnlySpan<float> right, int sampleRate, ReadOnlySpan<float> dry)
    {
        var summary = ToneClipSummary.Measure(left, right, sampleRate);
        var mid = new float[left.Length];
        for (var i = 0; i < left.Length; i++) mid[i] = 0.5f * (left[i] + (i < right.Length ? right[i] : left[i]));
        var drive = ToneDriveMeter.Measure(dry, mid, sampleRate) ?? 0;
        return new ToneSoundMeasures(summary.RmsDb, summary.PeakDb, summary.CentroidHz, summary.Bands, drive);
    }

    /// <summary>
    ///     The EQ curve: each band's level against all five together, in dB. Two clips of the same sound at different
    ///     levels have the same curve, so a curve difference is a difference in tone colour, not in loudness.
    /// </summary>
    public IReadOnlyList<ToneClipBand> Curve()
    {
        var total = Bands.Sum(b => Math.Pow(10, b.LevelDb / 10));
        var totalDb = total > 0 ? 10 * Math.Log10(total) : ToneClipSummary.FloorDb;
        return [.. Bands.Select(b => b with { LevelDb = Math.Round(b.LevelDb - totalDb, 2) })];
    }
}
