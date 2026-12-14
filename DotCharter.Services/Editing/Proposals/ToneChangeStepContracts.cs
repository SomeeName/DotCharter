using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     One existing tone change a step names: by its index in the arrangement's tone changes in time order (what
///     <c>get_tone_changes</c> lists), or by its position. Exactly one is set.
/// </summary>
public sealed record ToneChangePick(int? Index, FractionalPosition? Position);

/// <summary>Where a tone change goes: a position on the beat grid or a time in ms. Exactly one is set.</summary>
public sealed record ToneChangePlace(FractionalPosition? Position, double? Ms);

/// <summary>
///     Points one or more tone changes of an arrangement at another project tone (Distortion becomes Overdrive). A tone the
///     arrangement does not use yet is ticked for it in the same step. <see cref="Declare" /> is kept so older clients
///     still parse; it changes nothing.
/// </summary>
[ChartOperation("Point one or more tone changes of an arrangement at another project tone; a tone the arrangement does not use yet is ticked for it.",
    Codes.Malformed, Codes.UnknownArrangement, Codes.UnknownToneChange, Codes.UnknownTone, Codes.NoChange)]
public sealed record SetToneChangeToneStep(ChartArrangementTarget Arrangement, IReadOnlyList<ToneChangePick> Changes, string Tone, bool Declare)
    : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "set-tone-change-tone";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     Adds a tone change to <see cref="Tone" /> at a place inside the song. <see cref="SongLengthMs" /> is the song's
///     length (the MCP server fills it in; zero or less means the end of the beat grid).
/// </summary>
[ChartOperation("Add a tone change to a project tone at a beat position or a time inside the song; a tone the arrangement does not use yet is ticked for it.",
    Codes.Malformed, Codes.UnknownArrangement, Codes.UnknownTone, Codes.OutsideSong, Codes.Conflict)]
public sealed record AddToneChangeStep(ChartArrangementTarget Arrangement, ToneChangePlace At, string Tone, bool Declare, double SongLengthMs)
    : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "add-tone-change";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     Moves one tone change to a place inside the song, by the Tone row drag's rule: it never passes or lands on another
///     tone change.
/// </summary>
[ChartOperation("Move one tone change to a beat position or a time inside the song; it may not pass or land on another tone change, as in the editor's drag.",
    Codes.Malformed, Codes.UnknownArrangement, Codes.UnknownToneChange, Codes.OutsideSong, Codes.Conflict, Codes.NoChange)]
public sealed record MoveToneChangeStep(ChartArrangementTarget Arrangement, ToneChangePick Change, ToneChangePlace To, double SongLengthMs)
    : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "move-tone-change";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>Removes one or more tone changes of an arrangement.</summary>
[ChartOperation("Remove one or more tone changes of an arrangement.",
    Codes.Malformed, Codes.UnknownArrangement, Codes.UnknownToneChange)]
public sealed record RemoveToneChangesStep(ChartArrangementTarget Arrangement, IReadOnlyList<ToneChangePick> Changes) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "remove-tone-change";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     Swaps one tone for another in one arrangement, everywhere at once: the base (and starting) tone, the tone list and every
///     tone change. Single edits cannot always do this, because each one alone breaks a rule: a fifth tone (D22), a tone that is
///     still in use, or two equal tone changes in a row (D25). A tone change that would switch to the tone already playing is
///     removed. <see cref="From" /> may be a key with no tone behind it; <see cref="To" /> is a project tone.
/// </summary>
[ChartOperation("Replace one tone with another in an arrangement at once: its base tone, its tone list and every tone change; a change that would switch to the tone already playing goes.",
    Codes.Malformed, Codes.UnknownArrangement, Codes.UnknownTone, Codes.NoChange)]
public sealed record ReplaceToneInArrangementStep(ChartArrangementTarget Arrangement, string From, string To) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "replace-tone-in-arrangement";

    /// <inheritdoc />
    public override string Op => Name;
}
