// RsDriveMapper: the Distortion category — generic drive / overdrive / fuzz routing and the dedicated circuit models (0.9 gear wave: one circuit model per RS pedal) for the drive-type pedals.
using DotCharter.Tone.Audio.Dsp.Tones;
using static DotCharter.Tone.Audio.Dsp.RsToneConversion.DcRigTargetCatalog;
using static DotCharter.Tone.Audio.Dsp.RsToneConversion.RsKnobMath;

namespace DotCharter.Tone.Audio.Dsp.RsToneConversion;

/// <summary>Maps the drive gear (overdrive, distortion, fuzz, the treble booster and the bit crusher)
/// to the generic drive modules or the pedal's dedicated circuit model.</summary>
internal static class RsDriveMapper
{
    internal static DcRigModule BuildDistortion(RsGear gear, RsGearCatalog catalog, RsGearOverrides ov, ConversionReport report)
    {
        // Explicit drive-module routing first: fuzz-family gear gets the real
        // fuzz/bigmuff/klon module instead of the generic drive approximation,
        // and the 0.9 gear wave added rat / ds1 / hm2 / bassod for the pedals
        // the two generic drive modules only ever approximated.
        if (ov.TryGetTargetModule(gear.GearKey, out var target))
        {
            switch (target)
            {
                case Fuzz or BigMuff or Klon: return BuildFuzzFamily(gear, catalog, ov, target);
                case Rat: return BuildRat(gear, catalog, ov);
                case Ds1: return BuildDs1(gear, catalog, ov);
                case Hm2: return BuildHm2(gear, catalog, ov);
                case BassOd: return BuildBassOd(gear, catalog, ov, report);
            }
        }

        var heavy = ov.IsForcedDistortion(gear.GearKey) ||
                    (!ov.IsForcedOverdrive(gear.GearKey) &&
                     ContainsAny(gear.GearKey, "Fuzz", "Metal", "Rect", "Death", "Grind", "Muff", "Distortion", "Doom"));

        var module = heavy ? Distortion : Overdrive;
        var driveParam = heavy ? "gain" : "drive";
        var p = new RsParamMap(module, ov, gear.GearKey);

        foreach (var (pot, val) in gear.Pots())
        {
            catalog.TryGetKnob(gear.GearKey, pot, out var knob);
            switch (pot)
            {
                case "Gain" or "Drive" or "Distortion" or "Dist" or "Fuzz":
                    p.Set(driveParam, Norm01(val, knob));
                    break;
                case "Tone" or "Filter" or "Contour":
                    p.Set("tone", Norm01(val, knob));
                    break;
                case "Level" or "Output" or "Volume" or "Vol":
                    p.Set("level", Norm01(val, knob));
                    break;
            }
        }

        p.ApplyStatic();
        return new DcRigModule(module, p.Build());
    }

    /// <summary>Maps a fuzz-family drive pedal onto its dedicated module. The
    /// three modules share a drive/tone/level shape under different param ids
    /// (fuzz: fuzz/tone/level, bigmuff: sustain/tone/volume, klon: gain/treble/output).</summary>
    private static DcRigModule BuildFuzzFamily(RsGear gear, RsGearCatalog catalog, RsGearOverrides ov, string module)
    {
        var (driveParam, toneParam, levelParam) = module switch
        {
            BigMuff => ("sustain", "tone", "volume"),
            Klon => ("gain", "treble", "output"),
            _ => ("fuzz", "tone", "level")
        };

        var p = new RsParamMap(module, ov, gear.GearKey);
        foreach (var (pot, val) in gear.Pots())
        {
            catalog.TryGetKnob(gear.GearKey, pot, out var knob);
            switch (pot)
            {
                case "Gain" or "Drive" or "Distortion" or "Dist" or "Fuzz" or "Sustain":
                    p.Set(driveParam, Norm01(val, knob));
                    break;
                case "Tone" or "Filter" or "Contour" or "Treble":
                    p.Set(toneParam, Norm01(val, knob));
                    break;
                case "Level" or "Output" or "Volume" or "Vol":
                    p.Set(levelParam, Norm01(val, knob));
                    break;
            }
        }

        p.ApplyStatic();
        return new DcRigModule(module, p.Build());
    }
    // ================================================================
    // 0.9 gear wave targets (native catalogue 57 → 100)
    //
    // Every builder below exists because the module it emits is a STRICTLY
    // better target than what this converter reached for before it — either a
    // faithful model of the very circuit the RS pedal is (rat / ds1 / hm2 /
    // bassod / bassamp / tubepre / octfuzz / bbddelay / limiter / multiband /
    // optocomp), a module with params the old target simply did not have
    // (hallreverb's `diffusion`, multitap's second tap, svf's filter mode +
    // follower times), or a module for gear that was DROPPED entirely
    // (svf, acousticsim). Routing is data — `targetModule` in
    // rs_gear_overrides.json — so a key moves without touching this file.
    //
    // Knob names here are the RS knob KEY SUFFIX, not the display name: they
    // disagree often (Rack_StudioChamber's "Diffusion" knob has the key suffix
    // `Depth`, Pedal_RingMod's "Rate" is `Attack` and its "Mix" is
    // `Sensitivity`). Read the key, never the label.
    // ================================================================

    /// <summary>ProCo-Rodent-style distortion. <b>`filter` is inverted on
    /// purpose</b> — the real pedal's filter pot is darker clockwise, while
    /// every RS "Tone" is brighter clockwise, so the mapping must flip it or
    /// every converted RAT comes out at the wrong end of its own tone control.</summary>
    private static DcRigModule BuildRat(RsGear gear, RsGearCatalog catalog, RsGearOverrides ov)
    {
        var p = new RsParamMap(Rat, ov, gear.GearKey);
        foreach (var (pot, val) in gear.Pots())
        {
            catalog.TryGetKnob(gear.GearKey, pot, out var knob);
            switch (pot)
            {
                case "Gain" or "Drive" or "Distortion" or "Dist":
                    p.Set("distortion", Norm01(val, knob));
                    break;
                case "Tone" or "Filter" or "Treble":
                    p.Set("filter", 1f - Norm01(val, knob));
                    break;
                case "Level" or "Output" or "Volume" or "Vol":
                    p.Set("volume", Norm01(val, knob));
                    break;
            }
        }

        p.ApplyStatic();
        return new DcRigModule(Rat, p.Build());
    }

    /// <summary>The orange-box distortion (`ds1`): op-amp drive into a passive
    /// tilt tone stack — the same three-knob shape as the RS pedal.</summary>
    private static DcRigModule BuildDs1(RsGear gear, RsGearCatalog catalog, RsGearOverrides ov)
    {
        var p = new RsParamMap(Ds1, ov, gear.GearKey);
        foreach (var (pot, val) in gear.Pots())
        {
            catalog.TryGetKnob(gear.GearKey, pot, out var knob);
            switch (pot)
            {
                case "Gain" or "Drive" or "Distortion" or "Dist":
                    p.Set("dist", Norm01(val, knob));
                    break;
                case "Tone" or "Filter" or "Contour":
                    p.Set("tone", Norm01(val, knob));
                    break;
                case "Level" or "Output" or "Volume" or "Vol":
                    p.Set("level", Norm01(val, knob));
                    break;
            }
        }

        p.ApplyStatic();
        return new DcRigModule(Ds1, p.Build());
    }

    /// <summary>The chainsaw (`hm2`). Its two colour controls are BOOST-only
    /// resonant bells (0…+12 dB each), not a bass/treble pair, so a single RS
    /// Tone knob is mapped as the TILT between them — full clockwise is all
    /// 1 kHz bite, full anticlockwise all 80 Hz chug, and the middle is the
    /// "both knobs at noon" sound the pedal is famous for.</summary>
    private static DcRigModule BuildHm2(RsGear gear, RsGearCatalog catalog, RsGearOverrides ov)
    {
        var p = new RsParamMap(Hm2, ov, gear.GearKey);
        foreach (var (pot, val) in gear.Pots())
        {
            catalog.TryGetKnob(gear.GearKey, pot, out var knob);
            switch (pot)
            {
                case "Gain" or "Drive" or "Distortion" or "Dist":
                    p.Set("dist", Norm01(val, knob));
                    break;
                case "Tone" or "Contour":
                {
                    var t = Norm01(val, knob);
                    p.Set("highDb", t * 12f);
                    p.Set("lowDb", (1f - t) * 12f);
                    break;
                }
                case "Bass" or "Low":
                    p.Set("lowDb", Norm01(val, knob) * 12f);
                    break;
                case "Treble" or "High":
                    p.Set("highDb", Norm01(val, knob) * 12f);
                    break;
                case "Level" or "Output" or "Volume" or "Vol":
                    p.Set("level", Norm01(val, knob));
                    break;
            }
        }

        p.ApplyStatic();
        return new DcRigModule(Hm2, p.Build());
    }

    /// <summary>The bass overdrive / bass DI (`bassod`): a driven leg blended
    /// against a clean leg, with real ±12 dB bass and treble shelves. That
    /// BLEND is the whole point of the circuit and neither generic drive module
    /// has one, so an RS Blend knob would have nothing to land on.</summary>
    private static DcRigModule BuildBassOd(RsGear gear, RsGearCatalog catalog, RsGearOverrides ov, ConversionReport report)
    {
        if (gear.GearKey == RsGameCurves.BassOverdriveKey && RsGameCurves.Current.BassOverdrive is { } game)
            return BuildGameBassOverdrive(gear, catalog, ov, report, game);
        var p = new RsParamMap(BassOd, ov, gear.GearKey);
        var folded = false;
        foreach (var (pot, val) in gear.Pots())
        {
            catalog.TryGetKnob(gear.GearKey, pot, out var knob);
            switch (pot)
            {
                case "Gain" or "Drive" or "Distortion" or "Dist" or "Fuzz":
                    p.Set("drive", Norm01(val, knob));
                    break;
                case "Blend" or "Mix":
                    p.Set("blend", Norm01(val, knob));
                    break;
                case "Bass" or "Low" or "Lo":
                    p.Set("bass", Shelf(val, knob));
                    break;
                case "Tone" or "Treble" or "High" or "Hi":
                    p.Set("treble", Shelf(val, knob));
                    break;
                case "Level" or "Output" or "Volume" or "Vol" or "Master":
                    p.Set("level", Norm01(val, knob));
                    break;
                case "Filter" or "Pres" or "Presence" or "Mid" or "Middle":
                    folded = true;
                    break;
            }
        }

        if (folded)
        {
            report.Add(ConversionNoteKind.Approximated, gear.GearKey,
                "bass drive: filter / presence / mid knob has no bassod param — folded");
        }

        p.ApplyStatic();
        return new DcRigModule(BassOd, p.Build());
    }

    /// <summary><c>dcdsp_bassod.h</c>: the output gain is <c>level</c> x 1.4.</summary>
    private const float BassOdLevelGain = 1.4f;

    /// <summary><c>dcdsp_bassod.h</c>: <c>drive</c> 0..1 is 0..+32 dB into its tanh.</summary>
    private const float BassOdDriveDbSpan = 32f;

    /// <summary>
    ///     <c>Bass_Pedal_BassOverdrive</c> through the game's own bank: a Guitar
    ///     Distortion (Overdrive, ceiling 0.5) whose wet/dry is the Blend and whose
    ///     output gain rides Blend too, in the game's level frame. The game's mix is
    ///     <c>w · o · 0.5 · s / G + (1 - w) · x</c> in rig units (s the shaper's
    ///     normalised output, G the frame); <c>bassod</c> plays
    ///     <c>1.4 · level · (blend · s + (1 - blend) · x)</c>, so the two match when
    ///     <c>1.4 · level</c> is their sum of coefficients and <c>blend</c> the driven
    ///     share of it. At the Hysteria tone's Blend 70 that is a 7 % driven share at
    ///     level 0.2, where the label read gave 70 % at 0.6: a fuzz with the clean
    ///     bass 27 dB under it, against the game's clean-led blend. Drive: the game's
    ///     drive % (0.25 dB per %, dcdsp_rsamp.h's inferred law) plus the frame plus
    ///     the 6 dB between the two shapers' ceilings, over bassod's 32 dB span. Tone
    ///     is the post-EQ's treble cut (0 dB at the top); the Filter knob's low-end
    ///     pre/de-emphasis around the drive has no bassod param and is reported.
    /// </summary>
    private static DcRigModule BuildGameBassOverdrive(
        RsGear gear, RsGearCatalog catalog, RsGearOverrides ov, ConversionReport report, RsBassOverdriveCurves curves)
    {
        var p = new RsParamMap(BassOd, ov, gear.GearKey);
        var blendKnob = KnobOrDefault(gear, catalog, "Blend");
        var wet = curves.WetPct.Evaluate(blendKnob) / 100f;
        var outGain = DbMath.FromDb(curves.OutputDb.Evaluate(blendKnob));
        var frame = DbMath.FromDb(RsGameCurves.GameLevelDb);
        var driven = wet * outGain * RsGameCurves.BassOverdriveShaperCeiling / frame;
        var clean = 1f - wet;
        p.Set("blend", driven / (driven + clean));
        p.Set("level", Math.Clamp((driven + clean) / BassOdLevelGain, 0f, 1f));

        var driveDb = curves.DrivePct.Evaluate(KnobOrDefault(gear, catalog, "Gain")) * 0.25f
                      + RsGameCurves.GameLevelDb + DbMath.ToDb(1f / RsGameCurves.BassOverdriveShaperCeiling, float.NegativeInfinity);
        p.Set("drive", Math.Clamp(driveDb / BassOdDriveDbSpan, 0f, 1f));
        p.Set("treble", Math.Max(-12f, curves.TrebleDb.Evaluate(KnobOrDefault(gear, catalog, "Tone"))));
        p.Set("bass", 0f);
        report.Add(ConversionNoteKind.Approximated, gear.GearKey,
            "bass overdrive: the game's blend and levels; its Filter knob (a low-end emphasis around the drive) has no bassod param — folded");
        p.ApplyStatic();
        return new DcRigModule(BassOd, p.Build());
    }

    /// <summary>The octave-up fuzz (`octfuzz`) — the circuit an RS "octave up"
    /// pedal actually is. The old target was the SUB-octave octaver, i.e. the
    /// wrong direction, and the converter said so in the report every time.</summary>
    internal static DcRigModule BuildOctFuzz(RsGear gear, RsGearCatalog catalog, RsGearOverrides ov)
    {
        var p = new RsParamMap(OctFuzz, ov, gear.GearKey);
        foreach (var (pot, val) in gear.Pots())
        {
            catalog.TryGetKnob(gear.GearKey, pot, out var knob);
            switch (pot)
            {
                case "Mix" or "Blend" or "Octave":
                    p.Set("octave", Norm01(val, knob));
                    break;
                case "Tone" or "Filter":
                    p.Set("tone", Norm01(val, knob));
                    break;
                case "Gain" or "Drive" or "Fuzz":
                    p.Set("fuzz", Norm01(val, knob));
                    break;
                case "Level" or "Output" or "Volume" or "Vol":
                    p.Set("volume", Norm01(val, knob));
                    break;
            }
        }

        p.ApplyStatic();
        return new DcRigModule(OctFuzz, p.Build());
    }

    // ================================================================
    // Gear that maps onto a module that already exists (it would otherwise be
    // dropped or folded). The coverage guide
    // docs/agents/services/rs-tone-coverage.md lists what is still missing.
    // ================================================================

    /// <summary>
    ///     <c>Pedal_RangeBooster</c> is a Rangemaster-style treble booster, and the
    ///     <c>boost</c> module's <c>character</c> = 1 IS that circuit
    ///     (<c>dcdsp_boost.h</c>: the ~700 Hz input thinning plus the germanium-ish
    ///     squash). Its one knob, "Boost!", is the amount: RS percent onto the
    ///     module's 0..24 dB.
    /// </summary>
    internal static DcRigModule BuildTrebleBooster(RsGear gear, RsGearCatalog catalog, RsGearOverrides ov)
    {
        var p = new RsParamMap(Boost, ov, gear.GearKey);
        foreach (var (pot, val) in gear.Pots())
        {
            catalog.TryGetKnob(gear.GearKey, pot, out var knob);
            if (pot is "Boost" or "Gain" or "Level")
                p.Set("gainDb", NaturalScaled(val, knob, 0f, 24f));
        }

        p.Set("character", 1f);
        p.Set("tilt", 0f);
        p.ApplyStatic();
        return new DcRigModule(Boost, p.Build());
    }

    /// <summary>
    ///     <c>Pedal_BitCruncher</c> onto <c>bitcrusher</c>, through the game's own bank:
    ///     the pedal is a McDSP FutzBox — input +10 dB, a distortion at
    ///     Amount 66 % that saturates the signal BEFORE it is crushed, the Lo-Fi
    ///     section, output -14 dB on the crushed path only, Mix as its wet/dry. Its
    ///     knob KEYS disagree with their labels (like the ring mod's): "Bit Depth" is
    ///     <c>FilterType</c>, "Downsample" <c>Release</c>, "Filter" <c>Attack</c> (the
    ///     Lo-Fi anti-alias filter, UP = less of it) and "Rectify" <c>Sens</c> (the
    ///     distortion's rectifier, DOWN = more of it). The FutzBox stages run in the
    ///     game's level frame (<see cref="RsGameCurves.GameLevelDb" />), so the
    ///     crushed layer sits under the dry bass at the level the game gives it.
    ///     Without the distortion, the output gain, Filter and Rectify the result is
    ///     a raw 4-bit crush of the quiet rig signal, as loud as the dry.
    /// </summary>
    internal static DcRigModule BuildBitCrusher(RsGear gear, RsGearCatalog catalog, RsGearOverrides ov, ConversionReport report)
    {
        var p = new RsParamMap(BitCrusher, ov, gear.GearKey);
        p.Set("bits", RsGameCurves.BitCruncherBits(KnobOrDefault(gear, catalog, "FilterType")));
        p.Set("downsample", RsGameCurves.BitCruncherDownsampleFactor(KnobOrDefault(gear, catalog, "Release")));
        if (RsGameCurves.Current.BitCruncher is { } game)
        {
            p.Set("mix", game.MixPct.Evaluate(KnobOrDefault(gear, catalog, "Mix")) / 100f);
            p.Set("filter", game.FilterPct.Evaluate(KnobOrDefault(gear, catalog, "Attack")));
            p.Set("rectify", game.RectifyPct.Evaluate(KnobOrDefault(gear, catalog, "Sens")));
            p.Set("drive", game.DrivePct);
            p.Set("intensity", game.IntensityPct);
            p.Set("inputDb", game.InputDb + RsGameCurves.GameLevelDb);
            p.Set("outputDb", game.OutputDb - RsGameCurves.GameLevelDb);
            report.Add(ConversionNoteKind.Approximated, gear.GearKey,
                "bit cruncher: the game's FutzBox — its distortion and Lo-Fi filter laws are inferred (unpublished)");
        }
        else
        {
            // No install to read the FutzBox from: bits, rate and Mix by their
            // labels; the module's own saturation and levels.
            catalog.TryGetKnob(gear.GearKey, "Mix", out var mixKnob);
            p.Set("mix", Norm01(KnobOrDefault(gear, catalog, "Mix"), mixKnob));
            report.Add(ConversionNoteKind.Approximated, gear.GearKey,
                "bit cruncher: generic mapping (bits, rate and mix by their labels); the game's own stages need a Rocksmith 2014 installation");
        }

        p.ApplyStatic();
        return new DcRigModule(BitCrusher, p.Build());
    }
}
