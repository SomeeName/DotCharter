using DotCharter.Presentation.Shared;

namespace DotCharter.Tests.Presentation;

/// <summary>#1678: the one level scale the strips, the MCP mixer tools and the meters share.</summary>
public sealed class LevelScaleTests
{
    [Fact]
    public void TheRange_IsSilenceUpToPlusSixDb()
    {
        Assert.Equal(-60, LevelScale.MinimumDb);
        Assert.Equal(20 * Math.Log10(2), LevelScale.MaximumDb, 9);
        Assert.Equal(LevelScale.MaximumDb, LevelScale.ClampDb(12), 9);
        Assert.Equal(LevelScale.MinimumDb, LevelScale.ClampDb(-96), 9);
    }

    [Fact]
    public void GainAndDb_ConvertBothWays()
    {
        Assert.Equal(0, LevelScale.GainToDb(1), 9);
        Assert.Equal(-6.0206, LevelScale.GainToDb(0.5), 3);
        Assert.Equal(1, LevelScale.DbToGain(0), 9);
        Assert.Equal(0.5, LevelScale.DbToGain(-6.0206), 3);
        Assert.Equal(2, LevelScale.DbToGain(100), 9); // held to +6 dB
        Assert.Equal(0, LevelScale.DbToGain(-60));
        Assert.Equal(0, LevelScale.DbToGain(-96));
    }

    [Fact]
    public void Silence_UsesTheFloorTheCallerGives()
    {
        Assert.Equal(LevelScale.MinimumDb, LevelScale.GainToDb(0));
        Assert.Equal(LevelScale.MinimumDb, LevelScale.GainToFaderDb(0.00001));
        Assert.True(double.IsNegativeInfinity(LevelScale.GainToDb(0, double.NegativeInfinity)));
        Assert.Equal(-80, LevelScale.GainToDb(0.0001, double.NegativeInfinity), 6); // a meter keeps the real value
        Assert.Equal(LevelScale.MaximumDb, LevelScale.GainToFaderDb(4), 9);
    }

    [Fact]
    public void Formatting_IsSignedWithOneDecimal_AndSilenceIsMinusInfinity()
    {
        Assert.Equal("−∞ dB", LevelScale.Format(0));
        Assert.Equal("−∞ dB", LevelScale.Format(0.0001));
        Assert.StartsWith("+0", LevelScale.Format(1), StringComparison.Ordinal);
        Assert.StartsWith("−6", LevelScale.Format(0.5), StringComparison.Ordinal);
        Assert.StartsWith("+0", LevelScale.FormatDb(0), StringComparison.Ordinal);
        Assert.StartsWith("−3", LevelScale.FormatDb(-3), StringComparison.Ordinal);
    }
}
