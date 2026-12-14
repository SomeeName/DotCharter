using DotCharter.Tone.Audio.Dsp.Tones;

namespace DotCharter.Tone.Audio.Dsp.Loudness;

/// <summary>
///     Where a converted Rocksmith tone's level lands once its chain has been
///     MEASURED: one loudness reference for every tone, a peak ceiling, and the
///     song-relative intent Rocksmith's own tone <c>Volume</c> carries.
///     <para>
///         <b>The reference.</b> <see cref="TargetLufs" /> is integrated loudness of the
///         chain's output for <see cref="CalibrationPhrase" /> (a -18 dBFS-peak guitar).
///         -24 LUFS is where the MEDIAN converted tone already sat under the old peak
///         walker (measured over the owner's 580 tones: -24.5), so levelling moves the
///         outliers to the middle rather than the whole library up or down.
///     </para>
///     <para>
///         <b>The ceiling.</b> A clean tone's crest factor is ~22 dB against ~13 for a
///         driven one, so equal loudness puts a clean tone's peaks higher. The gain never
///         takes the phrase's peak over <see cref="PeakCeilingDbfs" /> (-5 dBFS: the
///         walker-era library's p90 peak was -3.8): 8 % of the library's tones (the
///         cleanest) land a little under the reference instead of nearer full scale.
///     </para>
///     <para>
///         <b>The intent</b> (<see cref="IntentOffsetsDb" />), decided from the data of
///         the owner's library (official tones: 280 in 103 songs with two or more
///         guitar tones). Rocksmith's per-tone <c>Volume</c> moves within a song are
///         small (median 1.2 dB, p90 3.5) and do NOT track how driven a tone is: their
///         correlation with the tones' rendered loudness here is -0.16 (slope -0.04),
///         and a song's LEAD tone is not systematically louder (median -0.3 dB against
///         its other tones, louder in 40 % of pairs, quieter in 56 %). So a Volume
///         difference is read as the song's intended balance, applied 1:1 on top of the
///         equal-loudness level, relative to the median of the tones the arrangement
///         plays, and clamped to <see cref="MaxIntentDb" /> (the p90 of those moves). On
///         customs the Volume partly COMPENSATES for gain (slope -0.49) — taken 1:1
///         there that costs ~1 dB, which flattening would cost everywhere (1.2 dB mean
///         against 0.2 for 1:1).
///     </para>
/// </summary>
public static class RsToneLoudnessPolicy
{
    /// <summary>The loudness every converted tone is levelled to (LUFS, calibration phrase).</summary>
    public const double TargetLufs = -24.0;

    /// <summary>The phrase's peak never goes over this (dBFS).</summary>
    public const double PeakCeilingDbfs = -5.0;

    /// <summary>Largest song-relative offset a tone's Rocksmith Volume may ask for (dB).</summary>
    public const float MaxIntentDb = 3f;

    /// <summary>The native gain module's range.</summary>
    public const float MaxGainDb = 24f;

    /// <summary>
    ///     The trailing master gain (dB) for a chain measured at
    ///     <paramref name="body" /> without it: the reference plus
    ///     <paramref name="intentDb" />, under the peak ceiling, within the gain
    ///     module's ±24 dB.
    /// </summary>
    public static float TrailingGainDb(ToneLoudness body, float intentDb)
        => Math.Clamp(NeededGainDb(body, intentDb), -MaxGainDb, MaxGainDb);

    /// <summary>
    ///     The gain (dB) <paramref name="body" /> needs to reach the reference plus
    ///     <paramref name="intentDb" /> under the peak ceiling, NOT clamped to the
    ///     trailing gain's range. A Rocksmith amp's own chain (`rsamp`) can sit
    ///     more than 24 dB off the reference at a clean setting; what the trailing
    ///     gain cannot give goes into that amp's output trim
    ///     (<c>RsToneLevelling.Level</c>).
    /// </summary>
    public static float NeededGainDb(ToneLoudness body, float intentDb) => NeededGainDb(body, intentDb, PeakCeilingDbfs);

    /// <summary><see cref="NeededGainDb(ToneLoudness, float)" /> under <paramref name="ceilingDbfs" />
    /// instead of <see cref="PeakCeilingDbfs" />.</summary>
    public static float NeededGainDb(ToneLoudness body, float intentDb, double ceilingDbfs)
    {
        var gain = TargetLufs + intentDb - body.Lufs;
        gain = Math.Min(gain, ceilingDbfs - body.PeakDbfs);
        return (float)gain;
    }

    /// <summary>
    ///     Where the game holds a tone's peaks (dBFS), measured in the game. It is a PEAK
    ///     ceiling: the editor's Rocksmith mix puts a limiter here at the end of the tone's
    ///     chain, so loudness keeps rising with a more negative Volume until the peaks get
    ///     there. It never caps the gain.
    /// </summary>
    public const double InGamePeakCeilingDbfs = -1.7;

    /// <summary>
    ///     The calibration phrase's loudness (LUFS) a tone plays at in the game at
    ///     <see cref="RsToneAuthoring.DefaultVolumeDb" />. Measured in the game with its
    ///     default bass tone: it plays 5.1 dB under <see cref="TargetLufs" /> there. The
    ///     game does not level tones, so a tone whose gear is louder or quieter than that
    ///     one sits off by that difference.
    /// </summary>
    public const double InGameTargetLufs = TargetLufs - 5.1;

    /// <summary>The quietest Volume the game plays (dB); measured in the game.</summary>
    public const float InGameQuietestVolumeDb = -0.5f;

    /// <summary>
    ///     The loudest Volume taken at its value (dB). In the game the level keeps rising
    ///     1 dB per dB until the peak ceiling holds it (about Volume -28 for the measured
    ///     tone; -36 and -48 played the same). This bound only keeps the gain inside the
    ///     gain module's range; the ceiling decides what is heard.
    /// </summary>
    public const float InGameLoudestVolumeDb = -36f;

    /// <summary>
    ///     A tone's offset (dB) from <see cref="InGameTargetLufs" /> as the GAME plays it,
    ///     for the editor's Rocksmith mix: its Volume works inverted, 1 dB per dB (more
    ///     negative is louder), from <see cref="InGameQuietestVolumeDb" /> down, and a
    ///     Volume of 0 or above plays at the loudest level, not silent. Measured against
    ///     <see cref="RsToneAuthoring.DefaultVolumeDb" /> (not the song's median), because
    ///     the game balances a tone against the SONG, not against its siblings. A missing
    ///     (NaN) Volume asks for nothing.
    /// </summary>
    public static float InGameIntentDb(float volumeDb)
    {
        if (float.IsNaN(volumeDb)) return 0f;
        var played = volumeDb >= 0f
            ? InGameLoudestVolumeDb
            : Math.Clamp(volumeDb, InGameLoudestVolumeDb, InGameQuietestVolumeDb);
        return RsToneAuthoring.DefaultVolumeDb - played;
    }

    /// <summary>
    ///     The gain (dB) <paramref name="body" /> needs to play at its in-game level for
    ///     <paramref name="volumeDb" />: <see cref="InGameTargetLufs" /> plus
    ///     <see cref="InGameIntentDb" />. No peak clamp: <see cref="InGamePeakCeilingDbfs" />
    ///     is a limiter after the gain, not a cap on it.
    /// </summary>
    public static float InGameGainDb(ToneLoudness body, float volumeDb)
        => (float)(InGameTargetLufs + InGameIntentDb(volumeDb) - body.Lufs);

    /// <summary>
    ///     Each tone's intended offset (dB) from the reference: the MEDIAN Volume of
    ///     <paramref name="volumesDb" /> (the tones played together) minus the tone's own
    ///     Rocksmith <c>Volume</c>, clamped to ±<see cref="MaxIntentDb" />. The sign was
    ///     confirmed by ear in the game: a MORE NEGATIVE Volume (a bigger
    ///     DLC Builder number) is LOUDER, so it asks for a positive offset. With fewer
    ///     than two known Volumes (a lone tone) the reference is
    ///     <see cref="RsToneAuthoring.DefaultVolumeDb" /> instead of the median, so an edit
    ///     to a lone tone's Volume is heard. A missing (NaN) Volume asks for nothing.
    /// </summary>
    public static IReadOnlyList<float> IntentOffsetsDb(IReadOnlyList<float> volumesDb)
    {
        ArgumentNullException.ThrowIfNull(volumesDb);
        var known = volumesDb.Where(float.IsFinite).Order().ToArray();
        var result = new float[volumesDb.Count];
        if (known.Length == 0) return result;

        var reference = known.Length < 2
            ? RsToneAuthoring.DefaultVolumeDb
            : known.Length % 2 == 1
                ? known[known.Length / 2]
                : 0.5f * (known[known.Length / 2 - 1] + known[known.Length / 2]);
        for (var i = 0; i < result.Length; i++)
        {
            result[i] = float.IsFinite(volumesDb[i])
                ? Math.Clamp(reference - volumesDb[i], -MaxIntentDb, MaxIntentDb)
                : 0f;
        }

        return result;
    }
}
