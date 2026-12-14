using DotCharter.Services.Editing.Tones;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     What a tone proposal asks for. Only the fields of its <see cref="ChartProposalKind" /> may be set; a field left
///     null is left alone.
/// </summary>
public sealed record ToneProposalRequest(string Key)
{
    /// <summary>The tone's <see cref="ToneRevisions.Of" /> the client read (edit, rename, delete).</summary>
    public long? Revision { get; init; }

    /// <summary>The new key of a rename.</summary>
    public string? NewKey { get; init; }

    /// <summary>The display name.</summary>
    public string? Name { get; init; }

    /// <summary>The volume in dB.</summary>
    public float? VolumeDb { get; init; }

    /// <summary>One to three descriptors, by the game's own name ("$[35720]CLEAN"); they replace the tone's.</summary>
    public IReadOnlyList<string>? Descriptors { get; init; }

    /// <summary>The gear slots to set (a new tone: every slot it uses).</summary>
    public IReadOnlyList<ToneGearProposal>? Gear { get; init; }

    /// <summary>A delete that takes every tone nothing uses (the key and revision are then ignored); at apply time the live project decides which.</summary>
    public bool RemoveUnused { get; init; }

    /// <summary>The tones an arrangement uses and its default.</summary>
    public ArrangementTonesProposal? Assignment { get; init; }

    /// <summary>A new tone copied as it is from another project: its key, name and body stay; with it the name, volume, descriptors and gear are left null.</summary>
    public ToneDefinition? Import { get; init; }
}

/// <summary>
///     One gear slot of a tone (<see cref="ToneGearSlotNames" />). With <see cref="Gear" /> the slot gets that gear at the
///     catalogue's default knobs; without it (or with the gear it already holds) the gear there stays.
///     <see cref="Knobs" /> sets only the knobs it names. <see cref="Remove" /> empties a pedal or rack slot.
/// </summary>
public sealed record ToneGearProposal(string Slot, string? Gear = null, IReadOnlyList<ToneKnobProposal>? Knobs = null,
    bool Remove = false);

/// <summary>One knob, by the catalogue's knob key, in its own unit.</summary>
public sealed record ToneKnobProposal(string Knob, float Value);

/// <summary>
///     An arrangement's tones: <see cref="Default" /> is the tone it starts on (export's Base), <see cref="Tones" /> the
///     full list of tone keys it uses (the ticked list). Null leaves that part alone. Export picks the slots.
/// </summary>
public sealed record ArrangementTonesProposal(string? Default = null, IReadOnlyList<string>? Tones = null);

/// <summary>What one line of a tone proposal's summary is about.</summary>
public enum ToneChangeKind
{
    /// <summary>A new tone; <c>After</c> lists its gear.</summary>
    Created = 0,

    /// <summary>The tone goes.</summary>
    Deleted = 1,

    /// <summary>The key.</summary>
    Key = 2,

    /// <summary>The places that follow a rename; <c>Count</c> says how many.</summary>
    Uses = 3,

    /// <summary>The display name.</summary>
    Name = 4,

    /// <summary>The volume in dB.</summary>
    Volume = 5,

    /// <summary>The descriptors.</summary>
    Descriptors = 6,

    /// <summary>The gear in a slot; <c>Subject</c> is the slot name.</summary>
    Gear = 7,

    /// <summary>A knob; <c>Subject</c> is the gear and the knob.</summary>
    Knob = 8,

    /// <summary>An arrangement's tone slot; <c>Subject</c> is "Base" or A to D.</summary>
    Slot = 9
}

/// <summary>One change of a tone proposal, as data for the review row. An empty before or after means "nothing there".</summary>
public sealed record ToneProposalChange(ToneChangeKind Kind, string Subject = "", string Before = "", string After = "", int Count = 1);

/// <summary>
///     The tone part of a held proposal. The request is checked again against the live project when the charter applies
///     it, so nothing of the project is kept but what that check compares.
/// </summary>
public sealed record HeldToneProposal(
    string ProjectId,
    ToneProposalRequest Request,
    string Subject,
    IReadOnlyList<ToneProposalChange> Changes)
{
    /// <summary>The arrangement's slots when the proposal was checked; null for a proposal about a tone itself.</summary>
    public ToneSlotAssignment? SlotsBefore { get; init; }
}
