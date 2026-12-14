using DotCharter.Tone.Audio.Engine;

namespace DotCharter.Services.Audio.Coordination;

/// <summary>
///     The gain math of the editor's Rocksmith mix, from the owner's measurements
///     in the game (September 2022 build). Pure, so a test pins it against those numbers.
///     <list type="bullet">
///         <item>The song plays at its sound bank's volume (the value the export writes)
///         minus 2 dB, times the Music slider (linear, value / 100).</item>
///         <item>The tone path plays at its in-game level, times the instrument slider
///         only when that is not 100; tonelab's output already holds the game's own
///         sliders and passes through untouched.</item>
///         <item>The master is fixed at 0 dB, then a peak limiter at
///         <see cref="LimiterCeilingDb" /> holds the sum.</item>
///     </list>
/// </summary>
public static class RocksmithMix
{
    /// <summary>At bank 0 dB (Music 100) the song plays this far below its audio file.</summary>
    public const double SongOffsetDb = -2.0;

    /// <summary>Where the game holds song peaks (dBFS, sample peak, measured); the mix's limiter ceiling.</summary>
    public const float LimiterCeilingDb = -0.4f;

    /// <summary>
    ///     The mix's limiter release (ms): the engine's fastest. The game lets dense
    ///     material into its ceiling come back almost at once: pink noise at -8 dBFS RMS
    ///     with bank +6 plays only 2.6 dB under its plain gain. The engine's 80 ms default
    ///     pulled it 1.4 dB further down than the game; 1 ms lands within 0.4 dB.
    /// </summary>
    public const float LimiterReleaseMs = 1f;

    /// <summary>The master limiter the mix puts on the engine while it is on.</summary>
    public static MasterLimiterSetting Limiter => new(true, LimiterCeilingDb, LimiterReleaseMs);

    /// <summary>Music and instrument start at the owner's profile values.</summary>
    public const int DefaultSlider = 100;

    /// <summary>A reduction above this (dB) counts as the mix hitting the limiter.</summary>
    public const float ClipReductionDb = 0.1f;

    /// <summary>The song's gain in dB: bank volume - 2 + 20·log10(music / 100); minus infinity at Music 0.</summary>
    public static double SongGainDb(double bankVolumeDb, int music)
    {
        var slider = Math.Clamp(music, 0, 100);
        return slider == 0 ? double.NegativeInfinity : bankVolumeDb + SongOffsetDb + DbMath.ToDb(slider / 100.0, -120.0);
    }

    /// <summary>A gain in dB as a linear factor; minus infinity is silence.</summary>
    public static double DbToLinear(double db) => double.IsNegativeInfinity(db) ? 0.0 : DbMath.FromDb(db);

    /// <summary>
    ///     The tone path's linear scale: 1 for tonelab's output (the game applied its own
    ///     slider already) and for an instrument slider at 100, else instrument / 100.
    /// </summary>
    public static double ToneScale(int instrument, bool isGameOutput)
    {
        var slider = Math.Clamp(instrument, 0, 100);
        return isGameOutput || slider == 100 ? 1.0 : slider / 100.0;
    }

    /// <summary>
    ///     The transport mix the game plays: master at 0 dB, the song at
    ///     <paramref name="songLinear" />, the live guitar and the chart sound (which stands in
    ///     for the player's notes) both at <paramref name="toneScale" />, nothing muted or soloed.
    /// </summary>
    public static TransportMix Mix(double songLinear, double toneScale) =>
        new(1.0, false, songLinear, false, false, toneScale, false, false, toneScale, false, false);
}
