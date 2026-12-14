// RsToneConverter: the entry points and the chain assembly (slot routing: amp / cab + mic / effects by category); each gear family's mapping is its own class (RsAmpMapper, RsCabMapper, RsDriveMapper, RsTimeEffectMapper, RsModulationMapper, RsDynamicsMapper, RsFilterMapper) over the shared knob math (RsKnobMath, RsParamMap).
using System.Globalization;
using DotCharter.Tone.Audio.Dsp.Tones;
using static DotCharter.Tone.Audio.Dsp.RsToneConversion.DcRigTargetCatalog;
using static DotCharter.Tone.Audio.Dsp.RsToneConversion.RsAmpMapper;
using static DotCharter.Tone.Audio.Dsp.RsToneConversion.RsCabMapper;
using static DotCharter.Tone.Audio.Dsp.RsToneConversion.RsDriveMapper;
using static DotCharter.Tone.Audio.Dsp.RsToneConversion.RsDynamicsMapper;
using static DotCharter.Tone.Audio.Dsp.RsToneConversion.RsFilterMapper;
using static DotCharter.Tone.Audio.Dsp.RsToneConversion.RsModulationMapper;
using static DotCharter.Tone.Audio.Dsp.RsToneConversion.RsTimeEffectMapper;

namespace DotCharter.Tone.Audio.Dsp.RsToneConversion;

/// <summary>
/// Converts a parsed Rocksmith in-game tone (<see cref="RsTone"/>) into an
/// engine-independent <see cref="DcRigPreset"/> for the in-house DSP rig.
///
/// Strategy: generic, catalogue-driven
/// normalization first (each RS knob's unit + range from
/// <see cref="RsGearCatalog"/> → the target param's range from
/// <see cref="DcRigTargetCatalog"/>), with a small <see cref="RsGearOverrides"/>
/// table for "character" the generic rule can't derive (amp voicing, cab model,
/// overdrive-vs-distortion-vs-fuzz routing, static pins). Pure, deterministic, zero I/O, zero
/// DSP-service dependency. Never throws — gear with no equivalent is skipped and
/// every lossy decision is recorded in the returned <see cref="ConversionReport"/>.
/// </summary>
public sealed class RsToneConverter
{
    /// <summary>Convenience overload using the process-wide catalogue + overrides.</summary>
    public DcRigPreset Convert(RsTone tone, out ConversionReport report)
        => Convert(tone, RsGearCatalog.Shared, RsGearOverrides.Shared, out report);

    /// <summary>
    /// <see cref="Convert(RsTone, out ConversionReport)"/> with every omitted
    /// param pinned to its catalogue default. The converter deliberately emits
    /// sparse params (only the pots the RS tone carries), but the live-switch
    /// path reuses same-type nodes in place — without the fill, a mid-song tone
    /// switch inherits the PREVIOUS tone's values on the omitted params. Same
    /// guard as the factory-preset apply seam; the applier's epsilon-skip keeps
    /// the extra sets free.
    /// </summary>
    public DcRigPreset ConvertFilled(RsTone tone, out ConversionReport report)
        => FillDefaults(Convert(tone, out report));

    public DcRigPreset Convert(RsTone tone, RsGearCatalog catalog, RsGearOverrides overrides, out ConversionReport report)
    {
        report = new ConversionReport();
        var modules = new List<DcRigModule>();

        foreach (var gear in tone.InSignalOrder())
            AppendGear(gear, catalog, overrides, report, modules);

        // Trailing master gain: the ESTIMATE (DcRigLoudnessNormalizer + the
        // per-voicing trim); playback re-levels by RENDERED loudness
        // (RsToneLevelling). The RS Volume targets Rocksmith's own mix bus and is
        // never a level here; only its difference from the song's other tones is
        // kept (RsToneLoudnessPolicy).
        var vol = new RsParamMap(Gain, overrides);
        vol.Set("gainDb", TrailingGainDb(modules));
        modules.Add(new DcRigModule(Gain, vol.Build()));

        if (MathF.Abs(tone.VolumeDb) > 0.05f)
        {
            report.Add(ConversionNoteKind.Approximated, "Volume",
                string.Create(CultureInfo.InvariantCulture,
                    $"RS mixer volume ({tone.VolumeDb:0.#} dB, Rocksmith's own mix bus) is not a level here — only its difference from the song's other tones is kept (±3 dB)"));
        }

        return new DcRigPreset(modules);
    }

    /// <summary>
    ///     The modules ONE piece of gear converts to (zero when it is dropped, two
    ///     for a cabinet: the speaker IR and the mic layer in front of it), in
    ///     signal order. <see cref="Convert(RsTone, RsGearCatalog, RsGearOverrides, out ConversionReport)" />
    ///     is this over the tone's slots plus the trailing gain; the coverage audit
    ///     (<c>RsGearCoverageAudit</c>) probes it gear by gear.
    /// </summary>
    internal static IReadOnlyList<DcRigModule> ConvertGear(
        RsGear gear, RsGearCatalog catalog, RsGearOverrides overrides, ConversionReport report)
    {
        var modules = new List<DcRigModule>(2);
        AppendGear(gear, catalog, overrides, report, modules);
        return modules;
    }

    private static void AppendGear(
        RsGear gear, RsGearCatalog catalog, RsGearOverrides overrides, ConversionReport report, List<DcRigModule> modules)
    {
        switch (gear)
        {
            case RsAmp amp when RsAmpChains.TryGetModel(amp.GearKey, out var model, out var row):
                // Every amp the game ships runs as the game defines it.
                modules.Add(BuildRsAmp(amp, model, row!, catalog, report));
                break;
            case RsAmp amp:
                modules.Add(BuildAmp(amp, catalog, overrides, report));
                break;
            case RsCab cab:
                modules.Add(BuildCab(cab, overrides));
                if (BuildCabMic(cab, report) is { } mic) modules.Add(mic);
                break;
            default:
                if (BuildEffect(gear, catalog, overrides, report) is { } module)
                {
                    modules.Add(module);
                    if (BuildCompanion(gear, module, catalog, report) is { } companion) modules.Add(companion);
                }

                break;
        }
    }

    // ------------------------------------------------------- pedals / racks

    private static DcRigModule? BuildEffect(RsGear gear, RsGearCatalog catalog, RsGearOverrides ov, ConversionReport report)
    {
        // Authoritative routing comes from the catalogue (the tone JSON Category
        // is sometimes a loc-id); fall back to the tone's own Category only when
        // the key is unknown to the catalogue.
        var category = catalog.GetCategory(gear.GearKey) ?? gear.Category ?? "";

        switch (category)
        {
            case "Distortion":
                return BuildDistortion(gear, catalog, ov, report);
            case "Delay":
                return BuildDelay(gear, catalog, ov, report);
            case "Reverb":
                return BuildReverb(gear, catalog, ov);
            case "Modulation":
                return BuildModulation(gear, catalog, ov, report);
            case "Tremolo":
                return BuildTremolo(gear, catalog);
            case "Dynamics":
                return BuildDynamics(gear, catalog, ov, report);
            case "Filter":
                return BuildFilter(gear, catalog, ov, report);
            case "Pitch":
                return BuildPitch(gear, catalog, ov, report);
            default:
                report.Add(ConversionNoteKind.Skipped, gear.GearKey,
                    category.Length == 0
                        ? "unknown gear (not in catalogue) — skipped"
                        : $"no module for category '{category}' — skipped");
                return null;
        }
    }
}
