using DotCharter.Tone.Audio.Dsp.RsToneConversion;
using DotCharter.Tone.Audio.Dsp.Tones;

namespace DotCharter.Tests.Audio.Dsp.RsToneConversion.Mappers;

/// <summary><see cref="RsAmpMapper" />: every amp through the fallback builder, and the trailing gain it estimates.</summary>
public sealed class RsAmpMapperTests
{
    private const string ExpectedDigest = "ACCC7A83044C2C7375261496159E4C01D907DBB3CCF0FEF403E4234AF7BF774D";

    [Fact]
    public void ItsGear_MapToThePinnedModules()
    {
        var digest = RsMapperDigest.Of(g => g.Type == "Amps",
            (gear, catalog, ov, report) =>
            {
                var amp = RsAmpMapper.BuildAmp((RsAmp)gear, catalog, ov, report);
                var gain = RsAmpMapper.TrailingGainDb([amp]);
                return [amp, new DcRigModule("gain", new Dictionary<string, float> { ["gainDb"] = gain })];
            }, out var gears);
        Assert.True(gears > 0, "no gear routed to RsAmpMapper");
        Assert.True(digest == ExpectedDigest, $"RsAmpMapper's output changed: digest {digest}, pinned {ExpectedDigest}");
    }
}
