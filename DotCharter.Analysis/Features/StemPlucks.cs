namespace DotCharter.Analysis.Features;

/// <summary>The median offset of the plucks matched to chart notes in one stretch of the song (pluck minus note, ms).</summary>
public sealed record StemDriftWindow(double FromMs, double ToMs, int Plucks, double MedianOffsetMs);

/// <summary>
///     Chart notes against the stem's plucks: the pluck that belongs to a note, and how the offsets move along the song,
///     which shows a beat map that drifts. Pure.
/// </summary>
public static class StemPlucks
{
    /// <summary>How far from a note its pluck may be, by default.</summary>
    public const double DefaultToleranceMs = 70;

    /// <summary>
    ///     How strong an onset must be to count as a pluck (1 = the stem's 99th percentile). A held low note's partials
    ///     beat in the onset reader's short window and read as onsets of about 0.3 every few tens of ms (measured on a
    ///     synthetic E2), which must not count as plucks.
    /// </summary>
    public const float DefaultMinStrength = 0.5f;

    /// <summary>How long one drift stretch is.</summary>
    public const double DriftWindowMs = 40_000;

    /// <summary>The onset nearest <paramref name="noteMs" /> within <paramref name="toleranceMs" />, or null. The onsets are in time order.</summary>
    public static AudioOnset? Nearest(IReadOnlyList<AudioOnset> onsets, double noteMs, double toleranceMs = DefaultToleranceMs)
    {
        AudioOnset? best = null;
        foreach (var onset in onsets)
        {
            var distance = Math.Abs(onset.TimeMs - noteMs);
            if (distance > toleranceMs) continue;
            if (best is not { } b || distance < Math.Abs(b.TimeMs - noteMs)) best = onset;
        }

        return best;
    }

    /// <summary>The median offset per <see cref="DriftWindowMs" /> stretch, from each matched note's time and its pluck's offset.</summary>
    public static IReadOnlyList<StemDriftWindow> Drift(IEnumerable<(double NoteMs, double OffsetMs)> matched, double windowMs = DriftWindowMs)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(windowMs);
        return
        [
            .. matched.GroupBy(m => (int)Math.Floor(m.NoteMs / windowMs))
                .OrderBy(g => g.Key)
                .Select(g => new StemDriftWindow(g.Key * windowMs, (g.Key + 1) * windowMs, g.Count(), Median([.. g.Select(m => m.OffsetMs)])))
        ];
    }

    private static double Median(List<double> values)
    {
        values.Sort();
        var mid = values.Count / 2;
        return values.Count % 2 == 1 ? values[mid] : (values[mid - 1] + values[mid]) / 2;
    }
}
