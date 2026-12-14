using DotCharter.Tone.Audio.Dsp.RsToneConversion;

namespace DotCharter.Tests.Audio.Dsp.RsToneConversion.Mappers;

/// <summary><see cref="RsDriveMapper" />: what every Distortion-category gear becomes.</summary>
public sealed class RsDriveMapperTests
{
    private const string ExpectedDigest = "ED86FFEA31890AB4D197F4E51075062AF4C6978C7D4EB50F7D787BEB37EB5ED0";

    [Fact]
    public void ItsGear_MapToThePinnedModules()
    {
        var digest = RsMapperDigest.Of(g => RsMapperDigest.InCategory(g, "Distortion"),
            (gear, catalog, ov, report) => [RsDriveMapper.BuildDistortion(gear, catalog, ov, report)], out var gears);
        Assert.True(gears > 0, "no gear routed to RsDriveMapper");
        Assert.True(digest == ExpectedDigest, $"RsDriveMapper's output changed: digest {digest}, pinned {ExpectedDigest}");
    }
}
