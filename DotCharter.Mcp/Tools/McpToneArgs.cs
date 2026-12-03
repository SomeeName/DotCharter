namespace DotCharter.Mcp.Tools;

/// <summary>A paging cursor.</summary>
internal sealed record TonesArgs(string? Cursor = null);

/// <summary>One project tone, by its key.</summary>
internal sealed record ToneArgs(string Key);

/// <summary>The kinds of gear.</summary>
internal enum McpGearType
{
    /// <summary>Goes in the Amp slot.</summary>
    Amp,

    /// <summary>Goes in the Cabinet slot.</summary>
    Cabinet,

    /// <summary>Goes in PrePedal1-4 and PostPedal1-4.</summary>
    Pedal,

    /// <summary>Goes in Rack1-4.</summary>
    Rack
}

/// <summary>Narrows the gear catalogue: a type, gear keys, a text in the name, key or category; and a paging cursor.</summary>
internal sealed record GearCatalogArgs(McpGearType? Type = null, string[]? Keys = null, string? Search = null, string? Cursor = null);

/// <summary>One knob by its catalogue key, in the knob's own unit (a list knob: the index of the setting).</summary>
internal sealed record KnobArg(string Knob, float Value);

/// <summary>
///     One gear slot: <c>gear</c> puts other gear there at its default knobs, <c>knobs</c> sets only the knobs it names,
///     <c>remove</c> empties a pedal or rack slot.
/// </summary>
internal sealed record GearArg(string Slot, string? Gear = null, KnobArg[]? Knobs = null, bool Remove = false);

/// <summary>A whole new tone; knobs it does not name are at the catalogue's default.</summary>
internal sealed record ProposeToneArgs(string Key, string Name, float VolumeDb, string[] Descriptors, GearArg[] Gear);

/// <summary>Parts of a tone; everything left out stays as it is.</summary>
internal sealed record ProposeToneEditArgs(string Key, long Revision, string? Name = null, float? VolumeDb = null,
    string[]? Descriptors = null, GearArg[]? Gear = null);

/// <summary>A tone's new key.</summary>
internal sealed record ProposeToneRenameArgs(string Key, long Revision, string NewKey);

/// <summary>A tone to delete.</summary>
internal sealed record ProposeToneDeleteArgs(string Key, long Revision);

/// <summary>Tone keys for an arrangement's slots: a slot left out stays, the empty text clears it.</summary>
internal sealed record ProposeToneSlotsArgs(int Arrangement, string ArrangementName, long Revision, string? Base = null,
    string? A = null, string? B = null, string? C = null, string? D = null);
