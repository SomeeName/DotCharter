namespace DotCharter.Services.Editing.Validation.Harmony;

/// <summary>
///     A key: its tonic pitch class, major or minor, and how well the notes fit it (the correlation the estimate found,
///     from -1 to 1).
/// </summary>
public readonly record struct MusicalKey(int Tonic, bool Minor, double Score)
{
    // Steps above the tonic each mode accepts: the scale itself plus the notes rock and blues borrow so often that
    // flagging them would bury the real slips. Major: the blue third and the flat seventh. Minor: the blue fifth, the
    // Dorian sixth and the leading tone (harmonic and melodic minor).
    private const int MajorSteps = (1 << 0) | (1 << 2) | (1 << 4) | (1 << 5) | (1 << 7) | (1 << 9) | (1 << 11)
                                   | (1 << 3) | (1 << 10);

    private const int MinorSteps = (1 << 0) | (1 << 2) | (1 << 3) | (1 << 5) | (1 << 7) | (1 << 8) | (1 << 10)
                                   | (1 << 6) | (1 << 9) | (1 << 11);

    /// <summary>Whether <paramref name="pitchClass" /> belongs to the key (its scale or a common borrowed note).</summary>
    public bool Allows(int pitchClass) => ((Minor ? MinorSteps : MajorSteps) & (1 << PitchClasses.Of(pitchClass - Tonic))) != 0;

    public bool SameKey(MusicalKey other) => Tonic == other.Tonic && Minor == other.Minor;
}

/// <summary>
///     Krumhansl-Kessler key finding: correlate a pitch-class profile (how long each pitch class sounds) with the 24
///     rotated major and minor key profiles and keep the best.
/// </summary>
public static class KeyEstimator
{
    private static readonly double[] MajorProfile = [6.35, 2.23, 3.48, 2.33, 4.38, 4.09, 2.52, 5.19, 2.39, 3.66, 2.29, 2.88];
    private static readonly double[] MinorProfile = [6.33, 2.68, 3.52, 5.38, 2.60, 3.53, 2.54, 4.75, 3.98, 2.69, 3.34, 3.17];

    /// <summary>The best-fitting key of a 12-bin <paramref name="weights" /> profile, or null when nothing sounds.</summary>
    public static MusicalKey? Best(IReadOnlyList<double> weights)
    {
        if (weights.Sum() <= 0) return null;
        MusicalKey? best = null;
        for (var tonic = 0; tonic < 12; tonic++)
        {
            foreach (var minor in (bool[])[false, true])
            {
                var score = Score(weights, tonic, minor);
                if (best is null || score > best.Value.Score) best = new MusicalKey(tonic, minor, score);
            }
        }

        return best;
    }

    /// <summary>The Pearson correlation of <paramref name="weights" /> with the profile of one key.</summary>
    public static double Score(IReadOnlyList<double> weights, int tonic, bool minor)
    {
        var profile = minor ? MinorProfile : MajorProfile;
        var meanW = weights.Average();
        var meanP = profile.Average();
        double num = 0, dw = 0, dp = 0;
        for (var pc = 0; pc < 12; pc++)
        {
            var w = weights[pc] - meanW;
            var p = profile[PitchClasses.Of(pc - tonic)] - meanP;
            num += w * p;
            dw += w * w;
            dp += p * p;
        }

        return dw <= 0 || dp <= 0 ? 0 : num / Math.Sqrt(dw * dp);
    }
}
