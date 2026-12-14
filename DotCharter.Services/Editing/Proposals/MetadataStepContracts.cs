using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>Which audio check spots (D110) a mark clears: the earliest one, or every one.</summary>
public enum AudioCheckMark
{
    /// <summary>The first unchecked spot, as the finding's "Checked".</summary>
    First,

    /// <summary>Every spot, as "All checked".</summary>
    All
}

/// <summary>
///     The song metadata a step sets: a null field stays as it is, an empty text clears it. The fields are the ones of the
///     Song metadata dialog that are text. <see cref="PreviewStart" /> is the Rocksmith dialog's text ("m:ss.fff", "m:ss" or
///     seconds; empty is automatic).
/// </summary>
public sealed record SongMetadataChange(
    string? Title = null,
    string? Artist = null,
    string? Album = null,
    string? Year = null,
    string? PreviewStart = null,
    string? Charter = null,
    string? Genre = null,
    string? Version = null,
    string? JapaneseArtist = null,
    string? JapaneseTitle = null)
{
    /// <summary>True when no field is set.</summary>
    public bool IsEmpty => Title is null && Artist is null && Album is null && Year is null && PreviewStart is null && Charter is null &&
                           Genre is null && Version is null && JapaneseArtist is null && JapaneseTitle is null;
}

/// <summary>
///     Stores the generated Rocksmith show lights in the project, as the export dialog's "Generate show lights" does.
///     <see cref="SongLengthMs" /> is the song's length (the MCP server fills it in; zero or less is derived from the chart).
///     <see cref="Overwrite" /> replaces show lights the project already has; without it those are left alone and the step is refused.
/// </summary>
[ChartOperation("Store the generated show lights in the project, as the export dialog's Generate show lights does; refused when the project already has show lights, unless overwrite is set.",
    Codes.NoChange, Codes.Conflict)]
public sealed record GenerateShowlightsStep(double SongLengthMs, bool Overwrite = false) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "generate-showlights";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>One show light of type <see cref="Type" /> (a catalogue name such as FOG_BLUE) added at <see cref="Ms" />.</summary>
[ChartOperation("Add one show light (fog, beam or laser, by its type name such as FOG_BLUE) at a time.",
    Codes.Malformed, Codes.NoChange)]
public sealed record AddShowlightStep(string Type, double Ms) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "add-showlight";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>Show light <see cref="Index" /> (its place in the project's list, as get_showlights numbers it) moved to <see cref="Ms" />.</summary>
[ChartOperation("Move one show light, named by its index in get_showlights, to another time.",
    Codes.Malformed, Codes.NoChange)]
public sealed record MoveShowlightStep(int Index, double Ms) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "move-showlight";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>Show light <see cref="Index" /> (its place in the project's list, as get_showlights numbers it) removed.</summary>
[ChartOperation("Remove one show light, named by its index in get_showlights.", Codes.Malformed)]
public sealed record RemoveShowlightStep(int Index) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "remove-showlight";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>Marks the audio check spots (D110) of an arrangement checked, as the Issues tab's "Checked" and "All checked" do.</summary>
[ChartOperation("Mark the audio check spots of an arrangement checked: the first one, or all of them, as the Issues tab does.",
    Codes.UnknownArrangement, Codes.NoChange)]
public sealed record SetAudioCheckSpotsStep(ChartArrangementTarget Arrangement, AudioCheckMark Mark) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "set-audio-check-spots";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>
///     Sets song metadata as the Song metadata dialog's Save does (<see cref="SetSongMetadataAction" />). The preview start may not
///     lie after the song's end; <see cref="SongLengthMs" /> is the song's length (zero or less: not checked).
/// </summary>
[ChartOperation("Set the song's title, artist, album, year, preview start, charter, genre, version or original-script names, as the Song metadata dialog's Save does; fields left out stay.",
    Codes.Malformed, Codes.OutsideSong, Codes.NoChange)]
public sealed record SetSongMetadataStep(SongMetadataChange Change, double SongLengthMs) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "set-song-metadata";

    /// <inheritdoc />
    public override string Op => Name;
}
