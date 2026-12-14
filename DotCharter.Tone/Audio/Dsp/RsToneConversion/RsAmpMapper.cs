// RsAmpMapper: the Rocksmith amps. Every amp the game ships becomes `rsamp`, the game's own chain for that amp, its knobs passed as positions (the per-amp level trims are RsAmpLevelTrims); a key the game does not ship falls back to the generic guitar amp, and the per-model level trims the trailing gain adds live here too.
using System.Globalization;
using DotCharter.Tone.Audio.Dsp.Tones;
using static DotCharter.Tone.Audio.Dsp.RsToneConversion.DcRigTargetCatalog;
using static DotCharter.Tone.Audio.Dsp.RsToneConversion.RsKnobMath;

namespace DotCharter.Tone.Audio.Dsp.RsToneConversion;

/// <summary>Maps a Rocksmith amp head: the game's own amp chain (<c>rsamp</c>) when the game ships the
/// key, the generic <c>amp</c> otherwise, and the trailing gain's level estimate.</summary>
internal static class RsAmpMapper
{
    /// <summary>
    ///     The trailing master gain: the loudness walker's
    ///     (<see cref="DcRigLoudnessNormalizer.ComputeTrailingGainDb" />) plus the
    ///     measured trim of the tone's <c>rsamp</c> model
    ///     (<see cref="RsAmpLevelTrims" />) or <c>amp</c> roster model
    ///     (<see cref="AmpVoicingTrimDb" />), within the gain module's ±24 dB.
    /// </summary>
    internal static float TrailingGainDb(IReadOnlyList<DcRigModule> modules)
    {
        var gain = DcRigLoudnessNormalizer.ComputeTrailingGainDb(modules);
        foreach (var m in modules)
        {
            if (m.Bypassed) continue;
            if (m.ModuleTypeId == RsAmpChain && m.Params.TryGetValue("model", out var model))
            {
                if (RsAmpLevelTrims.TryGet((int)MathF.Round(model), out var trim)) gain += trim;
                break;
            }

            if (m.ModuleTypeId != Amp || !m.Params.TryGetValue("voicing", out var v)) continue;
            var i = (int)MathF.Round(v);
            if (i >= 0 && i < AmpVoicingTrimDb.Length) gain += AmpVoicingTrimDb[i];
            break;
        }

        return Math.Clamp(gain, -24f, 24f);
    }

    /// <summary>
    ///     Per-roster-model level trim (dB) for the guitar <c>amp</c>, voicings
    ///     0..18. The loudness walker models the amp WITHOUT its voicing, but at
    ///     equal knobs the roster models' rendered peaks span 37 dB (Modern Djent ~13 dB
    ///     over the Blackface Twin). Voicings 0..2 alone sit within 9 dB, but RS
    ///     conversion uses the full roster, which untrimmed made converted tones LESS
    ///     level-consistent (library RMS p10-p90 spread 16.7 → 20.9 dB).
    ///     <para>
    ///         MEASURED, not tuned: each value is -12 dBFS minus the mean rendered
    ///         peak of that voicing through the walker-normalised chain, over gain
    ///         20 and 80 (the JCM800 knob set, others at 50) and two cabinets (1x12,
    ///         4x12), over the playing part of <c>ReferenceDi</c> — so it also absorbs
    ///         the cab-IR overshoot the walker misses for that voicing. Pinned (±1.5 dB) by
    ///         <c>RsToneFidelityHarnessTests.AmpVoicingTrims_MatchTheRig</c>; RS
    ///         conversion only — factory presets keep the plain walker. Only the
    ///         STARTING level: playback re-levels by rendered loudness.
    ///     </para>
    /// </summary>
    internal static readonly float[] AmpVoicingTrimDb =
    [
        -1.5f, -4.7f, -10.1f, -3.4f, -8.7f, 7.5f, -7.9f, 0.6f, 5.2f, 4.1f,
        -2.2f, -8.2f, -6.9f, -5.9f, -10.5f, -15.4f, -13.1f, -4.4f, -3.0f,
        17.3f, 3.2f, 2.8f, 26.6f, 21.4f, 5.8f, -4.8f, -2.2f
    ];

    // ---------------------------------------------------------------- amp

    /// <summary>
    ///     An amp the game does not ship (a tone with no Amp slot, or a custom
    ///     key): the guitar <c>amp</c> on the roster model its key suggests, its
    ///     generic knobs by name. Every amp Rocksmith ships converts through its own
    ///     chain instead (<see cref="BuildRsAmp" />).
    /// </summary>
    internal static DcRigModule BuildAmp(RsAmp amp, RsGearCatalog catalog, RsGearOverrides ov, ConversionReport report)
    {
        var p = new RsParamMap(Amp, ov, amp.GearKey);
        foreach (var (pot, val) in amp.Pots())
        {
            catalog.TryGetKnob(amp.GearKey, pot, out var knob);
            switch (pot)
            {
                case "Gain" or "Drive" or "Loudness1" or "Loudness" or "PreGain":
                    p.Set("gain", Norm01(val, knob));
                    break;
                case "Volume" when !p.Has("gain"):
                    p.Set("gain", Norm01(val, knob));
                    break;
                case "Bass" or "Low" or "Lo":
                    p.Set("bass", Norm01(val, knob));
                    break;
                case "Mid" or "Middle":
                    p.Set("mid", Norm01(val, knob));
                    break;
                case "Treble" or "High" or "Hi":
                    p.Set("treble", Norm01(val, knob));
                    break;
                case "Pres" or "Presence":
                    p.Set("presence", Norm01(val, knob));
                    break;
                case "Loudness2" or "Master" or "MasterVol" or "PostGain" or "Level":
                    p.Set("master", Norm01(val, knob));
                    break;
            }
        }

        p.Set("voicing", GuessVoicing(amp.GearKey));
        p.ApplyStatic();

        report.Add(ConversionNoteKind.Fallback, amp.GearKey,
            amp.GearKey == RsToneJsonParser.SyntheticAmpKey
                ? "tone had no Amp slot; used a neutral synthetic amp"
                : "not an amp Rocksmith ships: the nearest guitar-amp roster model by its key");

        return new DcRigModule(Amp, p.Build());
    }

    private static int GuessVoicing(string key)
    {
        if (ContainsAny(key, "Twin", "Deluxe", "AC30", "Bassman", "Clean", "Jazz", "Champ"))
            return 0;
        if (ContainsAny(key, "Rect", "Recto", "CA100", "5150", "Uber", "Diezel", "Mesa", "Bogner", "Metal", "Engl", "Savage"))
            return 2;
        return 1; // Marshall/Orange/Vox-style crunch is the safe middle default
    }
    /// <summary>The <c>rsamp</c> knob param ids, <c>k1</c>..<c>k10</c>.</summary>
    internal static readonly string[] RsAmpKnobParams = ["k1", "k2", "k3", "k4", "k5", "k6", "k7", "k8", "k9", "k10"];

    /// <summary>
    ///     An RS amp through the GAME'S OWN chain: <c>rsamp</c> at the amp's row,
    ///     each knob at its position between the game's own min and max. Nothing is
    ///     mapped by reading a label, so nothing folds; what the clone cannot do
    ///     exactly is reported PER KNOB (<see cref="RsAmpKnobCaveats" />).
    /// </summary>
    internal static DcRigModule BuildRsAmp(RsAmp amp, int model, RsAmpModel row, RsGearCatalog catalog, ConversionReport report)
    {
        var p = new Dictionary<string, float>(StringComparer.Ordinal) { ["model"] = model };
        for (var i = 0; i < row.Knobs.Count; i++)
        {
            var knob = row.Knobs[i];
            var value = amp.KnobValues.TryGetValue(knob.Key, out var v) && float.IsFinite(v) ? v : knob.Default;
            p[RsAmpKnobParams[i]] = RsAmpChains.Position(knob, value);
        }

        if (row.MacSwaps > 0)
        {
            report.Add(ConversionNoteKind.Approximated, amp.GearKey,
                "drive stage: the game's own Mac stand-in (a Wwise Guitar Distortion block in the same soundbank) for the Windows build's iZotope Trash Multiband Distortion, whose algorithm is unpublished");
        }

        foreach (var knob in row.Knobs)
        {
            var caveats = RsAmpKnobCaveats(knob);
            if (caveats.Count == 0) continue;
            var name = catalog.TryGetKnobByFullKey(knob.Key, out var k) ? k.Name : knob.Key;
            report.Add(ConversionNoteKind.Approximated, amp.GearKey,
                string.Create(CultureInfo.InvariantCulture, $"knob '{name}': {string.Join("; ", caveats)}"));
        }

        return new DcRigModule(RsAmpChain, p);
    }

    /// <summary>
    ///     What stops one knob of the game's chain from being exact, or nothing.
    ///     A knob that only moves Guitar Distortion EQ bands (and FutzBox levels) is
    ///     the bank's numbers through a documented filter; every other stage carries
    ///     an inference (JuceSharp <c>dcdsp_rsamp.h</c> says which).
    /// </summary>
    internal static IReadOnlyList<string> RsAmpKnobCaveats(RsAmpKnob knob)
    {
        var c = new List<string>(4);
        if (knob.Stages.HasFlag(RsAmpStage.GuitarDistortion))
            c.Add("moves a Guitar Distortion drive stage (transfer curves fitted to Audiokinetic's published figures; the drive law is inferred)");
        if (knob.Stages.HasFlag(RsAmpStage.FutzDistortion))
            c.Add("moves the FutzBox distortion, whose modes are unpublished (approximated)");
        if (knob.Stages.HasFlag(RsAmpStage.FutzFilter))
            c.Add("moves a FutzBox filter (its resonance law is inferred)");
        if (knob.Stages.HasFlag(RsAmpStage.FutzEq))
            c.Add("moves the FutzBox EQ band (its Q unit is inferred)");
        if (knob.Stages.HasFlag(RsAmpStage.Compressor))
            c.Add("moves the Wwise Compressor (its detector is inferred)");
        if (knob.UnpublishedShape)
            c.Add("one of its curves is an S-curve, whose formula is unpublished (run linear)");
        return c;
    }
}
