// RsDynamicsMapper: the Dynamics category — compressors, limiter, multiband, opto, sustainer, and the gear mapped through the game's own curves (Pedal_Compression, Bass_Pedal_MBComp).
using DotCharter.Tone.Audio.Dsp.Tones;
using static DotCharter.Tone.Audio.Dsp.RsToneConversion.DcRigTargetCatalog;
using static DotCharter.Tone.Audio.Dsp.RsToneConversion.RsKnobMath;

namespace DotCharter.Tone.Audio.Dsp.RsToneConversion;

/// <summary>Maps the Dynamics gear: the generic compressor, the sustainer, limiter, multiband and opto
/// models, and the compressors that run on the game's own curves.</summary>
internal static class RsDynamicsMapper
{
    internal static DcRigModule BuildDynamics(RsGear gear, RsGearCatalog catalog, RsGearOverrides ov, ConversionReport report)
    {
        // 0.9 gear wave: a limiter, a multiband compressor and an optical
        // compressor exist now, so the three RS pedals whose whole identity is
        // one of those stop being generic studio compressors.
        if (ov.TryGetTargetModule(gear.GearKey, out var target))
        {
            switch (target)
            {
                case Limiter: return BuildLimiter(gear, catalog, ov);
                case Multiband when gear.GearKey == RsGameCurves.MbCompKey && RsGameCurves.Current.MbComp is { } mbComp:
                    return BuildMbComp(gear, catalog, report, mbComp);
                case Multiband: return BuildMultiband(gear, catalog, ov, report);
                case OptoComp: return BuildOptoComp(gear, catalog, ov, report);
                case Compressor when gear.GearKey == RsGameCurves.CompressionKey && RsGameCurves.Current.Compression is { } curves:
                    return BuildWwiseCompressor(gear, catalog, ov, curves);
            }
        }

        // Squishy sustain-style pedals (steered per key via the overrides table)
        // are a sustainer, not a studio compressor.
        if (ov.IsForcedSustainer(gear.GearKey) || ContainsAny(gear.GearKey, "Sustain"))
            return BuildSustainer(gear, catalog);

        var gate = ContainsAny(gear.GearKey, "Gate", "NoiseGate");
        var module = gate ? Gate : Compressor;
        var p = new RsParamMap(module, null, gear.GearKey);

        foreach (var (pot, val) in gear.Pots())
        {
            catalog.TryGetKnob(gear.GearKey, pot, out var knob);
            if (gate)
            {
                switch (pot)
                {
                    case "Threshold" or "Thresh" or "Sens" or "Sensitivity":
                        p.Set("thresholdDb", knob is { UnitType: RsKnobUnit.Db }
                            ? Direct(val, knob)
                            : NaturalScaled(val, knob, -80f, 0f));
                        break;
                    case "Decay" or "Release":
                        p.Set("releaseMs", Direct(val, knob));
                        break;
                    case "Rate":
                        // Pedal_NoiseGate's "Rate" (1..100) is how fast it closes:
                        // faster = shorter release, the same DESCENDING reading the
                        // limiter's Rate gets (500 .. 5 ms).
                        p.Set("releaseMs", NaturalScaled(val, knob, 500f, 5f));
                        break;
                    case "Attack":
                        p.Set("attackMs", Direct(val, knob));
                        break;
                }
            }
            else
            {
                switch (pot)
                {
                    case "Threshold" or "Thresh":
                        p.Set("thresholdDb", knob is { UnitType: RsKnobUnit.Db }
                            ? Direct(val, knob)
                            : NaturalScaled(val, knob, -60f, 0f));
                        break;
                    case "Ratio":
                        p.Set("ratio", knob is { UnitType: RsKnobUnit.Enum } or null
                            ? NaturalScaled(val, knob, 1f, 20f)
                            : Direct(val, knob));
                        break;
                    case "Comp" or "Compress" or "Sustain" or "Sens" or "Amount":
                        p.Set("ratio", NaturalScaled(val, knob, 1f, 20f));
                        break;
                    case "Attack":
                        p.Set("attackMs", Direct(val, knob));
                        break;
                    case "Release":
                        p.Set("releaseMs", Direct(val, knob));
                        break;
                    case "Level" or "Gain" or "Makeup" or "Output":
                        p.Set("makeupDb", NaturalScaled(val, knob, 0f, 24f));
                        break;
                }
            }
        }

        return new DcRigModule(module, p.Build());
    }

    private static DcRigModule BuildSustainer(RsGear gear, RsGearCatalog catalog)
    {
        var p = new RsParamMap(Sustainer, null, gear.GearKey);

        foreach (var (pot, val) in gear.Pots())
        {
            catalog.TryGetKnob(gear.GearKey, pot, out var knob);
            switch (pot)
            {
                case "Sustain" or "Comp" or "Compress" or "Smash" or "Sens" or "Amount":
                    p.Set("sustain", Norm01(val, knob));
                    break;
                case "Attack" or "Rate":
                    p.Set("attack", Norm01(val, knob));
                    break;
                case "Tone":
                    p.Set("tone", Norm01(val, knob));
                    break;
                case "Level" or "Output" or "Volume" or "Gain" or "Makeup":
                    p.Set("level", Norm01(val, knob));
                    break;
            }
        }

        return new DcRigModule(Sustainer, p.Build());
    }

    /// <summary>A pedal limiter (`limiter`). The RS knob is literally "Limit",
    /// and a limiter is not a 4:1 studio compressor: more Limit means a LOWER
    /// ceiling, and a higher Rate ("Speed") means a SHORTER release, so both
    /// knobs map descending.</summary>
    private static DcRigModule BuildLimiter(RsGear gear, RsGearCatalog catalog, RsGearOverrides ov)
    {
        var p = new RsParamMap(Limiter, ov, gear.GearKey);
        foreach (var (pot, val) in gear.Pots())
        {
            catalog.TryGetKnob(gear.GearKey, pot, out var knob);
            switch (pot)
            {
                case "Limit" or "Threshold" or "Thresh" or "Comp":
                    p.Set("ceilingDb", NaturalScaled(val, knob, 0f, -20f));
                    break;
                case "Rate" or "Speed" or "Release":
                    p.Set("releaseMs", NaturalScaled(val, knob, 500f, 5f));
                    break;
                case "Level" or "Gain" or "Makeup" or "Output":
                    p.Set("gainDb", NaturalScaled(val, knob, 0f, 12f));
                    break;
            }
        }

        p.ApplyStatic();
        return new DcRigModule(Limiter, p.Build());
    }

    /// <summary>A multiband bass compressor (`multiband`). The one RS pedal
    /// that says "multiband" on the tin drove a single-band studio compressor
    /// before this, which discarded its Transition Band knob entirely — that
    /// knob IS a crossover and now sets one. For <c>Bass_Pedal_MBComp</c> this is the
    /// generic path only: with an install it is the game's own chain fitted onto a
    /// <c>compressor</c> (<see cref="BuildMbComp" />), and without one the report
    /// says the labels were read instead.</summary>
    private static DcRigModule BuildMultiband(RsGear gear, RsGearCatalog catalog, RsGearOverrides ov, ConversionReport report)
    {
        if (gear.GearKey == RsGameCurves.MbCompKey)
        {
            report.Add(ConversionNoteKind.Fallback, gear.GearKey,
                "MB Comp: the game's own model is read from a Rocksmith 2014 install; without one it is converted by its knob labels");
        }

        var p = new RsParamMap(Multiband, ov, gear.GearKey);
        foreach (var (pot, val) in gear.Pots())
        {
            catalog.TryGetKnob(gear.GearKey, pot, out var knob);
            switch (pot)
            {
                case "Compress" or "Compression" or "Comp" or "Amount":
                {
                    var ratio = NaturalScaled(val, knob, 1f, 20f);
                    p.Set("lowRatio", ratio);
                    p.Set("midRatio", ratio);
                    p.Set("highRatio", ratio);
                    break;
                }
                case "Rate" or "Recovery" or "Release" or "Speed":
                    p.Set("releaseMs", NaturalScaled(val, knob, 1000f, 5f));
                    break;
                case "Filter" or "Transition" or "Crossover":
                    // Hz knob: passes through and clamps to the module's 60..500.
                    p.Set("lowXoverHz", Direct(val, knob));
                    break;
                case "Attack":
                    p.Set("attackMs", Direct(val, knob));
                    break;
            }
        }

        p.ApplyStatic();
        return new DcRigModule(Multiband, p.Build());
    }

    /// <summary>The squashy always-on pedal compressor (`optocomp`). Its
    /// ballistics are the light cell's own — that is what makes an opto comp
    /// one — so an RS Attack/Release pair has nowhere to go and the report says
    /// so rather than pretending the values survived.</summary>
    private static DcRigModule BuildOptoComp(RsGear gear, RsGearCatalog catalog, RsGearOverrides ov, ConversionReport report)
    {
        var p = new RsParamMap(OptoComp, ov, gear.GearKey);
        var folded = false;
        foreach (var (pot, val) in gear.Pots())
        {
            catalog.TryGetKnob(gear.GearKey, pot, out var knob);
            switch (pot)
            {
                case "Comp" or "Compression" or "Compress" or "Sustain" or "Amount" or "Smash":
                    p.Set("peakReduction", Norm01(val, knob));
                    break;
                case "Level" or "Gain" or "Makeup" or "Output":
                    p.Set("gainDb", NaturalScaled(val, knob, 0f, 24f));
                    break;
                case "Tone":
                    p.Set("emphasis", Norm01(val, knob));
                    break;
                case "Attack" or "Release":
                    folded = true;
                    break;
            }
        }

        if (folded)
        {
            report.Add(ConversionNoteKind.Approximated, gear.GearKey,
                "optical compressor: attack/release folded — the light cell's own ballistics are the effect");
        }

        p.ApplyStatic();
        return new DcRigModule(OptoComp, p.Build());
    }

    // --------------------------------------------------- Pedal_Compression

    /// <summary>
    ///     <c>Pedal_Compression</c> (164 tones) is the Audiokinetic Wwise Compressor in
    ///     the game's bank — a plain feed-forward threshold / ratio / attack / release
    ///     compressor, which is what the <c>compressor</c> module is. The OPTICAL
    ///     compressor would be wrong here: its light-cell ballistics have no attack or
    ///     release, so both knobs would fold. Attack and Release land 1:1 (the bank
    ///     maps both linearly onto their labels), and the Compression knob drives the
    ///     three params the bank hangs on it — threshold, ratio and output gain (the
    ///     pedal has no level knob). The ratio's top end (20.09:1) is held at the
    ///     module's 20:1. Knee and detector stay the module's: the Wwise Compressor
    ///     exposes neither.
    /// </summary>
    private static DcRigModule BuildWwiseCompressor(RsGear gear, RsGearCatalog catalog, RsGearOverrides ov, RsCompressionCurves curves)
    {
        var p = new RsParamMap(Compressor, ov, gear.GearKey);
        var comp = KnobOrDefault(gear, catalog, "Comp");
        p.Set("thresholdDb", curves.ThresholdDb.Evaluate(comp));
        p.Set("ratio", curves.Ratio.Evaluate(comp));
        p.Set("makeupDb", curves.OutputGainDb.Evaluate(comp));
        p.Set("attackMs", curves.AttackMs.Evaluate(KnobOrDefault(gear, catalog, "Attack")));
        p.Set("releaseMs", curves.ReleaseMs.Evaluate(KnobOrDefault(gear, catalog, "Release")));
        p.ApplyStatic();
        return new DcRigModule(Compressor, p.Build());
    }

    // ---------------------------------------------------- Bass_Pedal_MBComp

    /// <summary><c>Bass_Pedal_MBComp</c> with an install: one broadband
    /// <c>compressor</c> fitted to the pedal's own chain (<see cref="RsMbCompModel" />).</summary>
    private static DcRigModule BuildMbComp(RsGear gear, RsGearCatalog catalog, ConversionReport report, RsMbCompModel model)
    {
        var notes = new List<string>();
        var p = model.CompressorParams(KnobOrDefault(gear, catalog, "Compress"), KnobOrDefault(gear, catalog, "Rate"), notes);
        foreach (var note in notes) report.Add(ConversionNoteKind.Approximated, gear.GearKey, note);
        return new DcRigModule(Compressor, p);
    }
}
