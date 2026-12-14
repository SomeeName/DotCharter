namespace DotCharter.Analysis.Form;

/// <summary>
///     A passage that plays again later: measures <see cref="First" /> to <see cref="First" /> + <see cref="Length" /> - 1
///     sound the same as the run starting at <see cref="SameAs" />. Measures are 0-based here.
/// </summary>
public readonly record struct SongFormRepeat(int First, int SameAs, int Length);

/// <summary>
///     A suggested section start at measure <see cref="Measure" /> (0-based). <see cref="LoudnessChangeDb" /> is the
///     biggest jump in any stem's loudness across it, <see cref="RepeatEdge" /> is true when a repeated passage starts
///     or ends there, and <see cref="Score" /> runs from 0 to 1.
/// </summary>
public readonly record struct SongFormBoundary(int Measure, double Score, double LoudnessChangeDb, bool RepeatEdge);

/// <summary>
///     The song's form from what is already known per measure: each stem's loudness in dB and, per arrangement, a
///     number standing for what that measure plays (0 when it plays nothing; two measures with the same number play
///     the same). Pure arithmetic, no audio and no chart types, so a case is a few arrays.
///     <para>
///         Patterns: measures that play the same in every arrangement get the same pattern number, so the per-measure
///         patterns are the similarity matrix in short form. Repeats: the longest runs of measures whose patterns match
///         another run of the same length further on. Boundaries: a loudness jump between the two measures before and
///         the two after a bar line, and the edges of the longer repeats; of two neighbouring bar lines only the stronger is kept.
///     </para>
/// </summary>
public static class SongFormAnalyzer
{
    /// <summary>Quieter than this counts as silence, so a silent stem does not swing between -90 and -120 dB.</summary>
    public const double SilenceDb = -60;

    /// <summary>A loudness jump this big (dB) scores a full 1 on its own.</summary>
    public const double FullJumpDb = 12;

    /// <summary>The lowest score a boundary needs to be suggested.</summary>
    public const double MinScore = 0.5;

    /// <summary>A repeat this many measures long or longer marks a boundary where it starts and ends.</summary>
    public const int EdgeRepeatLength = 4;

    /// <summary>How many measures on each side of a bar line the loudness is averaged over.</summary>
    private const int Window = 2;

    /// <summary>
    ///     One pattern number per measure: 0 when no arrangement plays anything there, otherwise the same number for
    ///     measures that play the same in every arrangement, numbered from 1 in the order they first appear.
    /// </summary>
    public static int[] Patterns(IReadOnlyList<int[]> content, int measures)
    {
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        var patterns = new int[measures];
        for (var m = 0; m < measures; m++)
        {
            var ids = content.Select(c => m < c.Length ? c[m] : 0).ToArray();
            if (ids.All(id => id == 0)) continue;
            var key = string.Join(',', ids);
            if (!seen.TryGetValue(key, out var pattern)) seen[key] = pattern = seen.Count + 1;
            patterns[m] = pattern;
        }

        return patterns;
    }

    /// <summary>
    ///     Runs of at least <paramref name="minLength" /> measures that play again later, longest first, at most
    ///     <paramref name="max" />. A run that overlaps its own copy is left out (a riff looping in place is not a
    ///     repeat of the form), and so is a run that is only part of a longer one found at the same distance.
    /// </summary>
    public static IReadOnlyList<SongFormRepeat> Repeats(int[] patterns, int minLength = 2, int max = 40)
    {
        var runs = new List<SongFormRepeat>();
        var n = patterns.Length;
        for (var distance = 1; distance < n; distance++)
        {
            var m = 0;
            while (m + distance < n)
            {
                if (!Same(patterns, m, m + distance))
                {
                    m++;
                    continue;
                }

                var start = m;
                while (m + distance < n && Same(patterns, m, m + distance)) m++;
                var length = m - start;
                if (length >= minLength && length <= distance) runs.Add(new SongFormRepeat(start, start + distance, length));
            }
        }

        return [.. runs.OrderByDescending(r => r.Length).ThenBy(r => r.First).ThenBy(r => r.SameAs).Take(max)];
    }

    /// <summary>
    ///     Suggested section starts (0-based measures, never measure 0), in measure order. <paramref name="loudnessDb" />
    ///     holds one array per stem with one dB value per measure; it may be empty when the song has no stems.
    /// </summary>
    public static IReadOnlyList<SongFormBoundary> Boundaries(IReadOnlyList<double[]> loudnessDb, int measures,
        IReadOnlyList<SongFormRepeat> repeats)
    {
        var edges = new HashSet<int>();
        foreach (var r in repeats.Where(r => r.Length >= EdgeRepeatLength))
        {
            edges.Add(r.First);
            edges.Add(r.First + r.Length);
            edges.Add(r.SameAs);
            edges.Add(r.SameAs + r.Length);
        }

        var candidates = new List<SongFormBoundary>();
        for (var m = 1; m < measures; m++)
        {
            var jump = loudnessDb.Select(stem => Jump(stem, m)).DefaultIfEmpty(0).Max();
            var edge = edges.Contains(m);
            var score = Math.Min(1, jump / FullJumpDb + (edge ? MinScore : 0));
            if (score >= MinScore) candidates.Add(new SongFormBoundary(m, Math.Round(score, 3), Math.Round(jump, 1), edge));
        }

        // Strongest first, and a spot right next to one already kept is the same change seen through the window.
        var kept = new List<SongFormBoundary>();
        foreach (var c in candidates.OrderByDescending(c => c.Score).ThenByDescending(c => c.LoudnessChangeDb).ThenBy(c => c.Measure))
        {
            if (kept.All(k => Math.Abs(k.Measure - c.Measure) > 1)) kept.Add(c);
        }

        return [.. kept.OrderBy(k => k.Measure)];
    }

    /// <summary>The loudness in dB of samples whose energy is <paramref name="meanSquare" /> (full scale = 0 dB), floored at silence.</summary>
    public static double Db(double meanSquare) =>
        meanSquare <= 0 ? SilenceDb : Math.Max(SilenceDb, 10 * Math.Log10(meanSquare));

    private static bool Same(int[] patterns, int a, int b) => patterns[a] != 0 && patterns[a] == patterns[b];

    /// <summary>How far the stem's mean loudness moves from the measures before <paramref name="m" /> to the ones from it on.</summary>
    private static double Jump(double[] stem, int m)
    {
        var before = Mean(stem, Math.Max(0, m - Window), m);
        var after = Mean(stem, m, Math.Min(stem.Length, m + Window));
        return before is { } b && after is { } a ? Math.Abs(a - b) : 0;
    }

    private static double? Mean(double[] values, int from, int to) =>
        to > from ? values[from..to].Average(v => Math.Max(SilenceDb, v)) : null;
}
