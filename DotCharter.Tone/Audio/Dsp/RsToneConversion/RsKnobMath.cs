// RsKnobMath: the knob math every RsToneConverter mapper shares — a Rocksmith knob's value against its catalogue range (Norm01, NaturalScaled, Direct), the EQ band setters and the key/pot tests.
using System.Globalization;
using DotCharter.Tone.Audio.Dsp.Tones;
using static DotCharter.Tone.Audio.Dsp.RsToneConversion.DcRigTargetCatalog;

namespace DotCharter.Tone.Audio.Dsp.RsToneConversion;

/// <summary>The knob math the gear mappers share: a Rocksmith knob's value read against its
/// catalogue range and unit, and written to a target param through an <see cref="RsParamMap"/>.</summary>
internal static class RsKnobMath
{
    // ------------------------------------------- 0.9 gear wave: shared helpers

    /// <summary>A ±12 dB shelf/bell value from an RS knob: a dB-unit knob passes
    /// through (khz-safe), a 1..100 number knob scales across the full range.</summary>
    internal static float Shelf(float val, RsGearKnob? knob)
        => knob is { UnitType: RsKnobUnit.Db } ? Direct(val, knob) : NaturalScaled(val, knob, -12f, 12f);

    // ---------------------------------------------------------- EQ helpers

    internal static bool SetBandGain(RsGear gear, RsGearCatalog catalog, RsParamMap p, string param, params string[] pots)
    {
        foreach (var pot in pots)
        {
            if (gear.TryGetKnob(pot, out var val))
            {
                catalog.TryGetKnob(gear.GearKey, pot, out var knob);
                p.Set(param, Direct(val, knob)); // dB passthrough (khz-safe, though gains are dB)
                return true;
            }
        }

        return false;
    }

    /// <summary>Sets a band frequency; when <paramref name="report" /> is given, a
    /// frequency outside the target band's range is REPORTED rather than clamped
    /// silently (Rack_StudioEQ has its own builder and fits the widened `eq`).</summary>
    internal static void SetBandFreq(RsGear gear, RsGearCatalog catalog, RsParamMap p, ConversionReport? report, string param, params string[] pots)
    {
        foreach (var pot in pots)
        {
            if (gear.TryGetKnob(pot, out var val))
            {
                catalog.TryGetKnob(gear.GearKey, pot, out var knob);
                var hz = Direct(val, knob); // khz → Hz handled in Direct
                p.Set(param, hz);
                if (report is not null && TryGetParam(p.Module, param, out var spec) && (hz < spec.Min || hz > spec.Max))
                {
                    report.Add(ConversionNoteKind.Approximated, gear.GearKey,
                        string.Create(CultureInfo.InvariantCulture,
                            $"{pot} {hz:0} Hz clamped to the {p.Module} {param} range {spec.Min:0}-{spec.Max:0} Hz"));
                }

                return;
            }
        }
    }

    internal static void SetBandQ(RsGear gear, RsGearCatalog catalog, RsParamMap p, string param, params string[] pots)
    {
        foreach (var pot in pots)
        {
            if (gear.TryGetKnob(pot, out var val))
            {
                catalog.TryGetKnob(gear.GearKey, pot, out var knob);
                p.Set(param, NaturalScaled(val, knob, 0.3f, 8f)); // Wide→low Q, Narrow→high Q
                return;
            }
        }
    }

    internal static bool HasAny(RsGear gear, params string[] pots)
    {
        foreach (var pot in pots)
        {
            if (gear.TryGetKnob(pot, out _))
                return true;
        }

        return false;
    }

    // ------------------------------------------------------- math helpers

    internal static float Norm01(float v, RsGearKnob? knob)
    {
        float min, max;
        if (knob is not null && knob.MaxValue > knob.MinValue)
        {
            min = knob.MinValue;
            max = knob.MaxValue;
        }
        else
        {
            // No catalogue range: RS percent/number knobs run 0..100.
            min = 0f;
            max = 100f;
        }

        return Math.Clamp((v - min) / (max - min), 0f, 1f);
    }

    internal static float NaturalScaled(float v, RsGearKnob? knob, float targetMin, float targetMax)
        => targetMin + Norm01(v, knob) * (targetMax - targetMin);

    internal static float Direct(float v, RsGearKnob? knob)
        => knob is { UnitType: RsKnobUnit.Khz } ? v * 1000f : v;

    internal static bool ContainsAny(string haystack, params string[] needles)
    {
        foreach (var n in needles)
        {
            if (haystack.Contains(n, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    /// <summary>The knob's value in the tone, else its catalogue default: a tone the
    /// game writes carries every knob, a hand-made one may not, and the game's
    /// default is what the game would play.</summary>
    internal static float KnobOrDefault(RsGear gear, RsGearCatalog catalog, string pot)
    {
        if (gear.TryGetKnob(pot, out var value)) return value;
        return catalog.TryGetKnob(gear.GearKey, pot, out var knob) ? knob.DefaultValue : 0f;
    }
}
