namespace DotCharter.Services.Editing.Proposals;

/// <summary>What a proposal changes. Each kind has its own echo check, rule list and writer.</summary>
public enum ChartProposalKind
{
    /// <summary>FHP anchors in a span; they replace the anchors inside it.</summary>
    Anchors = 0,

    /// <summary>Fingers for listed chords; the anchors stay as they are.</summary>
    Fingering = 1,

    /// <summary>A name per listed chord shape.</summary>
    ChordNames = 2,

    /// <summary>Sections and phrases added, renamed, moved or removed on the beat grid.</summary>
    Structure = 3,

    /// <summary>A new project tone.</summary>
    ToneCreate = 4,

    /// <summary>Parts of one project tone; the rest of it stays value for value.</summary>
    ToneEdit = 5,

    /// <summary>A project tone's key, with every place that names it.</summary>
    ToneRename = 6,

    /// <summary>A project tone that nothing uses goes.</summary>
    ToneDelete = 7,

    /// <summary>Which tones an arrangement's base and slots A to D hold.</summary>
    ToneSlots = 8
}

/// <summary>The kinds that are about tones, not about a place in the chart.</summary>
public static class ChartProposalKinds
{
    /// <summary>True for every tone kind.</summary>
    public static bool IsTone(this ChartProposalKind kind) => kind is >= ChartProposalKind.ToneCreate and <= ChartProposalKind.ToneSlots;

    /// <summary>True for the tone kinds that change the project's tones rather than one arrangement.</summary>
    public static bool IsProjectTone(this ChartProposalKind kind) => kind.IsTone() && kind != ChartProposalKind.ToneSlots;
}

/// <summary>Where a held proposal stands.</summary>
public enum ChartProposalStatus
{
    /// <summary>Checked and waiting for the charter.</summary>
    Held = 0,

    /// <summary>The charter applied it: one undo step.</summary>
    Applied = 1,

    /// <summary>The charter rejected it.</summary>
    Rejected = 2,

    /// <summary>The chart changed under it since it was checked; it can only be rejected.</summary>
    Stale = 3,

    /// <summary>The client that sent it took it back.</summary>
    Withdrawn = 4
}

/// <summary>A note as the client saw it: its position, string and fret.</summary>
public sealed record ProposalNote(FractionalPosition Position, int StringIndex, int Fret);

/// <summary>
///     A chord as the client saw it (position and one fret per string, −1 for an unused string),
///     with the fingers (one per string, −1 for none) or the name it proposes.
/// </summary>
public sealed record ProposalChord(
    FractionalPosition Position,
    IReadOnlyList<int> Frets,
    IReadOnlyList<int>? Fingers = null,
    string? Name = null);

/// <summary>An FHP anchor: where it starts, its fret and its width.</summary>
public sealed record ProposalAnchor(FractionalPosition Position, int Fret, int Width);

/// <summary>Section or phrase.</summary>
public enum ChartStructureKind
{
    /// <summary>A section marker.</summary>
    Section = 0,

    /// <summary>A phrase marker.</summary>
    Phrase = 1
}

/// <summary>What a structure change does.</summary>
public enum ChartStructureOp
{
    /// <summary>A new marker at <c>To</c>.</summary>
    Add = 0,

    /// <summary>The marker at <c>From</c> gets a new name.</summary>
    Rename = 1,

    /// <summary>The marker at <c>From</c> moves to <c>To</c>, keeping its name.</summary>
    Move = 2,

    /// <summary>The marker at <c>From</c> goes.</summary>
    Remove = 3
}

/// <summary>
///     One structure change. <c>From</c> and <c>OldName</c> quote the marker the client saw;
///     <c>To</c> and <c>Name</c> are what it proposes. <see cref="Anchors" /> is filled by the
///     gate: the FHP anchor an added or moved phrase needs (E06), per level, in the same undo step.
/// </summary>
public sealed record ChartStructureChange(
    ChartStructureOp Op,
    ChartStructureKind Kind,
    FractionalPosition? From,
    string? OldName,
    FractionalPosition? To,
    string? Name)
{
    /// <summary>Where the change lands: the new place, else the old one.</summary>
    public FractionalPosition At => To ?? From ?? FractionalPosition.Zero;

    /// <summary>The marker's name after the change; null for a remove.</summary>
    public string? NameAfter => Op switch
    {
        ChartStructureOp.Add or ChartStructureOp.Rename => Name,
        ChartStructureOp.Move => OldName,
        _ => null
    };

    /// <summary>The anchors this change brings, per level index.</summary>
    public IReadOnlyList<ChartStructureAnchor> Anchors { get; init; } = [];
}

/// <summary>An anchor a structure change brings on one level.</summary>
public sealed record ChartStructureAnchor(int Level, FractionalPosition Position, int Fret, int Width);

/// <summary>
///     A client's proposal before it is checked. Only the lists of its <see cref="Kind" /> may be set:
///     <list type="bullet">
///         <item><see cref="ChartProposalKind.Anchors" />: <see cref="Start" /> (and <see cref="End" />, open when null),
///         <see cref="Anchors" />, and the echo of every note and chord in the span (<see cref="Notes" />, <see cref="Chords" />).</item>
///         <item><see cref="ChartProposalKind.Fingering" />: <see cref="Chords" /> with fingers.</item>
///         <item><see cref="ChartProposalKind.ChordNames" />: <see cref="Chords" /> with names.</item>
///         <item><see cref="ChartProposalKind.Structure" />: <see cref="Structure" />.</item>
///         <item>The tone kinds: <see cref="Tone" />. All but <see cref="ChartProposalKind.ToneSlots" /> belong to the
///         project: their arrangement is −1 with an empty name, and they quote the tone's revision instead.</item>
///     </list>
///     <see cref="Revision" /> is the arrangement's <c>GetRevision()</c> the client read.
/// </summary>
public sealed record ChartProposalRequest(
    string Source,
    ChartProposalKind Kind,
    int ArrangementIndex,
    string ArrangementName,
    long Revision)
{
    /// <summary>The difficulty level the sounds are on.</summary>
    public int LevelIndex { get; init; }

    /// <summary>The start of the anchor span.</summary>
    public FractionalPosition? Start { get; init; }

    /// <summary>The end of the anchor span (exclusive); null runs to the end of the chart.</summary>
    public FractionalPosition? End { get; init; }

    /// <summary>The proposed anchors.</summary>
    public IReadOnlyList<ProposalAnchor>? Anchors { get; init; }

    /// <summary>The echoed notes of the anchor span.</summary>
    public IReadOnlyList<ProposalNote>? Notes { get; init; }

    /// <summary>The echoed chords, with fingers or names for those kinds.</summary>
    public IReadOnlyList<ProposalChord>? Chords { get; init; }

    /// <summary>The structure changes.</summary>
    public IReadOnlyList<ChartStructureChange>? Structure { get; init; }

    /// <summary>The tone change.</summary>
    public ToneProposalRequest? Tone { get; init; }
}

/// <summary>Why a proposal was refused: a stable code, a plain English reason and, when known, where.</summary>
public sealed record ChartProposalRejection(string Code, string Reason, FractionalPosition? At = null);

/// <summary>
///     The stable rejection codes a client can act on. A tone's gear, knob, volume and key faults keep the codes of the
///     app's own tone check, <see cref="Ai.Generate.RsToneFaultCodes" />.
/// </summary>
public static class ChartProposalRejectionCodes
{
    /// <summary>A field of another kind is set, or one the kind needs is missing.</summary>
    public const string Malformed = "malformed";

    /// <summary>The arrangement index and name do not match one arrangement.</summary>
    public const string UnknownArrangement = "unknown-arrangement";

    /// <summary>The arrangement changed since the client read it.</summary>
    public const string StaleRevision = "stale-revision";

    /// <summary>The client already has the most proposals waiting for review.</summary>
    public const string TooMany = "too-many";

    /// <summary>More changes than one proposal may carry.</summary>
    public const string TooLarge = "too-large";

    /// <summary>The proposal changes nothing.</summary>
    public const string NoChange = "no-change";

    /// <summary>A quoted sound is not in the chart.</summary>
    public const string UnknownSound = "unknown-sound";

    /// <summary>A sound of the span is missing from the echo.</summary>
    public const string SoundMissing = "sound-missing";

    /// <summary>The same sound is quoted twice.</summary>
    public const string Duplicate = "duplicate";

    /// <summary>The quoted frets are not the chart's.</summary>
    public const string FretsChanged = "frets-changed";

    /// <summary>A finger outside −1..4 or on an unused string.</summary>
    public const string FingerInvalid = "finger-invalid";

    /// <summary>A finger on an open string (L06).</summary>
    public const string FingerOnOpenString = "finger-on-open-string";

    /// <summary>No finger on a fretted string (L07).</summary>
    public const string FingerMissing = "finger-missing";

    /// <summary>An anchor outside the span, or not after the one before it.</summary>
    public const string AnchorPlacement = "anchor-placement";

    /// <summary>The first anchor is not at the span's start.</summary>
    public const string AnchorAtStart = "anchor-start";

    /// <summary>An anchor on or below the capo (L02).</summary>
    public const string AnchorBelowCapo = "anchor-below-capo";

    /// <summary>An anchor off the neck.</summary>
    public const string AnchorRange = "anchor-range";

    /// <summary>A fingering whose index finger is off the fixed anchor's fret (E04).</summary>
    public const string AnchorContradicted = "anchor-contradicted";

    /// <summary>A chord name that is too long, padded or has control characters.</summary>
    public const string NameInvalid = "name-invalid";

    /// <summary>The proposal adds a finding of the inspector's rules.</summary>
    public const string Rules = "rules";

    /// <summary>Not a Rocksmith section name.</summary>
    public const string SectionName = "section-name";

    /// <summary>Not a phrase name Rocksmith keeps.</summary>
    public const string PhraseName = "phrase-name";

    /// <summary>A position off the beat grid, or a section off a bar line.</summary>
    public const string OffGrid = "off-grid";

    /// <summary>A quoted marker is not in the chart.</summary>
    public const string UnknownMarker = "unknown-marker";

    /// <summary>Two changes collide.</summary>
    public const string Conflict = "conflict";

    /// <summary>The project has no tone with that key.</summary>
    public const string UnknownTone = "unknown-tone";

    /// <summary>Another tone has that key.</summary>
    public const string ToneExists = "tone-exists";

    /// <summary>The tone is used, so it cannot go.</summary>
    public const string ToneInUse = "tone-in-use";

    /// <summary>The tone's stored body cannot be read.</summary>
    public const string ToneUnreadable = "tone-unreadable";

    /// <summary>Not a gear slot of a tone.</summary>
    public const string UnknownSlot = "unknown-slot";

    /// <summary>The gear slot is empty.</summary>
    public const string SlotEmpty = "slot-empty";

    /// <summary>The amp or the cabinet is missing.</summary>
    public const string SlotRequired = "slot-required";

    /// <summary>An arrangement's tone changes would need more than the four slots.</summary>
    public const string TooManyTones = "too-many-tones";
}
