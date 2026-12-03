using DotCharter.Services.Ai.Generate;
using DotCharter.Tone.Audio.Dsp.Tones;

namespace DotCharter.Tests.Ai.Generate;

/// <summary>Beats, placed tone changes and catalogue-valid gear for the Rocksmith tone tests.</summary>
internal static class GenerateFakes
{
    internal const string AmpA = "Amp_AT120";
    internal const string AmpB = "Amp_BT15";

    /// <summary>A catalogue-valid guitar tone on <paramref name="amp" />, every knob at its default except Bass.</summary>
    internal static RsTone MakeTone(string amp, float bass)
    {
        var catalog = RsGearCatalog.Shared;
        Assert.True(catalog.TryGetGear(amp, out var gear));
        var knobs = gear.Knobs!.ToDictionary(k => k.Key, k => k.Key.EndsWith("_Bass", StringComparison.Ordinal) ? bass : k.DefaultValue,
            StringComparer.Ordinal);
        var basic = RsToneAuthoring.CreateDefaultTone("ai_tone", "Test", catalog);
        return RsToneCatalogValidation.Require(basic with { Amp = new RsAmp(amp, gear.Category, knobs) }, catalog, "a test tone");
    }

    internal static List<BeatMarker> Beats(int bars = 8, double barMs = 2000)
    {
        var beats = new List<BeatMarker>();
        for (var bar = 0; bar <= bars; bar++)
        {
            for (var b = 0; b < (bar == bars ? 1 : 4); b++)
            {
                beats.Add(new BeatMarker
                {
                    Time = bar * barMs + b * barMs / 4.0,
                    IsMeasure = b == 0,
                    BeatsInMeasure = 4
                });
            }
        }

        return beats;
    }

    internal static ToneChange At(double ms, List<BeatMarker> beats, string name = "") =>
        new() { Position = TimelineMath.PositionFromMs(ms, beats), ToneName = name };

    /// <summary>A real amp + cabinet key from the shipped catalogue, so a valid tone
    /// in a test is valid for the same reason the product's is.</summary>
    internal static (string Amp, string Cab) RealGuitarGear()
    {
        var catalog = RsGearCatalog.Shared;
        var amp = RsToneAuthoring.GearOptions(catalog, RsGearType.Amp)
            .First(g => !g.Key.StartsWith("Bass_", StringComparison.Ordinal));
        var cab = RsToneAuthoring.GearOptions(catalog, RsGearType.Cabinet)
            .First(g => !g.Key.StartsWith("Bass_", StringComparison.Ordinal));
        return (amp.Key, cab.Key);
    }

    /// <summary>The first knob of a gear item, for an out-of-range fixture.</summary>
    internal static RsGearKnob FirstKnob(string gearKey)
    {
        Assert.True(RsGearCatalog.Shared.TryGetGear(gearKey, out var gear));
        Assert.NotNull(gear.Knobs);
        return gear.Knobs![0];
    }
}
