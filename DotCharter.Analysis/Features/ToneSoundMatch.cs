namespace DotCharter.Analysis.Features;

/// <summary>
///     How far a tone is from the recording over one stretch: <see cref="Distance" /> (0 the same, 1 far apart) and plain
///     <see cref="Directions" /> for the tone's knobs ("more gain", "less treble", "more chorus").
/// </summary>
public sealed record ToneSoundVerdict(double Distance, IReadOnlyList<string> Directions);

/// <summary>
///     Compares the sound of the chart's notes played through a tone with the sound of the recording (a guitar stem) over
///     the same stretch. Both sides are read the same way, by <see cref="StemSoundProfile" />, so their numbers compare
///     directly: drive, brightness, the spectrum's shape over <see cref="StemSoundProfile.Bands" />, modulation and echo.
///     Each direction says which way to turn the tone, from the tone towards the recording; gain also brightens, so a
///     caller turns gain first and reads treble again. Pure and deterministic.
/// </summary>
public static class ToneSoundMatch
{
    // A difference counts from these steps on.
    private const double GainStep = 0.15;
    private const double TrebleOctaves = 0.35;
    private const double BandStepDb = 6;
    private const double EffectStep = 0.3;

    // How the distance weighs each part; they add up to 1. Each part is 0 to 1 before weighing.
    private const double DriveWeight = 0.3;
    private const double BrightnessWeight = 0.2;
    private const double SpectrumWeight = 0.2;
    private const double ModulationWeight = 0.15;
    private const double EchoWeight = 0.15;

    // A spectrum this far off on average (dB over the bands) counts as fully apart.
    private const double SpectrumFarDb = 12;

    /// <summary>Compares <paramref name="tone" /> (the chart's notes through the tone) with <paramref name="recording" />.</summary>
    public static ToneSoundVerdict Compare(StemSoundSummary tone, StemSoundSummary recording)
    {
        ArgumentNullException.ThrowIfNull(tone);
        ArgumentNullException.ThrowIfNull(recording);
        var drive = recording.Drive - tone.Drive;
        var octaves = Math.Log2(Math.Max(1, recording.BrightnessHz) / Math.Max(1, tone.BrightnessHz));
        var bands = recording.SpectrumDb.Zip(tone.SpectrumDb, (r, t) => r - t).ToList();
        var modulation = recording.Modulation - tone.Modulation;
        var echo = recording.Echo - tone.Echo;

        var spectrumOff = bands.Count == 0 ? 0 : Math.Sqrt(bands.Average(d => d * d));
        var distance = DriveWeight * Math.Min(1, Math.Abs(drive))
                       + BrightnessWeight * Math.Min(1, Math.Abs(octaves))
                       + SpectrumWeight * Math.Min(1, spectrumOff / SpectrumFarDb)
                       + ModulationWeight * Math.Min(1, Math.Abs(modulation))
                       + EchoWeight * Math.Min(1, Math.Abs(echo));

        var directions = new List<string>();
        Step(directions, drive, GainStep, "gain");
        Step(directions, octaves, TrebleOctaves, "treble");
        if (bands.Count == StemSoundProfile.Bands.Count)
        {
            Step(directions, bands[0], BandStepDb, "bass");
            Step(directions, (bands[1] + bands[2]) / 2, BandStepDb, "mids");
        }

        Step(directions, modulation, EffectStep, "chorus");
        Step(directions, echo, EffectStep, "delay");
        return new ToneSoundVerdict(Math.Round(distance, 2), directions);
    }

    private static void Step(List<string> into, double difference, double step, string what)
    {
        if (Math.Abs(difference) < step) return;
        into.Add((difference > 0 ? "more " : "less ") + what);
    }
}
