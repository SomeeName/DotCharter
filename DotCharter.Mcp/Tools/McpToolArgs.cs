using DotCharter.Services.Editing.Proposals;

namespace DotCharter.Mcp.Tools;

/// <summary>Arguments of a tool that takes none.</summary>
internal sealed record NoArgs;

/// <summary>Picks an arrangement: its index AND its name; a mismatch is rejected.</summary>
internal sealed record ArrangementArgs(int Arrangement, string ArrangementName);

/// <summary>An arrangement and an optional measure range (1-based, inclusive), with a paging cursor.</summary>
internal sealed record BeatsArgs(int Arrangement, string ArrangementName, int? FromMeasure = null, int? ToMeasure = null,
    string? Cursor = null);

/// <summary>
///     An arrangement, a range in measures (1-based, inclusive) or in milliseconds (end exclusive),
///     the level (the one the editor shows when absent) and a paging cursor.
/// </summary>
internal sealed record RangeArgs(
    int Arrangement,
    string ArrangementName,
    int? FromMeasure = null,
    int? ToMeasure = null,
    double? FromMs = null,
    double? ToMs = null,
    int? Level = null,
    string? Cursor = null);

/// <summary>An arrangement and a paging cursor.</summary>
internal sealed record StructureArgs(int Arrangement, string ArrangementName, string? Cursor = null);

/// <summary>An arrangement, optionally the template ids to show, and a paging cursor.</summary>
internal sealed record TemplateArgs(int Arrangement, string ArrangementName, int[]? Ids = null, string? Cursor = null);

/// <summary>An arrangement, an optional range and finding codes, and a paging cursor.</summary>
internal sealed record FindingArgs(
    int Arrangement,
    string ArrangementName,
    int? FromMeasure = null,
    int? ToMeasure = null,
    double? FromMs = null,
    double? ToMs = null,
    string[]? Codes = null,
    string? Cursor = null);

/// <summary>One of this client's proposals.</summary>
internal sealed record WithdrawArgs(string Id);

/// <summary>A note as the client read it.</summary>
internal sealed record NoteEcho(string At, int String, int Fret);

/// <summary>A chord as the client read it: one fret per string, −1 for an unused string.</summary>
internal sealed record ChordEcho(string At, int[] Frets);

/// <summary>A chord with the fingers proposed for it (one per string, −1 for none).</summary>
internal sealed record FingeringChord(string At, int[] Frets, int[] Fingers);

/// <summary>A chord with the name proposed for its shape.</summary>
internal sealed record NamedChord(string At, int[] Frets, string Name);

/// <summary>An FHP anchor: where it starts, its fret and its width.</summary>
internal sealed record AnchorArg(string At, int Fret, int Width);

/// <summary>New FHP anchors for <c>[start, end)</c> with the echo of every note and chord there.</summary>
internal sealed record ProposeAnchorsArgs(
    int Arrangement,
    string ArrangementName,
    long Revision,
    string Start,
    AnchorArg[] Anchors,
    NoteEcho[] Notes,
    ChordEcho[] Chords,
    string? End = null,
    int? Level = null);

/// <summary>Fingers for listed chords.</summary>
internal sealed record ProposeFingeringArgs(int Arrangement, string ArrangementName, long Revision, FingeringChord[] Chords,
    int? Level = null);

/// <summary>A name for each listed chord's shape.</summary>
internal sealed record ProposeChordNamesArgs(int Arrangement, string ArrangementName, long Revision, NamedChord[] Chords,
    int? Level = null);

/// <summary>
///     One structure change: <c>from</c> and <c>oldName</c> quote the marker as read, <c>to</c>
///     and <c>name</c> are the proposal.
/// </summary>
internal sealed record StructureChangeArg(
    ChartStructureOp Op,
    ChartStructureKind Kind,
    string? From = null,
    string? OldName = null,
    string? To = null,
    string? Name = null);

/// <summary>Sections and phrases to add, rename, move or remove.</summary>
internal sealed record ProposeStructureArgs(int Arrangement, string ArrangementName, long Revision, StructureChangeArg[] Changes);
