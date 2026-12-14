// RsFilterMapper: the Filter category — EQs (parametric, graphic, Rack_StudioEQ on the game's own curves), wah, envelope filter, the state-variable filter, Pedal_LoFiFilter, Pedal_BassEmulator, the acoustic simulators (Pedal_AcousticEmulator's Mid-range / Mid Frequency band through the game's own bank), and the second node a gear may add after its first (BuildCompanion).
using System.Globalization;
using DotCharter.Tone.Audio.Dsp.Tones;
using static DotCharter.Tone.Audio.Dsp.RsToneConversion.DcRigTargetCatalog;
using static DotCharter.Tone.Audio.Dsp.RsToneConversion.RsDriveMapper;
using static DotCharter.Tone.Audio.Dsp.RsToneConversion.RsKnobMath;

namespace DotCharter.Tone.Audio.Dsp.RsToneConversion;

/// <summary>Maps the Filter gear (EQs, wah, envelope filter, state-variable filter, lo-fi, bass and
/// acoustic emulators) and the companion node some gear adds after its first.</summary>
internal static class RsFilterMapper
{
    internal static DcRigModule? BuildFilter(RsGear gear, RsGearCatalog catalog, RsGearOverrides ov, ConversionReport report)
    {
        // 0.9 gear wave / gap close: the envelope-swept synth filters and the
        // acoustic emulator were SKIPPED outright (no EQ gain band ⇒ the
        // "non-EQ filter with no equivalent" drop below). They have modules now.
        if (ov.TryGetTargetModule(gear.GearKey, out var target))
        {
            switch (target)
            {
                case Svf when gear.GearKey == RsGameCurves.LoFiFilterKey && RsGameCurves.Current.LoFi is { } lofi:
                    return BuildLoFiFilter(gear, catalog, report, lofi);
                case Svf: return BuildSvf(gear, catalog, ov);
                case AcousticSim: return BuildAcousticSim(gear, catalog, ov, report);
                case Boost: return BuildTrebleBooster(gear, catalog, ov);
                case BitCrusher: return BuildBitCrusher(gear, catalog, ov, report);
                case Harmonizer when gear.GearKey == RsGameCurves.BassEmulatorKey && RsGameCurves.Current.BassEmulator is not null:
                    return BuildBassEmulator(gear, ov);
            }
        }

        // The most-used gear in the library, mapped through the game's own curves.
        if (gear.GearKey == RsGameCurves.StudioEqKey && RsGameCurves.Current.StudioEq is { } studioEq)
            return BuildStudioEq(gear, catalog, ov, studioEq);

        // Envelope-followed filters first (AutoWah contains "Wah" too), then
        // pedal wahs, then graphic EQs, then the parametric 3-band fallback.
        if (ContainsAny(gear.GearKey, "AutoFilter", "AutoWah", "Envelope"))
            return BuildEnvFilter(gear, catalog);
        if (ContainsAny(gear.GearKey, "Wah", "Talk"))
            return BuildWah(gear, catalog);
        if (TryBuildGraphicEq(gear, catalog, out var graphicEq))
            return graphicEq;

        var p = new RsParamMap(Eq, ov, gear.GearKey);

        // Track whether any GAIN band matched — a real EQ is defined by its
        // gain bands; freq/Q without a gain band is not an EQ.
        // Low band.
        var anyBand = SetBandGain(gear, catalog, p, "lowGainDb", "Bass", "Low");
        SetBandFreq(gear, catalog, p, report, "lowFreq", "BassFreq", "LowFreq");

        // Mid band: prefer LoMid/Mid; fold HiMid as an approximation if the mid
        // gain is already taken.
        // Mid band: LoMid/Mid. A HiMid next to it is NOT folded any more: it
        // gets an `eq` of its own (BuildHiMidBand), because the `eq` module has
        // one bell and Rack_StudioEQ — the most-used gear in the owner's library,
        // 418 of 580 tones, HiMid moved in 375 of them — has two.
        var midSet = SetBandGain(gear, catalog, p, "midGainDb", "LoMid", "Mid", "Middle");
        anyBand |= midSet;
        if (!midSet)
        {
            anyBand |= SetBandGain(gear, catalog, p, "midGainDb", "HiMid");
            SetBandFreq(gear, catalog, p, report, "midFreq", "HiMidFreq");
            SetBandQ(gear, catalog, p, "midQ", "HiMidQ");
        }
        else
        {
            SetBandFreq(gear, catalog, p, report, "midFreq", "LoMidFreq", "MidFreq");
            SetBandQ(gear, catalog, p, "midQ", "LoMidQ", "MidQ");
        }

        // High band.
        anyBand |= SetBandGain(gear, catalog, p, "highGainDb", "Treble", "High");
        SetBandFreq(gear, catalog, p, report, "highFreq", "TrebleFreq", "HighFreq");

        // A Filter-category pedal that matched NO EQ band (e.g. BobFilter,
        // BitCrusher, SynthFilter, RingMod, RangeBooster) is not an EQ — don't
        // emit a no-op eq that silently does nothing; skip it and say so, so the
        // ConversionReport is honest about what wasn't reproduced.
        if (!anyBand)
        {
            report.Add(ConversionNoteKind.Skipped, gear.GearKey, "non-EQ filter/effect with no equivalent module — skipped");
            return null;
        }

        return new DcRigModule(Eq, p.Build());
    }

    private static DcRigModule BuildWah(RsGear gear, RsGearCatalog catalog)
    {
        var p = new RsParamMap(Wah, null, gear.GearKey);

        foreach (var (pot, val) in gear.Pots())
        {
            catalog.TryGetKnob(gear.GearKey, pot, out var knob);
            switch (pot)
            {
                case "Pedal" or "Position":
                    p.Set("position", Norm01(val, knob));
                    break;
                case "Sens" or "Sensitivity":
                    p.Set("sensitivity", Norm01(val, knob));
                    break;
                case "Auto":
                    // RS enum OFF/ON → the module's manual/auto sweep mode.
                    p.Set("mode", MathF.Round(val));
                    break;
                case "Res" or "Resonance" or "Q":
                    p.Set("resonance", Norm01(val, knob));
                    break;
                case "Mix" or "Level" or "Blend":
                    p.Set("mix", Norm01(val, knob));
                    break;
                    // Speed (auto-sweep rate) / Attack / Release have no wah param — folded.
            }
        }

        return new DcRigModule(Wah, p.Build());
    }

    private static DcRigModule BuildEnvFilter(RsGear gear, RsGearCatalog catalog)
    {
        var p = new RsParamMap(EnvFilter, null, gear.GearKey);

        foreach (var (pot, val) in gear.Pots())
        {
            catalog.TryGetKnob(gear.GearKey, pot, out var knob);
            switch (pot)
            {
                case "Sens" or "Sensitivity":
                    p.Set("sensitivity", Norm01(val, knob));
                    break;
                case "Res" or "Resonance" or "Q":
                    p.Set("resonance", Norm01(val, knob));
                    break;
                case "Mix" or "Level" or "Blend":
                    p.Set("mix", Norm01(val, knob));
                    break;
                    // Attack / Release / FilterType have no envfilter param — folded.
            }
        }

        return new DcRigModule(EnvFilter, p.Build());
    }

    // ---------------------------------------------------------- graphic EQ

    private static readonly (float Hz, string Param)[] GraphicEqBands =
    [
        (31f, "band31"), (63f, "band63"), (125f, "band125"), (250f, "band250"),
        (500f, "band500"), (1000f, "band1k"), (2000f, "band2k"), (4000f, "band4k"),
        (8000f, "band8k"), (16000f, "band16k")
    ];

    /// <summary>Detects the two RS graphic-EQ shapes and maps each gear band's
    /// gain onto the NEAREST (log-distance) band of the 10-band graphiceq module:
    /// numeric pot suffixes ARE the centre frequency (Pedal_EQ5/EQ8,
    /// Bass_Pedal_BassEQ8: <c>"63": -6</c>), and named dB bands with a
    /// <c>&lt;Band&gt;Freq</c> partner knob (Rack_StudioGraphicEQ) place their
    /// gain at the partner's frequency value. Not a graphic EQ ⇒ false.</summary>
    private static bool TryBuildGraphicEq(RsGear gear, RsGearCatalog catalog, out DcRigModule? module)
    {
        module = null;
        var bands = new List<(float Hz, float GainDb)>();

        foreach (var (pot, val) in gear.Pots())
        {
            if (float.TryParse(pot, NumberStyles.Float, CultureInfo.InvariantCulture, out var hz) && hz >= 20f)
                bands.Add((hz, val));
        }

        if (bands.Count == 0 && ContainsAny(gear.GearKey, "GraphicEQ"))
        {
            foreach (var (pot, val) in gear.Pots())
            {
                if (pot.EndsWith("Freq", StringComparison.Ordinal)) continue;
                if (!gear.TryGetKnob(pot + "Freq", out var freq)) continue;
                catalog.TryGetKnob(gear.GearKey, pot + "Freq", out var freqKnob);
                var hz = Direct(freq, freqKnob); // khz → Hz
                if (hz >= 20f) bands.Add((hz, val));
            }
        }

        if (bands.Count < 2) return false;

        // Sorted by frequency so a two-bands-fold-to-one collision resolves
        // deterministically (the higher band wins) regardless of JSON order.
        bands.Sort((a, b) => a.Hz.CompareTo(b.Hz));
        var p = new RsParamMap(GraphicEq, null, gear.GearKey);
        foreach (var (hz, gainDb) in bands)
            p.Set(NearestGraphicEqBand(hz), gainDb); // dB passthrough, clamped ±12

        if (gear.TryGetKnob("Level", out var level) || gear.TryGetKnob("Volume", out level))
            p.Set("level", level);

        module = new DcRigModule(GraphicEq, p.Build());
        return true;
    }

    private static string NearestGraphicEqBand(float hz)
    {
        var best = GraphicEqBands[0].Param;
        var bestDist = float.MaxValue;
        foreach (var (bandHz, param) in GraphicEqBands)
        {
            var d = MathF.Abs(MathF.Log(hz / bandHz));
            if (d < bestDist)
            {
                bestDist = d;
                best = param;
            }
        }

        return best;
    }

    /// <summary>An envelope-swept multimode filter (`svf`). The three RS synth
    /// filters were <b>SKIPPED OUTRIGHT</b> before this (Filter category, no EQ
    /// gain band ⇒ dropped), and they are a shape-for-shape match: sensitivity,
    /// follower attack/release, a low-pass/band-pass/high-pass selector and a
    /// wet mix.</summary>
    private static DcRigModule BuildSvf(RsGear gear, RsGearCatalog catalog, RsGearOverrides ov)
    {
        var p = new RsParamMap(Svf, ov, gear.GearKey);
        p.Set("source", 2f); // Envelope — these pedals have no manual/LFO mode

        foreach (var (pot, val) in gear.Pots())
        {
            catalog.TryGetKnob(gear.GearKey, pot, out var knob);
            switch (pot)
            {
                case "Sens" or "Sensitivity":
                    p.Set("envSens", Norm01(val, knob));
                    break;
                case "Attack":
                    p.Set("envAttackMs", Direct(val, knob));
                    break;
                case "Release":
                    p.Set("envReleaseMs", Direct(val, knob));
                    break;
                case "Filter" or "FilterType" or "Type":
                    // RS enum 0/1/2 = low-pass / band-pass / high-pass, the same
                    // order as the module's first three modes.
                    p.Set("mode", MathF.Round(val));
                    break;
                case "Mix" or "Res" or "Blend" or "Level":
                    p.Set("mix", Norm01(val, knob));
                    break;
            }
        }

        p.ApplyStatic();
        return new DcRigModule(Svf, p.Build());
    }

    /// <summary>The acoustic emulator. `acousticsim` has existed since the
    /// 0.15.2 wave; this key matched no branch and was SKIPPED as a "non-EQ
    /// filter with no equivalent module", which was never true.</summary>
    private static DcRigModule BuildAcousticSim(RsGear gear, RsGearCatalog catalog, RsGearOverrides ov, ConversionReport report)
    {
        // Mid / MidShift are the game's mid band: a notch node right after this one
        // (BuildAcousticEmulatorMid).
        var p = new RsParamMap(AcousticSim, ov, gear.GearKey);
        foreach (var (pot, val) in gear.Pots())
        {
            catalog.TryGetKnob(gear.GearKey, pot, out var knob);
            switch (pot)
            {
                case "Body":
                    p.Set("body", Norm01(val, knob));
                    break;
                case "Tone" or "Treble" or "Brightness":
                    p.Set("brightness", Norm01(val, knob));
                    break;
                case "Mix" or "Blend":
                    p.Set("mix", Norm01(val, knob));
                    break;
            }
        }

        p.ApplyStatic();
        return new DcRigModule(AcousticSim, p.Build());
    }
    /// <summary>
    ///     The node a gear adds right after its first one, or null. One gear, two
    ///     nodes, where one of our modules has half of what the gear does:
    ///     <list type="bullet">
    ///         <item><c>eq</c>: a four-band parametric's second bell (<see cref="BuildHiMidBand" />);</item>
    ///         <item><c>svf</c> from <c>Pedal_LoFiFilter</c>: the high-cut half (the first node is the low cut);</item>
    ///         <item><c>harmonizer</c> from <c>Pedal_BassEmulator</c>: the octave voice's filter.</item>
    ///     </list>
    /// </summary>
    internal static DcRigModule? BuildCompanion(RsGear gear, DcRigModule first, RsGearCatalog catalog, ConversionReport report)
        => first.ModuleTypeId switch
        {
            Eq => BuildHiMidBand(gear, catalog, report),
            Svf when gear.GearKey == RsGameCurves.LoFiFilterKey && RsGameCurves.Current.LoFi is { } lofi => BuildLoFiHighCut(gear, catalog, lofi),
            Harmonizer when gear.GearKey == RsGameCurves.BassEmulatorKey && RsGameCurves.Current.BassEmulator is { } be
                => BuildBassEmulatorFilter(gear, catalog, be),
            AcousticSim when gear.GearKey == RsGameCurves.AcousticEmulatorKey && RsGameCurves.Current.Acoustic is { } ac
                => BuildAcousticEmulatorMid(gear, catalog, report, ac),
            _ => null
        };

    /// <summary>
    ///     The second bell of a four-band parametric (<c>Rack_StudioEQ</c>: Bass,
    ///     Low-Mid, High-Mid, Treble): an <c>eq</c> whose mid band is the HiMid and
    ///     whose shelves stay at 0 dB, which the core skips outright. Null unless
    ///     the gear has BOTH a low/plain mid and a HiMid gain — with no other mid,
    ///     <see cref="BuildFilter" /> puts the HiMid on the first node's bell.
    /// </summary>
    private static DcRigModule? BuildHiMidBand(RsGear gear, RsGearCatalog catalog, ConversionReport report)
    {
        if (!HasAny(gear, "HiMid") || !HasAny(gear, "LoMid", "Mid", "Middle")) return null;
        if (gear.GearKey == RsGameCurves.StudioEqKey && RsGameCurves.Current.StudioEq is { } eq) return BuildStudioEqHiMid(gear, catalog, eq);

        var p = new RsParamMap(Eq, null, gear.GearKey);
        SetBandGain(gear, catalog, p, "midGainDb", "HiMid");
        SetBandFreq(gear, catalog, p, report, "midFreq", "HiMidFreq");
        SetBandQ(gear, catalog, p, "midQ", "HiMidQ");
        p.Set("lowGainDb", 0f);
        p.Set("highGainDb", 0f);
        return new DcRigModule(Eq, p.Build());
    }

    // ------------------------------------------------------- Rack_StudioEQ

    /// <summary>
    ///     <c>Rack_StudioEQ</c> (418 of the library's 580 tones): Bass shelf, Low-Mid
    ///     bell and Treble shelf on one <c>eq</c>; the High-Mid bell is the companion
    ///     (<see cref="BuildHiMidBand" />). Frequencies and Q go through the GAME'S
    ///     curves (<see cref="RsGameCurves" />): the knob labels are not the corners
    ///     (Bass Freq. 120, the default, is a 39 Hz shelf; Q Wide/Narrow is 0.8 / 2.5).
    ///     Gains are passed through in dB — the game's gain curves are S-curves of
    ///     unpublished shape, and their ends are the labelled ±12 dB.
    /// </summary>
    private static DcRigModule BuildStudioEq(RsGear gear, RsGearCatalog catalog, RsGearOverrides ov, RsStudioEqCurves eq)
    {
        var p = new RsParamMap(Eq, ov, gear.GearKey);
        SetBandGain(gear, catalog, p, "lowGainDb", "Bass");
        p.Set("lowFreq", eq.BassFreqHz.Evaluate(KnobOrDefault(gear, catalog, "BassFreq")));
        SetBandGain(gear, catalog, p, "midGainDb", "LoMid");
        p.Set("midFreq", eq.LoMidFreqHz.Evaluate(KnobOrDefault(gear, catalog, "LoMidFreq")));
        p.Set("midQ", eq.Q.Evaluate(KnobOrDefault(gear, catalog, "LoMidQ")));
        SetBandGain(gear, catalog, p, "highGainDb", "Treble");
        p.Set("highFreq", eq.TrebleFreqHz.Evaluate(KnobOrDefault(gear, catalog, "TrebleFreq")));
        p.ApplyStatic();
        return new DcRigModule(Eq, p.Build());
    }

    /// <summary>Rack_StudioEQ's High-Mid bell through the game's curves; shelves at
    /// 0 dB, which the core skips.</summary>
    private static DcRigModule BuildStudioEqHiMid(RsGear gear, RsGearCatalog catalog, RsStudioEqCurves eq)
    {
        var p = new RsParamMap(Eq, null, gear.GearKey);
        SetBandGain(gear, catalog, p, "midGainDb", "HiMid");
        p.Set("midFreq", eq.HiMidFreqHz.Evaluate(KnobOrDefault(gear, catalog, "HiMidFreq")));
        p.Set("midQ", eq.Q.Evaluate(KnobOrDefault(gear, catalog, "HiMidQ")));
        p.Set("lowGainDb", 0f);
        p.Set("highGainDb", 0f);
        return new DcRigModule(Eq, p.Build());
    }

    // ---------------------------------------------------- Pedal_LoFiFilter

    /// <summary>
    ///     <c>Pedal_LoFiFilter</c> (13 tones): a low cut and a
    ///     high cut, as two manual <c>svf</c> nodes — this one the low cut (high-pass),
    ///     the companion the high cut. Corners from the game's own curves: Lo Cut
    ///     (key <c>Mix</c>) 50 → 1000 Hz, Hi Cut (key <c>FilterType</c>) 18 kHz → 1 kHz,
    ///     both "up = more cut" (defaults: a ~695 Hz low cut, a ~15 kHz high cut).
    ///     The game's plug-in is a custom one whose other parameters (and so its
    ///     slopes) are not decodable, so each half is a 2-pole Butterworth
    ///     (resonance 0 = Q 0.707) — reported. The whole Hi Cut range lands: the svf
    ///     designs its corner under 0.9 x Nyquist (19.8 kHz at 44.1 kHz); a design
    ///     that clamps at a quarter of the rate would pin every knob value under
    ///     ~48, the default 30 included, at 12 kHz.
    /// </summary>
    private static DcRigModule BuildLoFiFilter(RsGear gear, RsGearCatalog catalog, ConversionReport report, RsLoFiCurves curves)
    {
        report.Add(ConversionNoteKind.Approximated, gear.GearKey,
            "lo-fi filter: both corners follow the game's own knob curves, but its plug-in's slopes are not decodable (two 2-pole filters)");
        return ManualSvf(gear, SvfHighPass, curves.LoCutHz.Evaluate(KnobOrDefault(gear, catalog, "Mix")));
    }

    private static DcRigModule BuildLoFiHighCut(RsGear gear, RsGearCatalog catalog, RsLoFiCurves curves)
        => ManualSvf(gear, SvfLowPass, curves.HiCutHz.Evaluate(KnobOrDefault(gear, catalog, "FilterType")));

    /// <summary><c>svf</c> mode indices (FilterGear.cpp's labels).</summary>
    private const float SvfLowPass = 0f, SvfHighPass = 2f;

    private static DcRigModule ManualSvf(RsGear gear, float mode, float cutoffHz)
    {
        var p = new RsParamMap(Svf, null, gear.GearKey);
        p.Set("mode", mode);
        p.Set("source", 0f);   // Manual: a fixed corner, no sweep
        p.Set("cutoffHz", cutoffHz);
        p.Set("resonance", 0f); // Q = 0.707 * 28^0: Butterworth
        p.Set("drive", 0f);
        p.Set("mix", 1f);
        return new DcRigModule(Svf, p.Build());
    }

    // -------------------------------------------------- Pedal_BassEmulator

    /// <summary>
    ///     <c>Pedal_BassEmulator</c> (no library tone) is the
    ///     Audiokinetic Wwise Harmonizer in the game's bank: ONE voice an octave down
    ///     with the dry signal off (-96 dB). That is the <c>harmonizer</c> module at
    ///     -12 semitones, fully wet. Body and Tone drive the voice's PEAKING filter
    ///     (gain -4..+6 dB at 100..1800 Hz, Q 1), the companion <c>eq</c> bell.
    /// </summary>
    private static DcRigModule BuildBassEmulator(RsGear gear, RsGearOverrides ov)
    {
        var p = new RsParamMap(Harmonizer, ov, gear.GearKey);
        p.Set("semitones", RsGameCurves.BassEmulatorSemitones);
        p.Set("mix", 1f);
        p.ApplyStatic();
        return new DcRigModule(Harmonizer, p.Build());
    }

    private static DcRigModule BuildBassEmulatorFilter(RsGear gear, RsGearCatalog catalog, RsBassEmulatorCurves curves)
    {
        var p = new RsParamMap(Eq, null, gear.GearKey);
        p.Set("midGainDb", curves.BodyDb.Evaluate(KnobOrDefault(gear, catalog, "Body")));
        p.Set("midFreq", curves.ToneHz.Evaluate(KnobOrDefault(gear, catalog, "Tone")));
        p.Set("midQ", RsGameCurves.BassEmulatorFilterQ);
        p.Set("lowGainDb", 0f);
        p.Set("highGainDb", 0f);
        return new DcRigModule(Eq, p.Build());
    }
    // pedal_acousticemulator.bnk (read from the player's install, RsAcousticCurves): the
    // chain is Guitar Distortion -> Matrix Reverb -> Guitar Distortion -> Compressor, and
    // the second Guitar Distortion (distortion type 0: none) is a six-band EQ. Mid-range
    // drives its pre-EQ band 0's GAIN (param 1) and Mid Frequency its FREQUENCY (param 2,
    // log10-Hz scaled); the band is taken at Q 1.

    // The svf's resonance map is Q = 0.707 * 28^res (dcdsp_svf.h): Q 1 is res = log2(1/0.707) / log2(28).
    private static readonly float SvfResonanceForQ1 = (float)(Math.Log2(1.0 / 0.70710678) / Math.Log2(28.0));

    /// <summary>
    ///     The Acoustic Emulator's mid band: the
    ///     game's cut, deepest at the bottom of Mid-range, at Mid Frequency, Q 1. The
    ///     `eq` bell stops at −18 dB, so the band rides a NOTCH `svf` blended with the dry
    ///     signal: <c>mix = 1 − 10^(dB/20)</c> leaves the centre exactly that deep. The
    ///     skirt of a blended notch is not a peaking EQ's, which the report says.
    ///     Body and Tone stay on `acousticsim`.
    /// </summary>
    private static DcRigModule BuildAcousticEmulatorMid(RsGear gear, RsGearCatalog catalog, ConversionReport report, RsAcousticCurves curves)
    {
        var depthDb = curves.MidGainDb.Evaluate(KnobOrDefault(gear, catalog, "Mid"));
        var p = new RsParamMap(Svf, null, gear.GearKey);
        p.Set("mode", 3f);   // notch
        p.Set("cutoffHz", curves.MidFreqHz.Evaluate(KnobOrDefault(gear, catalog, "MidShift")));
        p.Set("resonance", SvfResonanceForQ1);
        p.Set("drive", 0f);
        p.Set("source", 0f); // manual: no LFO / envelope sweep
        p.Set("mix", 1f - DbMath.FromDb(depthDb));
        report.Add(ConversionNoteKind.Approximated, gear.GearKey,
            "acoustic emulator: the game's mid cut is a notch blended with dry — exact depth at the mid frequency, approximate skirt");
        return new DcRigModule(Svf, p.Build());
    }
}
