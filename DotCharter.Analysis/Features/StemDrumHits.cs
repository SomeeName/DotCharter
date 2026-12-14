namespace DotCharter.Analysis.Features;

/// <summary>Which drum a hit is: the kick (low band) or the snare (mid band, with no kick under it).</summary>
public enum DrumHitKind
{
    Kick,
    Snare
}

/// <summary>One kick or snare hit on a drum stem.</summary>
public readonly record struct DrumHit(double TimeMs, DrumHitKind Kind, float Strength);

/// <summary>
///     Kick and snare hits read off a drum stem's onsets (<see cref="AudioFeatureAnalyzer" />): a low-band onset (under
///     150 Hz) alone is a kick, a mid-band onset (150 Hz to 2 kHz) alone is a snare. Each drum also reaches the other
///     band (a kick's beater click, a snare's body), so when both bands rise within <see cref="SameHitMs" /> the band
///     that rises harder (each band's strength is scaled to its own loudest onsets) names the drum. Hi-hats and cymbals
///     live above 5 kHz and are left out. Pure and deterministic.
/// </summary>
public static class StemDrumHits
{
    /// <summary>The weakest onset (of its band's 99th-percentile strength) that counts as a hit.</summary>
    public const float DefaultMinStrength = 0.3f;

    /// <summary>How close a mid-band onset may sit to a kick and still be that kick.</summary>
    public const double SameHitMs = 25;

    /// <summary>The hits from <paramref name="fromMs" /> to <paramref name="toMs" />, in time order.</summary>
    public static IReadOnlyList<DrumHit> Find(AudioFeatureAnalyzer features, double fromMs, double toMs, float minStrength = DefaultMinStrength)
    {
        if (toMs <= fromMs) return [];
        var lows = features.Onsets(AudioFeatureBand.Low, fromMs, toMs, minStrength);
        var mids = features.Onsets(AudioFeatureBand.Mid, fromMs, toMs, minStrength);
        var hits = new List<DrumHit>();
        foreach (var low in lows)
        {
            var mid = mids.FirstOrDefault(m => Math.Abs(m.TimeMs - low.TimeMs) <= SameHitMs);
            hits.Add(mid.Strength > low.Strength ? new DrumHit(mid.TimeMs, DrumHitKind.Snare, mid.Strength) : new DrumHit(low.TimeMs, DrumHitKind.Kick, low.Strength));
        }

        foreach (var mid in mids)
        {
            if (!lows.Any(l => Math.Abs(l.TimeMs - mid.TimeMs) <= SameHitMs)) hits.Add(new DrumHit(mid.TimeMs, DrumHitKind.Snare, mid.Strength));
        }

        hits.Sort((a, b) => a.TimeMs.CompareTo(b.TimeMs));
        return hits;
    }
}
