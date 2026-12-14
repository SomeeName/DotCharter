namespace DotCharter.Tone.Audio.Dsp.Spectrum;

/// <summary>
///     What a tone sounds like, read off its whole chain at once: the EQ curve the chain puts on a signal, how
///     much it raises the level, which units add the distortion, and its modulation and echo. Built by
///     <see cref="ToneSoundSummarizer" />; the curve, the gain and the drive are MEASURED on offline renders, the
///     modulation and echo entries are read from the units' knobs.
/// </summary>
/// <param name="EqCurve">The chain's response, one point per third-octave band from 40 Hz to 16 kHz, in dB relative to
/// the curve's median, so a flat chain reads 0 everywhere whatever its gain.</param>
/// <param name="GainDb">The chain's loudness (LUFS) on the calibration phrase minus the phrase's own.</param>
/// <param name="Drive">The units that add distortion, in chain order. Empty for a clean chain.</param>
/// <param name="HarmonicsPercent">How much of the chain's output for a pure test tone is NOT that tone (harmonics and
/// intermodulation), 0 to 100.</param>
/// <param name="Modulation">The chain's modulation units (chorus, tremolo, phaser and the like), in chain order.</param>
/// <param name="Echo">The chain's delays and reverbs, in chain order.</param>
public sealed record ToneSoundSummary(
    IReadOnlyList<ToneEqPoint> EqCurve,
    double GainDb,
    IReadOnlyList<ToneDriveStage> Drive,
    double HarmonicsPercent,
    IReadOnlyList<ToneEffectSummary> Modulation,
    IReadOnlyList<ToneEffectSummary> Echo)
{
    /// <summary>The unit that adds the most distortion, or null for a clean chain.</summary>
    public ToneDriveStage? MainDrive => Drive.Count == 0 ? null : Drive.MaxBy(d => d.HarmonicsPercent);
}

/// <summary>One point of <see cref="ToneSoundSummary.EqCurve" />: the band's centre and its level.</summary>
public sealed record ToneEqPoint(double Hz, double Db);

/// <summary>
///     A unit that adds distortion: its place in the chain (0-based, as the rig lists it), its module type, how much
///     of a pure test tone it turns into harmonics on its own (percent, fed the level it gets in the chain), and how
///     far it raises the level in the chain (dB).
/// </summary>
public sealed record ToneDriveStage(int Index, string ModuleTypeId, double HarmonicsPercent, double GainDb);

/// <summary>
///     A modulation or echo unit: its place and type, and its knobs scaled 0 to 1 over their range where the unit has
///     them (depth, mix), plus its rate (Hz) or time (ms).
/// </summary>
public sealed record ToneEffectSummary(int Index, string ModuleTypeId, double? Depth, double? Mix, double? RateHz, double? TimeMs);
