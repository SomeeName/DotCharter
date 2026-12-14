using DotCharter.Tone.Audio.Dsp.RsToneConversion;

namespace DotCharter.Tests.Audio.Dsp.RsToneConversion.Mappers;

/// <summary><see cref="RsModulationMapper" />: what every Modulation, Tremolo and Pitch gear becomes.</summary>
public sealed class RsModulationMapperTests
{
    private const string ExpectedDigest = "7E3D205C1CAC91F8C9EF790315F2505B59DC287E8C3DC8C9E13C10F5B4D8851A";

    [Fact]
    public void ItsGear_MapToThePinnedModules()
    {
        var digest = RsMapperDigest.Of(g => RsMapperDigest.InCategory(g, "Modulation", "Tremolo", "Pitch"),
            (gear, catalog, ov, report) => catalog.GetCategory(gear.GearKey) switch
            {
                "Modulation" => [RsModulationMapper.BuildModulation(gear, catalog, ov, report)],
                "Tremolo" => [RsModulationMapper.BuildTremolo(gear, catalog)],
                _ => [RsModulationMapper.BuildPitch(gear, catalog, ov, report)]
            }, out var gears);
        Assert.True(gears > 0, "no gear routed to RsModulationMapper");
        Assert.True(digest == ExpectedDigest, $"RsModulationMapper's output changed: digest {digest}, pinned {ExpectedDigest}");
    }
}
