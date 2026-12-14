using DotCharter.Services.Editing.Sync;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     The arrangements to compare, each by index AND name; none means every arrangement that is not
///     vocals. With a paging cursor.
/// </summary>
internal sealed record CompareArgs(ArrangementRef[]? Arrangements = null, string? Cursor = null);

/// <summary>Two arrangements to diff, each by index AND name, with a paging cursor.</summary>
internal sealed record DiffArgs(ArrangementRef From, ArrangementRef To, string? Cursor = null);

/// <summary>The arrangements to sum up; none means every arrangement that is not vocals.</summary>
internal sealed record OverviewArgs(ArrangementRef[]? Arrangements = null);

/// <summary>
///     The arrangement to copy edits from and the one to copy them onto, each by index AND name, and the selection a
///     copyEdits step would take: the kinds of edit (all when left out) and the measures, 1-based (the whole song when
///     left out).
/// </summary>
internal sealed record SyncArgs(
    ArrangementRef From,
    ArrangementRef To,
    CopyEditsFeature[]? Features = null,
    int? FromMeasure = null,
    int? ToMeasure = null);

/// <summary>A kind of edit a copyEdits step or <c>preview_sync</c> may pick.</summary>
internal enum CopyEditsFeature
{
    /// <summary>Everything a note or chord carries but its fingering.</summary>
    Techniques,

    /// <summary>Chord fingerings and single-note fingers.</summary>
    Fingerings,

    /// <summary>Hand shapes.</summary>
    HandShapes,

    /// <summary>FHP anchors.</summary>
    Anchors
}

/// <summary>Turns the kinds of edit a client names into the sync's flags.</summary>
internal static class CopyEditsFeatures
{
    /// <summary>The flags for <paramref name="features" />; null (all) when left out.</summary>
    public static ArrangementSyncFeatures? Of(CopyEditsFeature[]? features) =>
        features?.Aggregate(ArrangementSyncFeatures.None, (all, f) => all | f switch
        {
            CopyEditsFeature.Techniques => ArrangementSyncFeatures.Techniques,
            CopyEditsFeature.Fingerings => ArrangementSyncFeatures.Fingerings,
            CopyEditsFeature.HandShapes => ArrangementSyncFeatures.HandShapes,
            _ => ArrangementSyncFeatures.Anchors
        });
}

/// <summary>
///     The arrangements whose notes the song form compares (none means every arrangement that is not vocals), and the
///     measures to list rows for, 1-based (all when left out). Repeats and boundaries always cover the whole song. Audio
///     adds the per-measure audio facts (vocals and guitar present, onsets per stem).
/// </summary>
internal sealed record SongFormArgs(ArrangementRef[]? Arrangements = null, int? FromMeasure = null, int? ToMeasure = null, bool? Audio = null);

/// <summary>The measures to read, 1-based (from the first, at most <c>McpTabTool.MaxMeasures</c>), and a .gp file to read when the project records none.</summary>
internal sealed record TabArgs(int? FromMeasure = null, int? ToMeasure = null, string? Path = null);

/// <summary>
///     The arrangement to check against a Guitar Pro track; the track's id (from <c>get_tab</c>'s tracks, 0-based; the
///     one named like the arrangement, or the only one, when left out), a .gp file when the project records none, and a paging cursor.
/// </summary>
internal sealed record TabDiffArgs(ArrangementRef Arrangement, int? Track = null, string? Path = null, string? Cursor = null);
