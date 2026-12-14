// RsTimeEffectMapper: the Delay and Reverb categories — generic delay / reverb routing, the BBD and multitap delay models and the hall / spring / plate reverbs.
using System.Globalization;
using DotCharter.Tone.Audio.Dsp.Tones;
using static DotCharter.Tone.Audio.Dsp.RsToneConversion.DcRigTargetCatalog;
using static DotCharter.Tone.Audio.Dsp.RsToneConversion.RsKnobMath;

namespace DotCharter.Tone.Audio.Dsp.RsToneConversion;

/// <summary>Maps the Delay and Reverb gear: the generic delay and reverb, the BBD and multitap models,
/// and the spring, plate and hall reverbs.</summary>
internal static class RsTimeEffectMapper
{
    internal static DcRigModule BuildDelay(RsGear gear, RsGearCatalog catalog, RsGearOverrides ov, ConversionReport report)
    {
        // 0.9 gear wave: the bucket-brigade pedals get the real BBD model and
        // the two-tap studio rack gets the multitap, instead of both being
        // approximated by the tape echo / clean digital delay.
        if (ov.TryGetTargetModule(gear.GearKey, out var target))
        {
            switch (target)
            {
                case BbdDelay: return BuildBbdDelay(gear, catalog, ov, report);
                case Multitap: return BuildMultitap(gear, catalog, ov, report);
            }
        }

        // Tape/analog echoes get the dedicated tapedelay module (wow/flutter,
        // darker repeats); everything else stays on the clean digital delay.
        var isTape = ContainsAny(gear.GearKey, "Tape", "Analog", "Analogue", "OilCan", "Valve");
        var module = isTape ? TapeDelay : Delay;
        var p = new RsParamMap(module, null, gear.GearKey);
        var droppedMod = false;

        foreach (var (pot, val) in gear.Pots())
        {
            catalog.TryGetKnob(gear.GearKey, pot, out var knob);
            switch (pot)
            {
                case "Time" or "Delay":
                    p.Set("timeMs", Direct(val, knob));
                    break;
                case "Feedback" or "Regen" or "Repeats":
                    p.Set("feedback", Norm01(val, knob)); // clamped to 0..0.95
                    break;
                case "Mix" or "Level" or "Blend":
                    p.Set("mix", Norm01(val, knob));
                    break;
                case "Tone" or "Color" or "Cutoff":
                    p.Set("toneHz", knob is { UnitType: RsKnobUnit.Hz or RsKnobUnit.Khz }
                        ? Direct(val, knob)
                        : NaturalScaled(val, knob, 500f, 12000f));
                    break;
                case "Depth" or "Mod" or "Chorus" when isTape:
                    // Modulated repeats survive as tape wow/flutter.
                    p.Set("wowFlutter", Norm01(val, knob));
                    break;
                case "Rate" when isTape:
                    break; // wow rate is fixed on the tape model — folded
                case "Rate" or "Depth" or "Mod" or "Chorus":
                    droppedMod = true;
                    break;
            }
        }

        if (!isTape && ContainsAny(gear.GearKey, "PingPong", "Stereo", "Ping"))
            p.Set("pingPong", 1f);
        if (droppedMod)
            report.Add(ConversionNoteKind.Approximated, gear.GearKey, "modulated-delay depth/rate dropped (static delay)");

        return new DcRigModule(module, p.Build());
    }

    /// <summary>Calibration: Rocksmith's reverb engine is far drier per unit of
    /// its Mix knob than our (Wave-2A modulated) reverbs — a 1:1 mapping makes
    /// every RS-converted tone swim (A/B against the game).
    /// Converted reverb wet levels scale by this factor across all three
    /// reverb-family targets; trim it with the 7.6 render harness when that
    /// lands rather than per-tone.</summary>
    internal const float RsReverbMixScale = 0.5f;

    private static float ReverbMix(float val, RsGearKnob? knob) => RsReverbMixScale * Norm01(val, knob);

    internal static DcRigModule BuildReverb(RsGear gear, RsGearCatalog catalog, RsGearOverrides ov)
    {
        // 0.9 gear wave: the room/chamber/hall reverbs get the real FDN hall,
        // which is also the only one of our reverb modules with a `diffusion`
        // param — the RS racks carry a Diffusion knob this converter DROPPED.
        if (ov.TryGetTargetModule(gear.GearKey, out var target) && target == HallReverb)
            return BuildHallReverb(gear, catalog, ov);

        if (ContainsAny(gear.GearKey, "Spring")) return BuildSpringReverb(gear, catalog);
        if (ContainsAny(gear.GearKey, "Plate")) return BuildPlateReverb(gear, catalog);

        var p = new RsParamMap(Reverb, null, gear.GearKey);

        foreach (var (pot, val) in gear.Pots())
        {
            catalog.TryGetKnob(gear.GearKey, pot, out var knob);
            switch (pot)
            {
                case "Time" or "Decay" or "Size" or "Length" or "Room":
                    p.Set("roomSize", Norm01(val, knob));
                    break;
                case "Damp" or "Damping":
                    p.Set("damping", Norm01(val, knob));
                    break;
                case "Tone" or "Color":
                    // brighter tone ⇒ less damping
                    p.Set("damping", 1f - Norm01(val, knob));
                    break;
                case "Mix" or "Level" or "Blend" or "Wet":
                    p.Set("mix", ReverbMix(val, knob));
                    break;
                    // Depth / Pre-delay have no reverb param — folded.
            }
        }

        // No mix pot on the RS gear ⇒ our catalogue default (tuned for OUR
        // presets) is still too wet for RS parity — pin the scaled default.
        p.SetIfAbsent("mix", RsReverbMixScale * 0.3f);

        return new DcRigModule(Reverb, p.Build());
    }

    private static DcRigModule BuildSpringReverb(RsGear gear, RsGearCatalog catalog)
    {
        var p = new RsParamMap(SpringReverb, null, gear.GearKey);

        foreach (var (pot, val) in gear.Pots())
        {
            catalog.TryGetKnob(gear.GearKey, pot, out var knob);
            switch (pot)
            {
                case "Time" or "Decay" or "Size" or "Length":
                    p.Set("decay", Norm01(val, knob));
                    break;
                case "Depth":
                    // spring "depth" is how pronounced the springs are → drip
                    p.Set("drip", Norm01(val, knob));
                    break;
                case "Tone" or "Color":
                    p.Set("tone", Norm01(val, knob));
                    break;
                case "Mix" or "Level" or "Blend" or "Wet":
                    p.Set("mix", ReverbMix(val, knob));
                    break;
            }
        }

        p.SetIfAbsent("mix", RsReverbMixScale * 0.3f);

        return new DcRigModule(SpringReverb, p.Build());
    }

    private static DcRigModule BuildPlateReverb(RsGear gear, RsGearCatalog catalog)
    {
        var p = new RsParamMap(PlateReverb, null, gear.GearKey);

        foreach (var (pot, val) in gear.Pots())
        {
            catalog.TryGetKnob(gear.GearKey, pot, out var knob);
            switch (pot)
            {
                case "Time" or "Decay" or "Size" or "Length" or "Room":
                    p.Set("decay", Norm01(val, knob));
                    break;
                case "Damp" or "Damping":
                    p.Set("damping", Norm01(val, knob));
                    break;
                case "Tone" or "Color":
                    p.Set("damping", 1f - Norm01(val, knob)); // brighter ⇒ less damping
                    break;
                case "Depth":
                    p.Set("width", Norm01(val, knob));
                    break;
                case "Mix" or "Level" or "Blend" or "Wet":
                    p.Set("mix", ReverbMix(val, knob));
                    break;
            }
        }

        p.SetIfAbsent("mix", RsReverbMixScale * 0.3f);

        return new DcRigModule(PlateReverb, p.Build());
    }

    /// <summary>The per-repeat gain the top of an RS Feedback knob maps to: the
    /// catalogue ceiling of the <c>delay</c> and <c>tapedelay</c> feedback params,
    /// which take the RS percentage straight. A long, decaying tail — never 1.0,
    /// because no Rocksmith delay regenerates.</summary>
    internal const float RsMaxDelayRegen = 0.95f;

    /// <summary>Mirror of <c>kRegenExcess</c> in dcdsp_bbddelay.h. Read with
    /// <see cref="BbdRegen" />; RsDelayRegenerationTests renders the real module,
    /// so a native change that moves the curve fails there.</summary>
    private const float BbdRegenExcess = 0.7f;

    /// <summary>The loop gain <c>bbddelay</c> runs at for a <c>feedback</c> knob
    /// value: <c>f·(1 + 0.7·f⁶)</c> (dcdsp_bbddelay.h <c>applyDerived</c>). The
    /// excess is the analog pedal's self-oscillation — it crosses 1.0 at
    /// f ≈ 0.82, so the top fifth of the knob SINGS and grows.</summary>
    internal static float BbdRegen(float feedback)
    {
        var f2 = feedback * feedback;
        return feedback * (1f + (BbdRegenExcess * f2 * f2 * f2));
    }

    /// <summary>
    ///     The <c>bbddelay</c> feedback that gives a per-repeat gain of
    ///     <paramref name="regen" /> (capped at <see cref="RsMaxDelayRegen" />).
    ///     An RS Feedback percentage is a per-repeat gain, as on every other delay
    ///     target; fed to the BBD's knob as-is, anything past ~82 % landed in the
    ///     oscillating zone and the repeats grew without end — and
    ///     <c>Pedal_AnalogueDelay</c>'s own default is 92. Bisection over the
    ///     monotonic <see cref="BbdRegen" />, returning the lower bound so the
    ///     result never overshoots the target.
    /// </summary>
    internal static float BbdFeedbackForRegen(float regen)
    {
        var target = Math.Clamp(regen, 0f, RsMaxDelayRegen);
        var lo = 0f;
        var hi = 1f;
        for (var i = 0; i < 32; i++)
        {
            var mid = 0.5f * (lo + hi);
            if (BbdRegen(mid) <= target) lo = mid;
            else hi = mid;
        }

        return lo;
    }

    /// <summary>A bucket-brigade echo (`bbddelay`): clock noise, a darkening
    /// repeat path and a modulated clock. The tape echo models a different
    /// machine — and the BBD's time range is genuinely
    /// SHORTER (20–600 ms), so a longer RS time is clamped and reported instead
    /// of silently landing somewhere it cannot go.</summary>
    private static DcRigModule BuildBbdDelay(RsGear gear, RsGearCatalog catalog, RsGearOverrides ov, ConversionReport report)
    {
        var p = new RsParamMap(BbdDelay, ov, gear.GearKey);
        foreach (var (pot, val) in gear.Pots())
        {
            catalog.TryGetKnob(gear.GearKey, pot, out var knob);
            switch (pot)
            {
                case "Time" or "Delay":
                {
                    var ms = Direct(val, knob);
                    p.Set("timeMs", ms);
                    if (ms > 600f)
                    {
                        report.Add(ConversionNoteKind.Approximated, gear.GearKey,
                            string.Create(CultureInfo.InvariantCulture,
                                $"delay time {ms:0} ms clamped to the BBD's 600 ms ceiling"));
                    }

                    break;
                }
                case "Feedback" or "Regen" or "Repeats":
                    p.Set("feedback", BbdFeedbackForRegen(Norm01(val, knob)));
                    break;
                case "Mix" or "Level" or "Blend":
                    p.Set("mix", Norm01(val, knob));
                    break;
                case "Mod" or "Depth":
                    p.Set("modDepth", Norm01(val, knob));
                    break;
                case "Rate":
                    p.Set("modRateHz", NaturalScaled(val, knob, 0.1f, 5f));
                    break;
            }
        }

        p.ApplyStatic();
        return new DcRigModule(BbdDelay, p.Build());
    }

    /// <summary>The two-tap studio delay (`multitap`). The clean digital delay
    /// has ONE tap, so the rack's second time knob would be
    /// dropped; multitap carries the alternating hard-panned taps that shape is
    /// for. The second tap's exact time is still an approximation — the module
    /// derives its taps from one base interval and a ratio set.</summary>
    private static DcRigModule BuildMultitap(RsGear gear, RsGearCatalog catalog, RsGearOverrides ov, ConversionReport report)
    {
        var p = new RsParamMap(Multitap, ov, gear.GearKey);
        p.Set("taps", 2f);
        p.Set("pan", 1f); // a stereo L/R rack delay IS the hard-alternating case

        foreach (var (pot, val) in gear.Pots())
        {
            catalog.TryGetKnob(gear.GearKey, pot, out var knob);
            switch (pot)
            {
                case "TimeL" or "Time" or "Delay":
                    p.Set("timeMs", Direct(val, knob));
                    break;
                case "Feedback" or "Regen" or "Repeats":
                    p.Set("feedback", Norm01(val, knob));
                    break;
                case "Mix" or "Level" or "Blend":
                    p.Set("mix", Norm01(val, knob));
                    break;
                case "Filter" or "Tone" or "Color":
                    p.Set("tone", Norm01(val, knob));
                    break;
                case "TimeR":
                    report.Add(ConversionNoteKind.Approximated, gear.GearKey,
                        "second tap time approximated — multitap derives its taps from one base interval and a ratio set");
                    break;
            }
        }

        p.ApplyStatic();
        return new DcRigModule(Multitap, p.Build());
    }

    /// <summary>The FDN hall/room (`hallreverb`). It is the only reverb module
    /// with a `diffusion` param, and the RS studio racks carry a Diffusion knob
    /// that must not be dropped — it is the difference between a
    /// chamber and a smear. Wet level still scales by
    /// <see cref="RsReverbMixScale"/> like every other converted reverb.</summary>
    private static DcRigModule BuildHallReverb(RsGear gear, RsGearCatalog catalog, RsGearOverrides ov)
    {
        var p = new RsParamMap(HallReverb, ov, gear.GearKey);

        foreach (var (pot, val) in gear.Pots())
        {
            catalog.TryGetKnob(gear.GearKey, pot, out var knob);
            switch (pot)
            {
                case "Time" or "Decay" or "Size" or "Length" or "Room":
                    // 0.3..8 s, not the module's full 20 s: an RS reverb at its
                    // maximum is a big hall, never a 20-second freeze.
                    p.Set("decayS", NaturalScaled(val, knob, 0.3f, 8f));
                    break;
                case "Depth" or "Diffusion":
                    p.Set("diffusion", Norm01(val, knob));
                    break;
                case "Tone" or "Color":
                    // Brighter ⇒ a HIGHER in-loop damping corner.
                    p.Set("dampingKHz", NaturalScaled(val, knob, 1.5f, 16f));
                    break;
                case "Damp" or "Damping":
                    p.Set("dampingKHz", NaturalScaled(val, knob, 16f, 1.5f));
                    break;
                case "Mix" or "Level" or "Blend" or "Wet":
                    p.Set("mix", ReverbMix(val, knob));
                    break;
            }
        }

        p.SetIfAbsent("mix", RsReverbMixScale * 0.3f);
        p.ApplyStatic(); // `space` (Room/Chamber/Hall/Cathedral) is pinned per key
        return new DcRigModule(HallReverb, p.Build());
    }
}
