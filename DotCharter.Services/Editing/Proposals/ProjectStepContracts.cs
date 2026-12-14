using DotCharter.Services.Editing.Quality;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     A new annotation at <see cref="Ms" />, as the Annotations panel's Add does at the playhead: its text and kind.
///     The list stays in time order.
/// </summary>
[ChartOperation("Add an annotation (note, reminder or mark) at a time, as the Annotations panel's Add does at the playhead.",
    Codes.Malformed, Codes.NameInvalid)]
public sealed record AddAnnotationStep(double Ms, string Text, ChartAnnotationKind Kind) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "add-annotation";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     The text and / or the kind of annotation <see cref="Annotation" /> (its index in the project's list, as
///     <c>get_annotations</c> lists it), as the Annotations panel's details do.
/// </summary>
[ChartOperation("Change the text and / or the kind of one annotation, as the Annotations panel's details do.",
    Codes.Malformed, Codes.UnknownAnnotation, Codes.NameInvalid, Codes.NoChange)]
public sealed record EditAnnotationStep(int Annotation, string? Text, ChartAnnotationKind? Kind) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "edit-annotation";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>Mark annotation <see cref="Annotation" /> resolved, or open again, as the Annotations panel's Resolve does.</summary>
[ChartOperation("Mark one annotation resolved, or open it again, as the Annotations panel's Resolve does.",
    Codes.UnknownAnnotation, Codes.NoChange)]
public sealed record ResolveAnnotationStep(int Annotation, bool Resolved) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "resolve-annotation";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>Delete annotation <see cref="Annotation" />, as the Annotations panel's Delete does.</summary>
[ChartOperation("Delete one annotation, as the Annotations panel's Delete does.", Codes.UnknownAnnotation)]
public sealed record DeleteAnnotationStep(int Annotation) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "delete-annotation";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>Bookmark slot <see cref="Slot" /> (0 to 9) set to <see cref="Ms" />, as Edit > Bookmarks' Set here does.</summary>
[ChartOperation("Set bookmark slot 0 to 9 to a time, as Edit > Bookmarks' Set here does at the playhead.",
    Codes.Malformed, Codes.BookmarkSlot, Codes.NoChange)]
public sealed record SetBookmarkStep(int Slot, double Ms) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "set-bookmark";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>Bookmark slot <see cref="Slot" /> emptied, as Edit > Bookmarks' Clear does.</summary>
[ChartOperation("Empty bookmark slot 0 to 9, as Edit > Bookmarks' Clear does.", Codes.BookmarkSlot, Codes.NoChange)]
public sealed record ClearBookmarkStep(int Slot) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "clear-bookmark";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     Ignore one warning on the Issues tab, named as <c>get_findings</c> lists it (code, time rounded to 0.1 ms, level
///     when given), as its Ignore does: the warning is hidden until its subject changes. An error is never ignored.
///     <see cref="Findings" /> is the app's quality report, filled in by the MCP server.
/// </summary>
[ChartOperation("Ignore one warning, named by code, time and level as get_findings lists it, as the Issues tab's Ignore does: it is hidden until what it is about changes. An error is never ignored.",
    Codes.Malformed, Codes.UnknownArrangement, Codes.UnknownFinding, Codes.NotIgnorable, Codes.NoChange)]
public sealed record IgnoreFindingStep(ChartArrangementTarget Arrangement, string Code, double Ms, int? Level, ChartQualityReporter Findings,
    string? Reason = null)
    : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "ignore-finding";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>List an ignored warning again, named as <see cref="IgnoreFindingStep" /> names it, as the Issues tab's Stop ignoring does.</summary>
[ChartOperation("List an ignored warning again, named by code, time and level as get_findings lists it, as the Issues tab's Stop ignoring does.",
    Codes.Malformed, Codes.UnknownArrangement, Codes.UnknownFinding, Codes.NoChange)]
public sealed record UnignoreFindingStep(ChartArrangementTarget Arrangement, string Code, double Ms, int? Level, ChartQualityReporter Findings)
    : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "unignore-finding";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     What the arrangement settings dialog may change; a field left null stays. <see cref="Tuning" /> is one offset in
///     semitones per string, lowest string first, and sets the string count too.
/// </summary>
public sealed record ArrangementSettingsChange(
    string? Name,
    ArrangementType? Type,
    ArrangementSubtype? Subtype,
    int? Capo,
    double? CentOffset,
    IReadOnlyList<int>? Tuning);

/// <summary>Change the name, tuning, capo, cent offset, type or subtype of an arrangement, as its settings dialog does.</summary>
[ChartOperation("Change an arrangement's name, tuning (offsets per string, lowest first; the count sets the strings), capo, cent offset, type or subtype, as the arrangement settings dialog does. Fewer strings are refused while a note uses one that would go.",
    Codes.Malformed, Codes.UnknownArrangement, Codes.NameInvalid, Codes.SettingRange, Codes.StringRange, Codes.NoChange)]
public sealed record SetArrangementSettingsStep(ChartArrangementTarget Arrangement, ArrangementSettingsChange Change) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "set-arrangement-settings";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     A new, empty arrangement at the end of the list, as Project > New arrangement and its settings dialog make it:
///     a lead, main, six-string E standard arrangement unless <see cref="Change" /> says otherwise.
/// </summary>
[ChartOperation("Add a new, empty arrangement at the end, as Project > New arrangement does: lead, main, six strings in E standard unless name, tuning, capo, cent offset, type or subtype say otherwise.",
    Codes.Malformed, Codes.NameInvalid, Codes.SettingRange)]
public sealed record AddArrangementStep(ArrangementSettingsChange Change) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "add-arrangement";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     A copy of an arrangement at the end of the list in another tuning or string count, as Arrangements > Convert tuning
///     makes it (<c>ITuningConversionService</c>); <see cref="NewName" /> null names it after the source and its strings.
/// </summary>
[ChartOperation("Copy an arrangement into a new one at the end in another tuning (offsets per string, lowest first; the count sets the strings), as Arrangements > Convert tuning does: notes keep their string where it sounds the same, the rest are fingered near their neighbours, and a measure with a note out of range moves by an octave as a whole. The step's notes list every octave move and every slide or hammer-on/pull-off that now crosses strings.",
    Codes.UnknownArrangement, Codes.NameInvalid, Codes.SettingRange)]
public sealed record ConvertArrangementTuningStep(ChartArrangementTarget Arrangement, IReadOnlyList<int> Tuning, string? NewName)
    : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "convert-arrangement-tuning";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>Delete an arrangement, as Project > Delete arrangement does; the last one is never deleted.</summary>
[ChartOperation("Delete an arrangement, as Project > Delete arrangement does. The last arrangement is never deleted.",
    Codes.UnknownArrangement, Codes.LastArrangement)]
public sealed record DeleteArrangementStep(ChartArrangementTarget Arrangement) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "delete-arrangement";

    /// <inheritdoc />
    public override string Op => Name;
}
