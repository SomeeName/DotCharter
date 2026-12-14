using DotCharter.Tone.Audio.Dsp.RsToneConversion;

namespace DotCharter.Tests.Audio.Dsp.RsToneConversion.Mappers;

/// <summary><see cref="RsParamMap" />: one module's params, clamped to the target range on the way in (#1758).</summary>
public sealed class RsParamMapTests
{
    [Fact]
    public void Set_ClampsToTheTargetRange_AndSetIfAbsent_KeepsTheFirstValue()
    {
        var p = new RsParamMap(DcRigTargetCatalog.Gain);
        p.Set("gainDb", 1e6f);
        Assert.True(p.TryGet("gainDb", out var clamped));
        Assert.Equal(DcRigTargetCatalog.Clamp(DcRigTargetCatalog.Gain, "gainDb", 1e6f), clamped);
        Assert.True(clamped < 1e6f);

        p.Set("gainDb", -3f);
        p.SetIfAbsent("gainDb", 2f);
        Assert.Equal(-3f, p.Build()["gainDb"]);
        Assert.False(p.Has("other"));
        p.SetIfAbsent("other", 1f);
        Assert.True(p.Has("other"));
        Assert.Equal(DcRigTargetCatalog.Gain, p.Module);
    }

    [Fact]
    public void ApplyStatic_PinsTheGearsOverrides_AndIsANoOpWithoutThem()
    {
        var pinned = RsGearOverrides.Shared;
        var key = RsGearCatalogKeysWithPins(pinned);
        var bare = new RsParamMap("x");
        bare.ApplyStatic();
        Assert.Empty(bare.Build());

        var p = new RsParamMap(key.Module, pinned, key.GearKey);
        p.ApplyStatic();
        foreach (var (id, value) in pinned.GetStaticParams(key.GearKey)!)
            Assert.Equal(DcRigTargetCatalog.Clamp(key.Module, id, value), p.Build()[id]);
        Assert.NotEmpty(p.Build());
    }

    private static (string GearKey, string Module) RsGearCatalogKeysWithPins(RsGearOverrides overrides)
    {
        foreach (var gear in DotCharter.Tone.Audio.Dsp.Tones.RsGearCatalog.Shared.AllGear.OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            if (overrides.GetStaticParams(gear.Key) is { Count: > 0 })
                return (gear.Key, "pinned");
        }

        throw new InvalidOperationException("no gear carries static pins");
    }
}
