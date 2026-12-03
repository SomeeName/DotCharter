using System.Globalization;
using DotCharter.Services.Ai.Generate;
using DotCharter.Tone.Audio.Dsp.Tones;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     Turns a proposal's gear, volume and descriptors into checked values. The check is the app's own tone check
///     (<see cref="RsToneCatalogValidation" />) on a tone that holds ONLY what the proposal names, so a fault an imported
///     tone already had elsewhere does not block an edit. Values are refused, never clamped.
/// </summary>
internal sealed class ToneGearPlan(RsGearCatalog catalog)
{
    private readonly List<Slot> _slots = [];

    public IReadOnlyList<Slot> Slots => _slots;

    /// <summary>Resolves the gear rows; <paramref name="gearIn" /> is the gear key a slot holds now, null when it is empty.</summary>
    public ChartProposalRejection? Add(IReadOnlyList<ToneGearProposal> rows, Func<string, string?> gearIn)
    {
        foreach (var row in rows)
        {
            if (!ToneGearSlotNames.TryParse(row.Slot, out var role, out var index))
            {
                return No(ChartProposalRejectionCodes.UnknownSlot,
                    $"\"{row.Slot}\" is not a gear slot; the slots are {string.Join(", ", ToneGearSlotNames.All)}");
            }

            if (_slots.Any(s => s.Name == row.Slot))
                return No(ChartProposalRejectionCodes.Duplicate, $"the slot {row.Slot} is listed twice");
            var rejection = row.Remove ? Remove(row, role, index, gearIn(row.Slot)) : Fill(row, role, index, gearIn(row.Slot));
            if (rejection is not null) return rejection;
        }

        return null;
    }

    /// <summary>Runs the app's tone check over what the proposal names.</summary>
    public ChartProposalRejection? Check(float? volumeDb, IReadOnlyList<string>? descriptors)
    {
        if (descriptors is { Count: 0 or > 3 })
            return No(ChartProposalRejectionCodes.Malformed, "a tone has one to three descriptors");
        if (descriptors is not null && descriptors.Distinct(StringComparer.Ordinal).Count() != descriptors.Count)
            return No(ChartProposalRejectionCodes.Duplicate, "a descriptor is listed twice");
        var tone = Build("probe", "probe", volumeDb ?? RsToneAuthoring.DefaultVolumeDb,
            descriptors ?? [RsToneAuthoring.CleanDescriptorUIName]);
        return RsToneCatalogValidation.FirstLoadFault(tone, catalog) is { } fault ? No(fault.Code, fault.Message) : null;
    }

    /// <summary>A whole tone from the planned slots; a missing amp or cabinet is the default tone's.</summary>
    public RsTone Build(string key, string name, float volumeDb, IReadOnlyList<string> descriptors)
    {
        var tone = RsToneAuthoring.CreateDefaultTone(key, name, catalog);
        var amp = _slots.Find(s => s.Role == RsGearRole.Amp);
        var cabinet = _slots.Find(s => s.Role == RsGearRole.Cabinet);
        return tone with
        {
            VolumeDb = volumeDb,
            ToneDescriptors = descriptors,
            Amp = amp?.Gear is { } a ? new RsAmp(a.Key, a.Category, amp.Knobs) : tone.Amp,
            Cabinet = cabinet?.Gear is { } c ? new RsCab(c.Key, c.Category, cabinet.Knobs) : tone.Cabinet,
            PrePedals = Rail(RsGearRole.PrePedal),
            Racks = Rail(RsGearRole.Rack),
            PostPedals = Rail(RsGearRole.PostPedal)
        };
    }

    /// <summary>A number as the review row and a reason show it.</summary>
    public static string Number(float value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    private ChartProposalRejection? Remove(ToneGearProposal row, RsGearRole role, int index, string? current)
    {
        if (row.Gear is not null || row.Knobs is not null)
            return No(ChartProposalRejectionCodes.Malformed, $"{row.Slot} is removed and set at once");
        if (role is RsGearRole.Amp or RsGearRole.Cabinet)
            return No(ChartProposalRejectionCodes.SlotRequired, $"a tone needs its {row.Slot}; name other gear for it instead");
        if (current is null) return No(ChartProposalRejectionCodes.SlotEmpty, $"{row.Slot} is empty already");
        _slots.Add(new Slot(row.Slot, role, index, null, true, new Dictionary<string, float>()));
        return null;
    }

    private ChartProposalRejection? Fill(ToneGearProposal row, RsGearRole role, int index, string? current)
    {
        if (row.Gear is null && row.Knobs is null or { Count: 0 })
            return No(ChartProposalRejectionCodes.Malformed, $"{row.Slot} names no gear, no knob and no removal");
        if ((row.Gear ?? current) is not { } gearKey)
            return No(ChartProposalRejectionCodes.SlotEmpty, $"{row.Slot} is empty; name the gear to put there");
        if (!catalog.TryGetGear(gearKey, out var gear))
            return No(RsToneFaultCodes.UnknownGear, $"'{gearKey}' is not a piece of gear Rocksmith has; see get_gear_catalog");

        var replaces = !string.Equals(gearKey, current, StringComparison.Ordinal);
        var knobs = new Dictionary<string, float>(StringComparer.Ordinal);
        foreach (var knob in row.Knobs ?? [])
        {
            // The shared check accepts any knob of the catalogue; a proposal must name one this gear has.
            if (gear.Knobs?.Any(k => string.Equals(k.Key, knob.Knob, StringComparison.Ordinal)) != true)
                return No(RsToneFaultCodes.UnknownKnob, $"'{knob.Knob}' is not a knob '{gearKey}' has; see get_gear_catalog");
            if (!knobs.TryAdd(knob.Knob, knob.Value))
                return No(ChartProposalRejectionCodes.Duplicate, $"the knob {knob.Knob} is listed twice");
        }

        if (replaces)
        {
            foreach (var (key, value) in RsToneAuthoring.DefaultKnobValues(gear)) knobs.TryAdd(key, value);
        }

        _slots.Add(new Slot(row.Slot, role, index, gear, replaces, knobs));
        return null;
    }

    private List<RsPedal> Rail(RsGearRole role) =>
    [
        .. _slots.Where(s => s.Role == role && s.Gear is not null).OrderBy(s => s.Index).Select(s => new RsPedal(role, s.Index,
            s.Gear!.Key, role == RsGearRole.Rack ? RsGearType.Rack : RsGearType.Pedal, s.Gear.Category, s.Knobs))
    ];

    private static ChartProposalRejection No(string code, string reason) => new(code, reason);

    /// <summary>One checked slot: the gear it ends up with (null: emptied) and the knobs to write.</summary>
    internal sealed record Slot(string Name, RsGearRole Role, int Index, RsGearData? Gear, bool Replaces,
        IReadOnlyDictionary<string, float> Knobs);
}
