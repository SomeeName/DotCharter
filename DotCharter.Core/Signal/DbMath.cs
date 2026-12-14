namespace DotCharter.Core.Signal;

/// <summary>
///     The one place that turns a linear amplitude into decibels (and back) and a frequency into a
///     MIDI note number, for projects that cannot reach <c>JuceSharp.Dsp.PitchMath</c>. Every call
///     names its own floor, so "silence" is a visible choice at the call site rather than a hidden
///     default. <c>InlineSignalMathLintTests</c> keeps new copies of these formulas out.
/// </summary>
public static class DbMath
{
    /// <summary>Amplitude to dB (20 * log10). Zero or negative input gives <paramref name="floorDb" />; a finite floor also clamps the result. Pass <see cref="double.NegativeInfinity" /> for no floor.</summary>
    public static double ToDb(double amplitude, double floorDb) =>
        amplitude <= 0 ? floorDb : Math.Max(floorDb, 20.0 * Math.Log10(amplitude));

    /// <summary>Single-precision twin of <see cref="ToDb(double, double)" />, for code whose results must match float arithmetic.</summary>
    public static float ToDb(float amplitude, float floorDb) =>
        amplitude <= 0f ? floorDb : MathF.Max(floorDb, 20f * MathF.Log10(amplitude));

    /// <summary>dB to amplitude.</summary>
    public static double FromDb(double db) => Math.Pow(10, db / 20);

    /// <summary>Single-precision twin of <see cref="FromDb(double)" />.</summary>
    public static float FromDb(float db) => MathF.Pow(10f, db / 20f);

    /// <summary>Frequency to fractional MIDI note number; same maths as <c>JuceSharp.Dsp.PitchMath.HzToMidi</c> when the reference is 440 Hz.</summary>
    public static double HzToMidi(double hz, double referenceHz = 440.0) => 69.0 + 12.0 * Math.Log2(hz / referenceHz);
}
