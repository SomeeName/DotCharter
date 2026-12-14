using DotCharter.Tone.Audio.Dsp.RsToneConversion;

namespace DotCharter.Tests.Audio.Dsp.RsToneConversion.Mappers;

/// <summary><see cref="RsTimeEffectMapper" />: what every Delay and Reverb gear becomes.</summary>
public sealed class RsTimeEffectMapperTests
{
    private const string ExpectedDigest = "77D50161193EFA675A65A60B1E1F17B20F0412B6D1E4481A5850CC5CD66F6E7E";

    [Fact]
    public void ItsGear_MapToThePinnedModules()
    {
        var digest = RsMapperDigest.Of(g => RsMapperDigest.InCategory(g, "Delay", "Reverb"),
            (gear, catalog, ov, report) => catalog.GetCategory(gear.GearKey) == "Delay"
                ? [RsTimeEffectMapper.BuildDelay(gear, catalog, ov, report)]
                : [RsTimeEffectMapper.BuildReverb(gear, catalog, ov)], out var gears);
        Assert.True(gears > 0, "no gear routed to RsTimeEffectMapper");
        Assert.True(digest == ExpectedDigest, $"RsTimeEffectMapper's output changed: digest {digest}, pinned {ExpectedDigest}");
    }
}
