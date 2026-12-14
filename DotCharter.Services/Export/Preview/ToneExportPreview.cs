using DotCharter.Services.Ai.Generate;
using DotCharter.Tone.Audio.Dsp.Tones;

namespace DotCharter.Services.Export.Preview;

/// <summary>What happens to one knob value in the game.</summary>
public enum ToneKnobChangeKind
{
    /// <summary>The value is past the knob's stop (or between an enum's settings): the game holds it at <see cref="ToneKnobChange.GameValue" />.</summary>
    Clipped,

    /// <summary>The gear has no such knob, or the value is not a number: the game ignores it.</summary>
    Dropped
}

/// <summary>One knob the game does not take as written. <see cref="Code" /> is the export gate's fault code.</summary>
public sealed record ToneKnobChange(string KnobKey, string? KnobName, float Value, float? GameValue, float? Min, float? Max,
    ToneKnobChangeKind Kind, string Code);

/// <summary>
///     One piece of gear in a tone and the game gear it becomes. <see cref="GameGearName" /> is the catalogue's name,
///     null when <see cref="UnmappedCode" /> says the game has no gear for this key in this slot.
/// </summary>
public sealed record ToneGearMapping(
    RsGearRole Role,
    int SlotIndex,
    string GearKey,
    string? GameGearName,
    string? GameGearType,
    string? UnmappedCode,
    IReadOnlyList<ToneKnobChange> KnobChanges)
{
    public bool IsMapped => UnmappedCode is null;
}

/// <summary>
///     One project tone as the game will read it: every piece of gear with what it maps to, the knobs that are clipped
///     or dropped, and the tone volume (<see cref="GameVolumeDb" /> is <see cref="VolumeDb" /> held inside the game's
///     range). <see cref="IsReadable" /> is false when the stored body cannot be read at all.
/// </summary>
public sealed record ToneExportPreviewEntry(
    string Key,
    string Name,
    bool IsReadable,
    IReadOnlyList<ToneGearMapping> Gear,
    float VolumeDb,
    float GameVolumeDb)
{
    public bool IsVolumeClipped => VolumeDb != GameVolumeDb;

    /// <summary>Unmapped gear, clipped or dropped knobs, a clipped volume or an unreadable body.</summary>
    public int ProblemCount => (IsReadable ? 0 : 1) + (IsVolumeClipped ? 1 : 0) +
                               Gear.Sum(g => (g.IsMapped ? 0 : 1) + g.KnobChanges.Count);
}

/// <summary>
///     The tone half of the export preview: what each project tone turns into in the game, before any file is
///     written. The export writes the stored tone bodies as they are, so the game reads them against its own gear list;
///     this reads them the same way, piece by piece, through the export gate's own checks
///     (<see cref="RsToneCatalogValidation.GearFault" />, <see cref="RsToneCatalogValidation.KnobFault" />,
///     <see cref="RsToneCatalogValidation.VolumeFault" />) instead of a list of its own, so the two cannot disagree.
///     Pure: nothing is written and the project is not touched.
/// </summary>
public static class ToneExportPreview
{
    /// <summary>Every project tone in project order.</summary>
    /// <param name="tones">The project's tone definitions.</param>
    /// <param name="catalog">The game's gear catalogue.</param>
    public static IReadOnlyList<ToneExportPreviewEntry> Build(IEnumerable<ToneDefinition> tones, RsGearCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(tones);
        ArgumentNullException.ThrowIfNull(catalog);
        return [.. tones.Select(t => For(t, catalog))];
    }

    /// <summary>One tone definition as the game will read it.</summary>
    /// <param name="definition">The stored tone.</param>
    /// <param name="catalog">The game's gear catalogue.</param>
    public static ToneExportPreviewEntry For(ToneDefinition definition, RsGearCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (!RsToneJsonParser.TryParse(definition.Json, out var tone) || tone is null)
            return new ToneExportPreviewEntry(definition.Key, definition.Name, false, [], 0f, 0f);

        var gear = tone.InSignalOrder().Select(g => Map(g, catalog)).ToList();
        var game = RsToneCatalogValidation.VolumeFault(tone.VolumeDb) is null
            ? tone.VolumeDb
            : float.IsFinite(tone.VolumeDb) ? RsToneAuthoring.ClampVolumeDb(tone.VolumeDb) : RsToneAuthoring.DefaultVolumeDb;
        return new ToneExportPreviewEntry(definition.Key, definition.Name, true, gear, tone.VolumeDb, game);
    }

    private static ToneGearMapping Map(RsGear gear, RsGearCatalog catalog)
    {
        var (role, slot) = gear switch
        {
            RsAmp => (RsGearRole.Amp, 0),
            RsCab => (RsGearRole.Cabinet, 0),
            RsPedal p => (p.Role, p.SlotIndex),
            _ => (RsGearRole.PrePedal, 0)
        };
        var fault = (gear as RsPedal) is { } pedal ? RsToneCatalogValidation.SlotFault(pedal) : null;
        fault ??= RsToneCatalogValidation.GearFault(gear, RsToneCatalogValidation.SlotType(gear), catalog);
        if (fault is not null)
            return new ToneGearMapping(role, slot, gear.GearKey, null, null, fault.Code, []);

        catalog.TryGetGear(gear.GearKey, out var data);
        var changes = new List<ToneKnobChange>();
        foreach (var (knobKey, value) in gear.KnobValues.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            if (RsToneCatalogValidation.KnobFault(gear.GearKey, knobKey, value, catalog) is { } knobFault)
                changes.Add(Change(knobKey, value, knobFault.Code, catalog));
        }

        return new ToneGearMapping(role, slot, gear.GearKey, data!.Name, data.Type, null, changes);
    }

    private static ToneKnobChange Change(string knobKey, float value, string code, RsGearCatalog catalog)
    {
        if (code == RsToneFaultCodes.UnknownKnob || !catalog.TryGetKnobByFullKey(knobKey, out var knob))
            return new ToneKnobChange(knobKey, null, value, null, null, null, ToneKnobChangeKind.Dropped, code);

        var min = Math.Min(knob.MinValue, knob.MaxValue);
        var max = Math.Max(knob.MinValue, knob.MaxValue);
        if (code == RsToneFaultCodes.KnobNotFinite)
            return new ToneKnobChange(knobKey, knob.Name, value, null, min, max, ToneKnobChangeKind.Dropped, code);

        var held = RsToneAuthoring.ClampKnobValue(knob, value);
        if (code == RsToneFaultCodes.BadEnumValue && knob.EnumValues is { Count: > 0 } options)
            held = Math.Clamp(MathF.Round(held), 0, options.Count - 1);
        return new ToneKnobChange(knobKey, knob.Name, value, held, min, max, ToneKnobChangeKind.Clipped, code);
    }
}
