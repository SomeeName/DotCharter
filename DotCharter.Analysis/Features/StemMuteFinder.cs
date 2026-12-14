namespace DotCharter.Analysis.Features;

/// <summary>
///     How the mute search reads: an onset at least <see cref="MinStrength" /> strong is a hit, and it belongs to a chart
///     note within <see cref="ToleranceMs" />.
/// </summary>
public sealed record StemMuteOptions(double ToleranceMs = StemPlucks.DefaultToleranceMs, float MinStrength = StemPlucks.DefaultMinStrength)
{
    public static StemMuteOptions Default { get; } = new();
}

/// <summary>A chart note for the mute search: when, and whether it is already a fret-hand mute.</summary>
public sealed record StemMuteChartNote(double Ms, bool Muted);

/// <summary>A hit with no stable pitch: when, how strong (1 = the stem's 99th percentile) and the index of the chart note at it, if any.</summary>
public sealed record StemDeadHit(double Ms, float Strength, int? Note);

/// <summary>
///     Muted (dead) notes in a stem: a hit with no stable pitch after it. Pitch is read with YIN at
///     <see cref="ReadAtMs" /> after the hit; a hit is pitched when at least two readings are clear and agree within half a
///     semitone. A noise burst, a click or a hit that dies at once has none. Hints only. Pure.
/// </summary>
public static class StemMuteFinder
{
    /// <summary>When after a hit the pitch is read (each reading spans 40 ms).</summary>
    public static IReadOnlyList<double> ReadAtMs { get; } = [20, 55, 90];

    /// <summary>How clear a YIN reading must be to count (1 - its normalised difference).</summary>
    public const double MinClarity = 0.7;

    /// <summary>The hits from <paramref name="fromMs" /> to <paramref name="toMs" /> with no stable pitch; <paramref name="notes" /> in time order.</summary>
    public static IReadOnlyList<StemDeadHit> Find(StemAnalysis stem, IReadOnlyList<StemMuteChartNote> notes, double fromMs, double toMs, StemMuteOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(stem);
        ArgumentNullException.ThrowIfNull(notes);
        options ??= StemMuteOptions.Default;
        var hits = new List<StemDeadHit>();
        foreach (var onset in stem.Plucks(fromMs, toMs, options.MinStrength))
        {
            if (HasStablePitch(stem, onset.TimeMs)) continue;
            int? nearest = null;
            for (var i = 0; i < notes.Count; i++)
            {
                var distance = Math.Abs(notes[i].Ms - onset.TimeMs);
                if (distance <= options.ToleranceMs && (nearest is not { } n || distance < Math.Abs(notes[n].Ms - onset.TimeMs))) nearest = i;
            }

            hits.Add(new StemDeadHit(onset.TimeMs, onset.Strength, nearest));
        }

        return hits;
    }

    /// <summary>Whether the stem holds a steady pitch right after <paramref name="hitMs" />.</summary>
    public static bool HasStablePitch(StemAnalysis stem, double hitMs)
    {
        ArgumentNullException.ThrowIfNull(stem);
        var readings = ReadAtMs.Select(d => stem.FinePitch(hitMs + d)).Where(r => r is { Clarity: >= MinClarity }).Select(r => r!.Value.Midi).ToList();
        for (var i = 0; i < readings.Count; i++)
        {
            for (var j = i + 1; j < readings.Count; j++)
            {
                if (Math.Abs(readings[i] - readings[j]) <= 0.5) return true;
            }
        }

        return false;
    }
}
