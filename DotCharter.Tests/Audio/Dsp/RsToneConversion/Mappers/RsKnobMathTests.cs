using DotCharter.Tone.Audio.Dsp.RsToneConversion;
using DotCharter.Tone.Audio.Dsp.Tones;

namespace DotCharter.Tests.Audio.Dsp.RsToneConversion.Mappers;

/// <summary><see cref="RsKnobMath" />: a Rocksmith knob read against its catalogue range and unit (#1758).</summary>
public sealed class RsKnobMathTests
{
    private static RsGearKnob Knob(RsKnobUnit unit, float min, float max)
        => new("Knob", "Pedal_X_Knob", unit, min, max, 1f, min, null);

    [Fact]
    public void Norm01_ReadsTheCatalogueRange_AndFallsBackToZeroToHundred()
    {
        Assert.Equal(0.25f, RsKnobMath.Norm01(3f, Knob(RsKnobUnit.Number, 1f, 9f)), 1e-6f);
        Assert.Equal(1f, RsKnobMath.Norm01(15f, Knob(RsKnobUnit.Number, 0f, 10f)));
        Assert.Equal(0f, RsKnobMath.Norm01(-5f, Knob(RsKnobUnit.Number, 0f, 10f)));
        Assert.Equal(0.5f, RsKnobMath.Norm01(50f, null), 1e-6f);
        Assert.Equal(0.5f, RsKnobMath.Norm01(50f, Knob(RsKnobUnit.Number, 3f, 3f)), 1e-6f);
    }

    [Fact]
    public void NaturalScaled_Direct_AndShelf_MapOntoTheTargetRange()
    {
        Assert.Equal(-6f, RsKnobMath.NaturalScaled(25f, null, -12f, 12f), 1e-5f);
        Assert.Equal(2000f, RsKnobMath.Direct(2f, Knob(RsKnobUnit.Khz, 0f, 20f)));
        Assert.Equal(2f, RsKnobMath.Direct(2f, Knob(RsKnobUnit.Db, -12f, 12f)));
        Assert.Equal(-4f, RsKnobMath.Shelf(-4f, Knob(RsKnobUnit.Db, -12f, 12f)));
        Assert.Equal(12f, RsKnobMath.Shelf(100f, null), 1e-5f);
    }

    [Fact]
    public void ContainsAny_IgnoresCase_AndHasAny_ReadsTheGearsPots()
    {
        Assert.True(RsKnobMath.ContainsAny("Pedal_RatDistortion", "fuzz", "RAT"));
        Assert.False(RsKnobMath.ContainsAny("Pedal_Chorus", "fuzz", "rat"));

        var gear = new RsPedal(RsGearRole.PrePedal, 1, "Pedal_X", RsGearType.Pedal, "Filter",
            new Dictionary<string, float> { ["Pedal_X_Bass"] = 3f });
        Assert.True(RsKnobMath.HasAny(gear, "Treble", "Bass"));
        Assert.False(RsKnobMath.HasAny(gear, "Treble", "Mid"));
    }
}
