using DotCharter.Tone.Audio.Dsp.RsToneConversion;

namespace DotCharter.Tests.Audio.Dsp.RsToneConversion.Mappers;

/// <summary><see cref="RsFilterMapper" />: what every Filter gear becomes, and the companion node any effect gear adds.</summary>
public sealed class RsFilterMapperTests
{
    private const string ExpectedDigest = "2C597CADA73AD56B31DBDF7085E399C0CF2148A507BCEDC1951E9071E0DB3A88";

    [Fact]
    public void ItsGear_MapToThePinnedModules()
    {
        var digest = RsMapperDigest.Of(g => g.Type is not ("Amps" or "Cabinets"),
            (gear, catalog, ov, report) =>
            {
                var first = catalog.GetCategory(gear.GearKey) == "Filter" ? RsFilterMapper.BuildFilter(gear, catalog, ov, report) : null;
                var probe = first ?? new DcRigModule("eq", new Dictionary<string, float>());
                return [first, RsFilterMapper.BuildCompanion(gear, probe, catalog, report)];
            }, out var gears);
        Assert.True(gears > 0, "no gear routed to RsFilterMapper");
        Assert.True(digest == ExpectedDigest, $"RsFilterMapper's output changed: digest {digest}, pinned {ExpectedDigest}");
    }
}
