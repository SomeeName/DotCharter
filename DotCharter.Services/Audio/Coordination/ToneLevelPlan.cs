using DotCharter.Tone.Audio.Dsp.Loudness;

namespace DotCharter.Services.Audio.Coordination;

/// <summary>One tone to level: its key, its Rocksmith Volume (dB) and its chain's measured loudness.</summary>
public sealed record ToneLevelInput(string Key, float VolumeDb, ToneLoudness Loudness);

/// <summary>
///     One tone's row of a <see cref="ToneLevelPlan" />. <see cref="LevelLufs" /> is where the tone plays in the game
///     with its Volume (the chain's loudness plus <see cref="RsToneLoudnessPolicy.InGameIntentDb" />); the suggestion
///     moves the Volume so the tone lands on the song's median level, within the Volume range the game plays.
/// </summary>
public sealed record ToneLevelRow(
    string Key,
    double ChainLufs,
    double PeakDbfs,
    double? TruePeakDbtp,
    float VolumeDb,
    double LevelLufs,
    double ChangeDb,
    float SuggestedVolumeDb,
    double LevelAfterLufs);

/// <summary>
///     How loud each of a song's tones plays and the Volume change per tone that levels them. Pure: the
///     loudness comes in measured (the offline render of <see cref="CalibrationPhrase" />, the same reading the
///     app's own tone levelling uses), so the sums are testable without an engine.
///     <para>
///         <b>The model</b> is the game's, measured in the game and kept in <see cref="RsToneLoudnessPolicy" />: Volume
///         works inverted, 1 dB per dB (more negative is louder), between
///         <see cref="RsToneLoudnessPolicy.InGameLoudestVolumeDb" /> and
///         <see cref="RsToneLoudnessPolicy.InGameQuietestVolumeDb" />. The target is the median level of the tones, so
///         levelling moves the outliers rather than the whole song.
///     </para>
/// </summary>
public sealed record ToneLevelPlan(IReadOnlyList<ToneLevelRow> Tones, double SpreadDb, double SpreadAfterDb, double TargetLufs)
{
    /// <summary>A Volume step finer than this is left alone (dB).</summary>
    public const double MinChangeDb = 0.1;

    /// <summary>The plan for <paramref name="tones" />. Tones whose chain rendered silence are left out.</summary>
    public static ToneLevelPlan For(IReadOnlyList<ToneLevelInput> tones)
    {
        ArgumentNullException.ThrowIfNull(tones);
        var measured = tones.Where(t => t.Loudness.IsMeasured).ToList();
        if (measured.Count == 0) return new ToneLevelPlan([], 0, 0, double.NaN);

        var levels = measured.Select(t => Level(t.Loudness.Lufs, t.VolumeDb)).ToList();
        var sorted = levels.Order().ToList();
        var target = sorted.Count % 2 == 1 ? sorted[sorted.Count / 2] : 0.5 * (sorted[sorted.Count / 2 - 1] + sorted[sorted.Count / 2]);

        var rows = new List<ToneLevelRow>();
        for (var i = 0; i < measured.Count; i++)
        {
            var t = measured[i];
            var change = target - levels[i];
            var volume = Math.Abs(change) < MinChangeDb
                ? t.VolumeDb
                : MathF.Round(Math.Clamp(Played(t.VolumeDb) - (float)change, RsToneLoudnessPolicy.InGameLoudestVolumeDb,
                    RsToneLoudnessPolicy.InGameQuietestVolumeDb), 1);
            rows.Add(new ToneLevelRow(t.Key, Round(t.Loudness.Lufs), Round(t.Loudness.PeakDbfs),
                t.Loudness.TruePeakDbtp is { } tp ? Round(tp) : null, t.VolumeDb, Round(levels[i]), Round(change), volume,
                Round(Level(t.Loudness.Lufs, volume))));
        }

        return new ToneLevelPlan(rows, Round(Spread(levels)), Round(Spread([.. rows.Select(r => r.LevelAfterLufs)])), Round(target));
    }

    /// <summary>Where a chain of <paramref name="chainLufs" /> plays in the game at <paramref name="volumeDb" />.</summary>
    public static double Level(double chainLufs, float volumeDb) => chainLufs + RsToneLoudnessPolicy.InGameIntentDb(volumeDb);

    // A Volume of 0 or above plays as the loudest; start the step from the Volume as it is heard.
    private static float Played(float volumeDb) => volumeDb >= 0f ? RsToneLoudnessPolicy.InGameLoudestVolumeDb : volumeDb;

    private static double Spread(IReadOnlyList<double> levels) => levels.Count == 0 ? 0 : levels.Max() - levels.Min();

    private static double Round(double v) => Math.Round(v, 1);
}
