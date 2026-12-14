using DotCharter.Tone.Audio.Dsp.RsToneConversion;
using DotCharter.Tone.Audio.Dsp.Tones;

namespace DotCharter.Tests.Audio.Dsp.RsToneConversion.Mappers;

/// <summary><see cref="RsCabMapper" />: every cabinet's speaker module and mic layer.</summary>
public sealed class RsCabMapperTests
{
    private const string ExpectedDigest = "06101FD34B9DEEE9B7AFD2BCD652BCF92E88DCF727A516CD7C6C5A30D70FC41D";

    [Fact]
    public void ItsGear_MapToThePinnedModules()
    {
        var digest = RsMapperDigest.Of(g => g.Type == "Cabinets",
            (gear, _, ov, report) => [RsCabMapper.BuildCab((RsCab)gear, ov), RsCabMapper.BuildCabMic((RsCab)gear, report)], out var gears);
        Assert.True(gears > 0, "no gear routed to RsCabMapper");
        Assert.True(digest == ExpectedDigest, $"RsCabMapper's output changed: digest {digest}, pinned {ExpectedDigest}");
    }
}
