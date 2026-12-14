// RsCabMapper: a Rocksmith cabinet becomes the `cab` speaker IR plus the `micpos` mic layer in front of it.
using DotCharter.Tone.Audio.Dsp.Tones;
using static DotCharter.Tone.Audio.Dsp.RsToneConversion.DcRigTargetCatalog;
using static DotCharter.Tone.Audio.Dsp.RsToneConversion.RsKnobMath;

namespace DotCharter.Tone.Audio.Dsp.RsToneConversion;

/// <summary>Maps a Rocksmith cabinet: the <c>cab</c> module (speaker model guessed from the key) and,
/// for a mic/position key, the <c>micpos</c> layer that follows it.</summary>
internal static class RsCabMapper
{
    // ---------------------------------------------------------------- cab

    internal static DcRigModule BuildCab(RsCab cab, RsGearOverrides ov)
    {
        var p = new RsParamMap(Cab, ov, cab.GearKey);
        var model = ov.TryGetCabModel(cab.GearKey, out var m) ? m : GuessCabModel(cab.GearKey);
        p.Set("model", model);
        p.ApplyStatic();
        // mix / low-high cut keep module defaults; the mic is BuildCabMic's layer.
        return new DcRigModule(Cab, p.Build());
    }

    /// <summary>
    ///     The microphone layer behind a cabinet. 441 of the 450 RS cabinet keys
    ///     end in <c>_&lt;Mic&gt;_&lt;Position&gt;</c> (mic 57 / Condenser / Ribbon /
    ///     Tube, position Cone / Edge / OffAxis) — nine audibly different
    ///     recordings of one cabinet in Rocksmith, which one IR per cabinet would
    ///     render alike. The <c>micpos</c> module models exactly that axis
    ///     AFTER a cab node, so every such key gets one. The nine one-off
    ///     cabinets (PA, radio, gramophone …) carry no mic and get none.
    ///     <para>
    ///         Choices (each is a reading of the module, not a tuned number):
    ///         <list type="bullet">
    ///             <item>mic: 57 → "57", Ribbon → "121", Condenser → Condenser, Tube →
    ///             Tube (the module's large-diaphragm tube
    ///             condenser, fitted to the Neumann U 67's published cardioid
    ///             response);</item>
    ///             <item>position: Cone → 0 (on the cap, the module's on-axis end),
    ///             Edge → 1 (the cone edge), OffAxis → on the cap (0) ANGLED 45°
    ///             (<see cref="MicLayerOffAxisDegrees" />: the module's `angleDeg`
    ///             applies the mic's own published polar response, which is what
    ///             turning a capsule off the axis changes);</item>
    ///             <item>distance 15 cm: <c>dcdsp_micpos.h</c>'s <c>kFloorOnsetCm</c>,
    ///             the farthest the module goes before its floor reflection combs.
    ///             It adds the least proximity bass (+4 dB shelf weight 0.5 instead of
    ///             0.83 at the 5 cm default) on top of an IR that is already a
    ///             close-mic capture;</item>
    ///             <item>level 1/1.3: the core scales <c>level</c> by 1.3, so this is
    ///             exactly unity — the layer changes colour, never loudness.</item>
    ///         </list>
    ///     </para>
    /// </summary>
    internal static DcRigModule? BuildCabMic(RsCab cab, ConversionReport report)
    {
        if (!TryParseCabMic(cab.GearKey, out var mic, out var position)) return null;

        var p = new RsParamMap(MicPos, null, cab.GearKey);
        switch (mic)
        {
            case "57":
                p.Set("mic", 0f);
                break;
            case "Ribbon":
                p.Set("mic", 1f);
                break;
            case "Condenser":
                p.Set("mic", 3f);
                break;
            default: // "Tube"
                p.Set("mic", 4f);
                break;
        }

        switch (position)
        {
            case "Cone":
                p.Set("position", 0f);
                break;
            case "Edge":
                p.Set("position", 1f);
                break;
            default: // "OffAxis"
                p.Set("position", 0f);
                p.Set("angleDeg", MicLayerOffAxisDegrees);
                break;
        }

        p.Set("distanceCm", MicLayerDistanceCm);
        p.Set("level", MicLayerUnityLevel);
        return new DcRigModule(MicPos, p.Build());
    }

    /// <summary><c>dcdsp_micpos.h</c> <c>kFloorOnsetCm</c>: no floor reflection yet,
    /// half the proximity shelf. See <see cref="BuildCabMic" />.</summary>
    internal const float MicLayerDistanceCm = 15f;

    /// <summary>The micpos core multiplies <c>level</c> by 1.3, so this is unity gain.</summary>
    internal const float MicLayerUnityLevel = 1f / 1.3f;

    /// <summary>
    ///     What Rocksmith's "Off Axis" placement becomes: the capsule on the cone's
    ///     centre, turned 45° off the speaker axis. 45° is the conventional
    ///     off-axis angle for a close-miked guitar speaker — Sound On Sound,
    ///     "Guitar Amp Recording" (Aug 2007) compares three SM57s on the grille at
    ///     the cone's centre, on axis, at ~22° and at ~45° — and Rocksmith states
    ///     no angle of its own. See <see cref="BuildCabMic" />.
    /// </summary>
    internal const float MicLayerOffAxisDegrees = 45f;

    /// <summary>Splits <c>Cab_Family_&lt;Mic&gt;_&lt;Position&gt;</c>; false for a key
    /// without both suffixes (the one-off cabinets, future custom gear).</summary>
    internal static bool TryParseCabMic(string cabKey, out string mic, out string position)
    {
        mic = position = "";
        var last = cabKey.LastIndexOf('_');
        if (last <= 0) return false;
        var prev = cabKey.LastIndexOf('_', last - 1);
        if (prev < 0) return false;

        var m = cabKey[(prev + 1)..last];
        var pos = cabKey[(last + 1)..];
        if (m is not ("57" or "Condenser" or "Ribbon" or "Tube")) return false;
        if (pos is not ("Cone" or "Edge" or "OffAxis")) return false;

        mic = m;
        position = pos;
        return true;
    }

    private static int GuessCabModel(string key)
    {
        // Native cab roster (dcdsp_cab.h, labels in DspModuleFactory.cpp). Only
        // reached for keys the catalogue-keyed override table doesn't cover
        // (future DLC / custom gear): bass cabs onto the bass IRs (8x10, 1x15,
        // else 4x10), guitar cabs by speaker count.
        if (key.StartsWith("Bass_Cab", StringComparison.Ordinal))
        {
            if (ContainsAny(key, "810", "610", "8x10")) return 10;
            if (ContainsAny(key, "115", "15BC", "1x15")) return 11;
            return 9;
        }

        if (ContainsAny(key, "412", "4x12", "1960")) return 2;
        if (ContainsAny(key, "212", "2x12", "215")) return 1;
        if (ContainsAny(key, "112", "1x12", "110")) return 0;
        return 1; // a 2x12 is the safe middle default for an unknown cab
    }
}
