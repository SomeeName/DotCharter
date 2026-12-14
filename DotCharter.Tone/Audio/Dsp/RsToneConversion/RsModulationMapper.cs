// RsModulationMapper: the Modulation, Tremolo and Pitch categories — sweeps, rotary, tremolo, vibrato, ring mod, pitch, and the chorus gear mapped through their soundbanks' Wwise Flanger curves (RsGameChorusCurves) instead of a reading of the knob labels.
using DotCharter.Tone.Audio.Dsp.Tones;
using static DotCharter.Tone.Audio.Dsp.RsToneConversion.DcRigTargetCatalog;
using static DotCharter.Tone.Audio.Dsp.RsToneConversion.RsDriveMapper;
using static DotCharter.Tone.Audio.Dsp.RsToneConversion.RsKnobMath;

namespace DotCharter.Tone.Audio.Dsp.RsToneConversion;

/// <summary>Maps the Modulation, Tremolo and Pitch gear: chorus/flanger/phaser sweeps, the rotary,
/// tremolo, vibrato, ring modulator and the pitch shifters.</summary>
internal static class RsModulationMapper
{
    internal static DcRigModule BuildModulation(RsGear gear, RsGearCatalog catalog, RsGearOverrides ov, ConversionReport report)
    {
        // Pre-existing routing gap closed in the same pass: Pedal_RingMod is a
        // RING MODULATOR and `ringmod` has existed since the 0.15.1 wave, but
        // the key matched none of the substring tests below and fell through to
        // the chorus fallback — an audibly wrong effect, not an approximation.
        if (ov.TryGetTargetModule(gear.GearKey, out var target) && target == RingMod)
            return BuildRingMod(gear, catalog, ov, report);

        // Dedicated modules first (0.15.2 catalogue): phasers → phaser, rotary
        // speakers → rotary, photocell vibes → univibe. Order matters: check
        // rotary before vibe so "BakedRotatoe" lands on rotary while
        // "RotaVibe"/"Supervibe" land on univibe.
        // The Wwise Flanger choruses go through their banks' own curves.
        // Read from the player's install; without one, the generic chorus below.
        if (RsGameCurves.Current.Choruses.TryGetValue(gear.GearKey, out var chorusBank))
            return BuildFlangerChorus(gear, chorusBank, catalog, report);
        if (ContainsAny(gear.GearKey, "Phaser", "Phase"))
            return BuildSweepMod(gear, catalog, Phaser, 0.05f, 8f);
        if (ContainsAny(gear.GearKey, "Rotary", "Rotatoe", "Leslie"))
            return BuildRotary(gear, catalog);
        if (ContainsAny(gear.GearKey, "Vibe", "Univibe", "Uni-Vibe"))
            return BuildSweepMod(gear, catalog, UniVibe, 0.1f, 8f);

        var module = ContainsAny(gear.GearKey, "Flanger", "Flange") ? Flanger : Chorus;
        var depthMin = module == Flanger ? 0.5f : 1f;
        var depthMax = module == Flanger ? 5f : 15f;
        // RS mod "Rate"/"Speed" is typically a number 1..100, NOT Hz — scale it
        // into the module's real rate range (chorus 0.1..5, flanger 0.05..3)
        // rather than passing it through and clamping to the ceiling.
        var rateMin = module == Flanger ? 0.05f : 0.1f;
        var rateMax = module == Flanger ? 3f : 5f;
        var p = new RsParamMap(module, null, gear.GearKey);

        foreach (var (pot, val) in gear.Pots())
        {
            catalog.TryGetKnob(gear.GearKey, pot, out var knob);
            switch (pot)
            {
                case "Rate" or "Speed":
                    p.Set("rateHz", NaturalScaled(val, knob, rateMin, rateMax));
                    break;
                case "Depth" or "Intensity" or "Width":
                    p.Set("depthMs", NaturalScaled(val, knob, depthMin, depthMax));
                    break;
                case "Mix" or "Level" or "Blend":
                    p.Set("mix", Norm01(val, knob));
                    break;
                case "Feedback" or "Regen" or "Resonance" or "Res" when module == Flanger:
                    p.Set("feedback", Norm01(val, knob));
                    break;
                // The chorus carries a stereo spread and a wet-path high-pass (the
                // BBD bass cut); the RS chorus pedals' Stereo and Low Filter knobs
                // are exactly those.
                case "Stereo" when module == Chorus:
                    p.Set("spread", Norm01(val, knob));
                    break;
                case "LoFilter" when module == Chorus:
                    p.Set("wetHpfHz", NaturalScaled(val, knob, 20f, 400f));
                    break;
            }
        }

        return new DcRigModule(module, p.Build());
    }

    /// <summary>Shared phaser/univibe mapping: both have a 0..1 depth + wet mix
    /// and an Hz sweep rate (Hz knobs pass through; RS 1..100 numbers scale into
    /// the module's rate range). Phaser additionally takes feedback/resonance.</summary>
    private static DcRigModule BuildSweepMod(RsGear gear, RsGearCatalog catalog, string module, float rateMin, float rateMax)
    {
        var p = new RsParamMap(module, null, gear.GearKey);

        foreach (var (pot, val) in gear.Pots())
        {
            catalog.TryGetKnob(gear.GearKey, pot, out var knob);
            switch (pot)
            {
                case "Rate" or "Speed":
                    p.Set("rateHz", knob is { UnitType: RsKnobUnit.Hz }
                        ? Direct(val, knob)
                        : NaturalScaled(val, knob, rateMin, rateMax));
                    break;
                case "Depth" or "Intensity" or "Width":
                    p.Set("depth", Norm01(val, knob));
                    break;
                case "Mix" or "Level" or "Blend":
                    p.Set("mix", Norm01(val, knob));
                    break;
                case "Feedback" or "Regen" or "Resonance" or "Res" when module == Phaser:
                    p.Set("feedback", Norm01(val, knob));
                    break;
            }
        }

        return new DcRigModule(module, p.Build());
    }

    private static DcRigModule BuildRotary(RsGear gear, RsGearCatalog catalog)
    {
        var p = new RsParamMap(Rotary, null, gear.GearKey);

        foreach (var (pot, val) in gear.Pots())
        {
            catalog.TryGetKnob(gear.GearKey, pot, out var knob);
            switch (pot)
            {
                case "Rate" or "Speed":
                    p.Set("speed", Norm01(val, knob)); // 0 slow/chorale → 1 fast/tremolo
                    break;
                case "Depth" or "Intensity":
                    p.Set("depth", Norm01(val, knob));
                    break;
                case "Mix" or "Level" or "Blend":
                    p.Set("mix", Norm01(val, knob));
                    break;
                    // Balance (horn/drum) has no rotary param — folded.
            }
        }

        return new DcRigModule(Rotary, p.Build());
    }

    internal static DcRigModule BuildTremolo(RsGear gear, RsGearCatalog catalog)
    {
        // RS files its amp-style vibrato units (Amp Vibe, Multi-Vibe, Stereo
        // Analog Vibrato) under Tremolo; those are true pitch vibratos → the
        // dedicated vibrato module. Real tremolos stay tremolo.
        if (ContainsAny(gear.GearKey, "Vibe", "Vibrato"))
            return BuildVibrato(gear, catalog);

        var p = new RsParamMap(Tremolo, null, gear.GearKey);
        // Pedal_Tremolo / Pedal_MultiTrem / Pedal_TremOle have no Depth knob: their
        // only intensity control is "Mix", and a tremolo's wet mix IS its depth
        // (the dry share is the part the LFO never touches).
        var mixIsDepth = !HasAny(gear, "Depth", "Intensity", "Amount");

        foreach (var (pot, val) in gear.Pots())
        {
            catalog.TryGetKnob(gear.GearKey, pot, out var knob);
            switch (pot)
            {
                case "Rate" or "Speed":
                    // RS tremolo Speed is a number 1..100, not Hz — scale to the
                    // tremolo rate range (0.1..12) instead of clamping to max.
                    p.Set("rateHz", NaturalScaled(val, knob, 0.1f, 12f));
                    break;
                case "Depth" or "Intensity" or "Amount":
                    p.Set("depth", Norm01(val, knob));
                    break;
                case "Mix" when mixIsDepth:
                    p.Set("depth", Norm01(val, knob));
                    break;
                case "Waveform" or "Shape" or "Wave":
                    // RS enum is already a 0-based index (sine/tri/square → 0/1/2).
                    p.Set("shape", MathF.Round(val));
                    break;
            }
        }

        return new DcRigModule(Tremolo, p.Build());
    }

    private static DcRigModule BuildVibrato(RsGear gear, RsGearCatalog catalog)
    {
        var p = new RsParamMap(Vibrato, null, gear.GearKey);

        foreach (var (pot, val) in gear.Pots())
        {
            catalog.TryGetKnob(gear.GearKey, pot, out var knob);
            switch (pot)
            {
                case "Rate" or "Speed":
                    p.Set("rateHz", NaturalScaled(val, knob, 0.1f, 10f));
                    break;
                case "Depth" or "Intensity":
                    p.Set("depthMs", NaturalScaled(val, knob, 0.5f, 12f));
                    break;
                case "Mix" when !p.Has("depthMs"):
                    // A true vibrato has no wet/dry — the RS Mix folds into depth
                    // (an explicit Depth knob, when present, wins).
                    p.Set("depthMs", NaturalScaled(val, knob, 0.5f, 12f));
                    break;
                case "Waveform" or "Shape" or "Wave":
                    p.Set("waveform", MathF.Round(val)); // clamped 0..1 (sine/triangle)
                    break;
            }
        }

        return new DcRigModule(Vibrato, p.Build());
    }

    // ---------------------------------------------------------------- pitch

    internal static DcRigModule BuildPitch(RsGear gear, RsGearCatalog catalog, RsGearOverrides ov, ConversionReport report)
    {
        // 0.9 gear wave: an octave-UP pedal is an octave FUZZ circuit, and
        // `octfuzz` is it. Until this the converter rendered one as a SUB-octave
        // octaver and apologised for it in the report — the wrong direction, not
        // a lossy approximation.
        if (ov.TryGetTargetModule(gear.GearKey, out var target) && target == OctFuzz)
            return BuildOctFuzz(gear, catalog, ov);

        // Whammy / pitch-shift gear exposes a semitone knob → harmonizer;
        // octave pedals (Mix/Tone only) → octaver.
        if (HasAny(gear, "Pitch", "Pitch1"))
        {
            var h = new RsParamMap(Harmonizer, null, gear.GearKey);
            foreach (var (pot, val) in gear.Pots())
            {
                catalog.TryGetKnob(gear.GearKey, pot, out var knob);
                switch (pot)
                {
                    case "Pitch" or "Pitch1":
                        var semis = MathF.Round(val);
                        h.Set("semitones", semis); // clamped to the module's ±12
                        if (MathF.Abs(semis) > 12f)
                        {
                            report.Add(ConversionNoteKind.Approximated, gear.GearKey,
                                $"pitch shift of {semis:0} semitones clamped to ±12");
                        }

                        break;
                    case "Mix" or "Level" or "Blend":
                        h.Set("mix", Norm01(val, knob));
                        break;
                        // Tone / Pan have no harmonizer param — folded.
                }
            }

            return new DcRigModule(Harmonizer, h.Build());
        }

        var p = new RsParamMap(Octaver, null, gear.GearKey);
        foreach (var (pot, val) in gear.Pots())
        {
            catalog.TryGetKnob(gear.GearKey, pot, out var knob);
            switch (pot)
            {
                case "Mix" or "Level" or "Blend":
                    p.Set("sub1", Norm01(val, knob));
                    break;
                case "Tone":
                    p.Set("toneHz", NaturalScaled(val, knob, 500f, 5000f));
                    break;
            }
        }

        if (ContainsAny(gear.GearKey, "OctaveUp", "Octavius"))
        {
            report.Add(ConversionNoteKind.Approximated, gear.GearKey,
                "octave-up pedal rendered as a sub-octave octaver");
        }

        return new DcRigModule(Octaver, p.Build());
    }

    /// <summary>A ring modulator (`ringmod`). Its RS knob keys do not match
    /// their labels at all: the "Rate" knob's key suffix is <c>Attack</c> and
    /// carries a PERIOD in ms (so the carrier frequency is its reciprocal), and
    /// the "Mix" knob's key suffix is <c>Sensitivity</c>.</summary>
    private static DcRigModule BuildRingMod(RsGear gear, RsGearCatalog catalog, RsGearOverrides ov, ConversionReport report)
    {
        var p = new RsParamMap(RingMod, ov, gear.GearKey);
        var folded = false;
        foreach (var (pot, val) in gear.Pots())
        {
            catalog.TryGetKnob(gear.GearKey, pot, out var knob);
            switch (pot)
            {
                case "Attack" or "Rate" or "Speed" or "Freq":
                    p.Set("freqHz", knob is { UnitType: RsKnobUnit.Ms }
                        ? (val > 0.01f ? 1000f / val : 3000f)   // period → frequency
                        : Direct(val, knob));
                    break;
                case "Sensitivity" or "Mix" or "Blend" or "Level":
                    p.Set("mix", Norm01(val, knob));
                    break;
                case "Waveform" or "Wave" or "Shape" or "Funk":
                    p.Set("waveform", MathF.Round(val));
                    break;
                case "Depth" or "Intensity":
                    folded = true;
                    break;
            }
        }

        if (folded)
        {
            report.Add(ConversionNoteKind.Approximated, gear.GearKey,
                "ring modulator: depth folded — ringmod's carrier depth is fixed, the wet mix is the control");
        }

        p.ApplyStatic();
        return new DcRigModule(RingMod, p.Build());
    }
    /// <summary>The <c>chorus</c> module's fixed base delay (voice 0, <c>dcdsp_chorus.h</c> kBaseMs).</summary>
    private const float ChorusBaseDelayMs = 12f;

    /// <summary>
    ///     A chorus gear through its bank (<see cref="RsFlangerChorus" />): Rate through the
    ///     bank's rate curve (the "Hz" label is not what the game applies), Depth as a
    ///     share of the bank's delay (peak deviation, <see cref="RsFlangerChorus.PeakDeviationMs" />),
    ///     Mix as the bank's wet/dry ratio in a crossfade, one voice per Flanger object
    ///     and Stereo as the phase spread. Spreading Depth 1..100 % over the
    ///     module's whole 1..15 ms and passing Mix through 1:1 would make a Rocksmith
    ///     chorus several times deeper and wetter than the game plays it (seen on
    ///     Polkadot Stingray "Killer Record", tone "Chorus").
    /// </summary>
    private static DcRigModule BuildFlangerChorus(RsGear gear, RsFlangerChorus bank, RsGearCatalog catalog, ConversionReport report)
    {
        var p = new RsParamMap(Chorus, null, gear.GearKey);
        var delayMs = bank.DelayKnobMs is { } delayKnob ? delayKnob.Evaluate(KnobOrDefault(gear, catalog, "Delay")) : bank.DelayMs;

        p.Set("rateHz", bank.RateHz.Evaluate(KnobOrDefault(gear, catalog, "Rate")));
        p.Set("depthMs", RsFlangerChorus.PeakDeviationMs(bank.DepthPercent.Evaluate(KnobOrDefault(gear, catalog, "Depth")), delayMs));
        p.Set("mix", bank.CrossfadeWet(bank.MixPercent.Evaluate(KnobOrDefault(gear, catalog, "Mix"))));
        p.Set("voices", bank.Voices);
        if (bank.StereoDegrees is { } stereo)
            p.Set("spread", stereo.Evaluate(KnobOrDefault(gear, catalog, "Stereo")) / 180f);
        if (gear.TryGetKnob("LoFilter", out var loFilter))
        {
            catalog.TryGetKnob(gear.GearKey, "LoFilter", out var knob);
            p.Set("wetHpfHz", NaturalScaled(loFilter, knob, 20f, 400f));
        }

        if (MathF.Abs(delayMs - ChorusBaseDelayMs) > 1f)
        {
            report.Add(ConversionNoteKind.Approximated, gear.GearKey,
                $"the game's {delayMs:0.#} ms chorus delay rides the chorus module's fixed {ChorusBaseDelayMs:0} ms base; depth, rate and mix follow the game");
        }

        if (bank.GearKey == "Pedal_Chorus")
        {
            report.Add(ConversionNoteKind.Approximated, gear.GearKey,
                "Depth's S-curve taper is unpublished; it is read as linear, exact at both ends and the middle");
        }

        return new DcRigModule(Chorus, p.Build());
    }
}
