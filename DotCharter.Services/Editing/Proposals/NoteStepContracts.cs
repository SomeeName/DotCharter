using DotCharter.Services.State;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>What one <see cref="NoteEdit" /> does.</summary>
public enum NoteEditKind
{
    /// <summary>A new single note at <see cref="NoteEdit.At" /> on <see cref="NoteEdit.String" />, fret <see cref="NoteEdit.Fret" />.</summary>
    Add,

    /// <summary>
    ///     The note on <see cref="NoteEdit.String" /> at <see cref="NoteEdit.At" />; with no string, every note and the
    ///     chord there; with <see cref="NoteEdit.Through" />, every note, chord and hand shape starting in the range; with
    ///     <see cref="NoteEdit.TemplateId" /> or <see cref="NoteEdit.Chord" />, only that one chord there (two chords on one
    ///     spot, L15, keep the other).
    /// </summary>
    Delete,

    /// <summary>
    ///     The note on <see cref="NoteEdit.String" /> to <see cref="NoteEdit.NewAt" />, <see cref="NoteEdit.NewString" />
    ///     and <see cref="NoteEdit.NewFret" />; with no string, the chord there (and a hand shape starting on it) in time.
    /// </summary>
    Move,

    /// <summary>
    ///     Sustain (<see cref="NoteEdit.EndAt" />) and techniques on the note on <see cref="NoteEdit.String" />, or with no
    ///     string on every note of the chord there (or on every note at that position when there is no chord).
    /// </summary>
    Set,

    /// <summary>Every note, chord and hand shape starting in <c>[At, Through)</c>, pasted again from <see cref="NoteEdit.PasteAt" />.</summary>
    Copy
}

/// <summary>
///     The techniques a <see cref="NoteEdit" /> sets: null leaves one as it is. A slide target of -1 clears the slide; an
///     unpitched slide target sets the unpitched slide; a bend preset lays that curve over the sustain, and
///     <see cref="BendPoints" /> lay a free curve the way the bend editor's points do. <see cref="VibratoStrength" /> is the
///     vibrato's depth (0 to 32767), refused unless the vibrato is on; turning the vibrato off clears it. <see cref="PickDirection" />,
///     <see cref="Finger" /> (-1 none, 0 thumb, 1 to 4) and <see cref="PassOtherNotes" /> are a single note's inspector
///     fields; <see cref="Strum" /> is a chord's.
/// </summary>
public sealed record NoteTechniques(
    bool? Harmonic = null,
    bool? PinchHarmonic = null,
    bool? PalmMute = null,
    bool? Mute = null,
    bool? Tremolo = null,
    bool? Vibrato = null,
    int? VibratoStrength = null,
    bool? Accent = null,
    bool? LinkNext = null,
    bool? Ignore = null,
    bool? Tap = null,
    bool? Slap = null,
    bool? Pop = null,
    bool? HammerOn = null,
    bool? PullOff = null,
    int? SlideTo = null,
    int? UnpitchedSlideTo = null,
    BendCurvePreset? Bend = null,
    bool? ClearBend = null,
    IReadOnlyList<NoteBendPoint>? BendPoints = null,
    PickDirectionType? PickDirection = null,
    int? Finger = null,
    bool? PassOtherNotes = null,
    PickDirectionType? Strum = null,
    bool? Staccato = null,
    SlideInDirection? SlideIn = null,
    int? SlideInFret = null,
    bool? LeftHandTap = null,
    bool? PickScrape = null);

/// <summary>
///     One point of a free bend curve, as the bend editor places it: <see cref="Slot" /> 0 to 12 along the sustain (the
///     12-slot grid of <see cref="BendCurvePresets" />), <see cref="Step" /> 0 to 6 half steps.
/// </summary>
public sealed record NoteBendPoint(int Slot, double Step);

/// <summary>
///     One edit of a <see cref="NotesStep" />. <see cref="At" /> and <see cref="String" /> name the sound it works on; the
///     other fields are what the kind takes (<see cref="NoteEditKind" />). A field the kind does not take is refused.
/// </summary>
public sealed record NoteEdit(
    NoteEditKind Kind,
    FractionalPosition At,
    int? String = null,
    int? Fret = null,
    FractionalPosition? EndAt = null,
    NoteTechniques? Techniques = null,
    FractionalPosition? NewAt = null,
    int? NewString = null,
    int? NewFret = null,
    FractionalPosition? Through = null,
    FractionalPosition? PasteAt = null,
    int? TemplateId = null,
    int? Chord = null);

/// <summary>
///     Note edits on one level of one arrangement (the hardest when <see cref="Level" /> is null), run in order as the
///     editor's own note actions (<see cref="AddNotesAction" />, <see cref="RemoveNotesAction" />,
///     <see cref="MutateNotesAction" /> and their chord and hand-shape kin, with the editor's spacing pass after each), so
///     linked measures follow them as they follow an edit in the editor. <see cref="Config" /> is the settings the spacing
///     pass reads (the MCP server fills it in).
/// </summary>
[ChartOperation("Edit notes on one level: add, delete, move in time, fret or string, set sustain and techniques (slides with a target, bends with a preset curve), copy a range to another position, as the editor's own note edits do.",
    Codes.Malformed, Codes.UnknownArrangement, Codes.UnknownSound, Codes.FretRange, Codes.StringRange, Codes.Overlap, Codes.NoChange)]
public sealed record NotesStep(ChartArrangementTarget Arrangement, int? Level, IReadOnlyList<NoteEdit> Edits, AppConfig? Config = null)
    : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "notes";

    /// <summary>The most edits one step carries.</summary>
    public const int MaxEdits = 256;

    /// <inheritdoc />
    public override string Op => Name;
}
