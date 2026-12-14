using DotCharter.Tone.Audio.Dsp.RsToneConversion;

namespace DotCharter.Tests.Audio.Dsp.RsToneConversion.Mappers;

/// <summary><see cref="RsDynamicsMapper" />: what every Dynamics gear becomes.</summary>
public sealed class RsDynamicsMapperTests
{
    private const string ExpectedDigest = "E85779F02D1C6CD1201E79CCC0895E0767B1199BCB0A0D50AA781E9FB5336AFD";

    [Fact]
    public void ItsGear_MapToThePinnedModules()
    {
        var digest = RsMapperDigest.Of(g => RsMapperDigest.InCategory(g, "Dynamics"),
            (gear, catalog, ov, report) => [RsDynamicsMapper.BuildDynamics(gear, catalog, ov, report)], out var gears);
        Assert.True(gears > 0, "no gear routed to RsDynamicsMapper");
        Assert.True(digest == ExpectedDigest, $"RsDynamicsMapper's output changed: digest {digest}, pinned {ExpectedDigest}");
    }
}
