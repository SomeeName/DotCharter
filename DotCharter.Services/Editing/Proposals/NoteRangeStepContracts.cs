using DotCharter.Services.State;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>The fret and string keys a <see cref="ShiftNotesStep" /> presses.</summary>
public enum NoteShift
{
    /// <summary>Fret up one (Move fret up).</summary>
    FretUp,

    /// <summary>Fret down one (Move fret down).</summary>
    FretDown,

    /// <summary>Twelve frets up (Fret up an octave).</summary>
    FretUpOctave,

    /// <summary>Twelve frets down (Fret down an octave).</summary>
    FretDownOctave,

    /// <summary>One string up, same fret (Move string up).</summary>
    StringUp,

    /// <summary>One string down, same fret (Move string down).</summary>
    StringDown,

    /// <summary>One string up at the same pitch (String up, same pitch).</summary>
    StringUpSamePitch,

    /// <summary>One string down at the same pitch (String down, same pitch).</summary>
    StringDownSamePitch
}

/// <summary>The technique keys a <see cref="NoteTechniqueStep" /> presses.</summary>
public enum NoteRangeTechnique
{
    /// <summary>Pick slide: the sounds become pick scrapes (pressed again on scrapes, the direction flips).</summary>
    PickSlide,

    /// <summary>Toggle bass picking: each string steps to its next picking (none, slap, pop).</summary>
    Picking,

    /// <summary>Toggle bass picking as a group: every sound takes the first one's next picking.</summary>
    PickingGroup,

    /// <summary>Toggle pass other notes: each sound flips.</summary>
    PassOtherNotes,

    /// <summary>Toggle pass other notes as a group: every sound takes the first one's flipped value.</summary>
    PassOtherNotesGroup
}

/// <summary>
///     A fret or string key over every note and chord of <see cref="Span" />, as the editor's key does over a selection
///     (<c>SelectedNoteMutationCommands</c>, the same command). <see cref="Config" /> is the settings the spacing pass and
///     the chord / hand shape sync read (the MCP server fills it in).
/// </summary>
[ChartOperation("Move the notes and chords in a range a fret, an octave or a string up or down, or a string up or down at the same pitch, as the editor's fret and string keys do over a selection. A chord moves strings whole or not at all.",
    Codes.Malformed, Codes.UnknownArrangement, Codes.NoChange)]
public sealed record ShiftNotesStep(ChordStepSpan Span, NoteShift Shift, AppConfig? Config = null) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "shift-notes";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     A technique key over every note and chord of <see cref="Span" />: pick slide, bass picking or pass other notes, as
///     the editor's key does over a selection (the same command). <see cref="Config" /> as in <see cref="ShiftNotesStep" />.
/// </summary>
[ChartOperation("Press a technique key over the notes and chords in a range, as the editor does over a selection: pickSlide (the sounds become pick scrapes; on scrapes the direction flips), picking or pickingGroup (bass picking: none, slap, pop), passOtherNotes or passOtherNotesGroup.",
    Codes.Malformed, Codes.UnknownArrangement, Codes.NoChange)]
public sealed record NoteTechniqueStep(ChordStepSpan Span, NoteRangeTechnique Technique, AppConfig? Config = null) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "note-technique";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     The notes, chords and hand shapes of <see cref="Span" /> moved <see cref="Ms" /> milliseconds in time, as the
///     editor's 1 ms and 10 ms nudge keys do over a selection (<c>MoveSelectedInTimeCommand</c>, the same command).
/// </summary>
[ChartOperation("Nudge the notes, chords and hand shapes in a range earlier (ms below 0) or later by whole milliseconds, as the editor's 1 ms and 10 ms nudge keys do over a selection. Refused when they would land on another sound or bar, or before the first beat.",
    Codes.Malformed, Codes.UnknownArrangement, Codes.Overlap, Codes.BeforeZero, Codes.NoChange)]
public sealed record NudgeNotesStep(ChordStepSpan Span, int Ms, AppConfig? Config = null) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "nudge-notes";

    /// <summary>The longest nudge one step takes, in milliseconds.</summary>
    public const int MaxMs = 1000;

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     The notes, chords and hand shapes of <see cref="Span" /> pasted again from <see cref="PasteAt" />, as Duplicate
///     (copy, then paste) and Paste special do. <see cref="Mode" /> null is the plain paste Duplicate runs (what to paste
///     and whether it replaces come from the paste settings); a mode is Paste special's choice.
/// </summary>
[ChartOperation("Paste the notes, chords and hand shapes of a range again from another position, as Duplicate does (mode left out: the paste settings decide what replaces what) or as Paste special does with a mode: preserve (keep what is there), overwriteSameType or overwriteAll.",
    Codes.Malformed, Codes.UnknownArrangement, Codes.NoChange)]
public sealed record PasteRangeStep(ChordStepSpan Span, FractionalPosition PasteAt, PasteSpecialMode? Mode, AppConfig? Config = null)
    : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "paste-range";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     Every chord of <see cref="Span" /> takes the template of the hand shape over it, as Apply hand-shape template to
///     chords does over a selection (<c>ChordEditingMaintenance.HandShapeTemplateTargets</c>, the same rule).
/// </summary>
[ChartOperation("Point every chord in a range at the template of the hand shape over it (its notes follow the template's frets), as Apply hand-shape template to chords does over a selection.",
    Codes.Malformed, Codes.UnknownArrangement, Codes.NoChange)]
public sealed record ApplyHandShapeTemplateStep(ChordStepSpan Span) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "apply-hand-shape-template";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>The suggested (dashed) hand shapes over the sounds of <see cref="Span" /> become real ones, as Accept suggested hand shapes does.</summary>
[ChartOperation("Turn the suggested hand shapes over the notes and chords in a range into hand shapes, as Accept suggested hand shapes does over a selection.",
    Codes.Malformed, Codes.UnknownArrangement, Codes.NoChange)]
public sealed record AcceptSuggestedHandShapesStep(ChordStepSpan Span) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "accept-suggested-hand-shapes";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     The chords of <see cref="Span" /> (one position, or a range) take the name <see cref="ChordName" />, as the Shape
///     editor does with Apply to "This chord" or "Selected": when they are every use of their shape the shape is renamed,
///     else they get a shape of their own (or join the one that already has that grip and name).
/// </summary>
[ChartOperation("Name the chords at one position or in a range, and only those, as the shape editor's Apply to This chord or Selected does: chords that are every use of their shape rename it, others get a named shape of their own. An empty name leaves them unnamed.",
    Codes.Malformed, Codes.UnknownArrangement, Codes.NameInvalid, Codes.NoChange)]
public sealed record NameChordsStep(ChordStepSpan Span, string ChordName, AppConfig? Config = null) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "name-chords";

    /// <summary>The longest chord name the step takes.</summary>
    public const int MaxNameLength = ChordNameLimit.MaxBytes;

    /// <inheritdoc />
    public override string Op => Name;
}
