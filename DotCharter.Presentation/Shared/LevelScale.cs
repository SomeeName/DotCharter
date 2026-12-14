using System.Globalization;
using DotCharter.Core.Signal;

namespace DotCharter.Presentation.Shared;

/// <summary>The one level scale of the mixer: fader range, gain/dB conversions and level text.</summary>
public static class LevelScale
{
    public const double MinimumDb = -60;

    public static readonly double MaximumDb = DbMath.ToDb(2, double.NegativeInfinity);

    public const double SilentGain = 0.0001;

    public static double GainToDb(double gain, double floorDb = MinimumDb) =>
        DbMath.ToDb(gain, floorDb);

    public static double GainToFaderDb(double gain) => gain <= SilentGain ? MinimumDb : ClampDb(GainToDb(gain));

    public static double ClampDb(double db) => Math.Clamp(db, MinimumDb, MaximumDb);

    public static double DbToGain(double db) => db <= MinimumDb ? 0 : DbMath.FromDb(ClampDb(db));

    public static string Format(double gain) => gain <= SilentGain ? "−∞ dB" : FormatDb(GainToDb(gain, double.NegativeInfinity));

    public static string FormatDb(double db) =>
        (db < -0.05 ? "−" : "+") + Math.Abs(db).ToString("0.0", CultureInfo.CurrentCulture) + " dB";
}
