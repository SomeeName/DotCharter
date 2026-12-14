using DotCharter.Core.Linking;
using DotCharter.Services.Editing.Anchors;
using DotCharter.Services.Editing.ChordShapes;
using DotCharter.Services.Editing.Validation.Rules;

namespace DotCharter.Services.Editing.Validation;

/// <summary>
///     What the Issues tab's Fix would do for one finding, in the words of its button and tip (the Issues tab's resx keys),
///     so an outside client (MCP <c>get_findings</c>) learns whether a fix exists and what it changes before it asks for
///     one. <see cref="Fix" /> is the default repair, <see cref="Alternative" /> the second button, if any.
/// </summary>
public sealed record IssueFixPreview(IssueTextRef Fix, IssueTextRef FixTip, IssueTextRef? Alternative, IssueTextRef? AlternativeTip)
{
    /// <summary>
    ///     The preview of the repair <see cref="IssueFixPlanner.Default" /> would make for <paramref name="issue" />, in the
    ///     same order it picks one; null when it has none. D110 (checked by listening) is never offered here either.
    /// </summary>
    public static IssueFixPreview? Of(IChordNamingPolicy policy, ArrangementIssue issue, Arrangement? arrangement, ChartLevel? level, IList<BeatMarker>? beats,
        ChartProject? project = null)
    {
        ArgumentNullException.ThrowIfNull(issue);
        if (LyricStyleFix.For(issue, project) is { } lyric)
        {
            return Plain(lyric.IsSplit ? "Inspector_IssueFix_LyricSplit" : "Inspector_IssueFix_LyricText",
                lyric.IsSplit ? "Inspector_IssueFix_LyricSplitTip" : "Inspector_IssueFix_LyricTextTip", lyric.Text);
        }

        if (ShowlightFixes.ClosingFog(issue, project) is { } fog)
            return Plain("Inspector_IssueFix_ClosingFog", "Inspector_IssueFix_ClosingFogTip", fog.Colour);
        if (ShowlightFixes.ExtendBeatMap(issue, project) != null)
            return Plain("Inspector_IssueFix_ExtendBeatMap", "Inspector_IssueFix_ExtendBeatMapTip");
        if (arrangement == null) return null;
        if (IssueFixPlanner.ToneToDeclare(issue, arrangement) is { } tone)
            return Plain("Inspector_IssueFix_DeclareTone", "Inspector_IssueFix_DeclareToneTip", tone);
        if (IssueFixPlanner.MergeCopies(issue, arrangement, beats) != null)
            return Plain("Inspector_IssueFix_MergeUnnamedCopies", "Inspector_IssueFix_MergeUnnamedCopiesTip");
        if (IssueFixPlanner.Trim(issue, arrangement, level, beats) != null) return Trim(issue);
        if (IssueFixPlanner.Snap(issue, level, beats) != null) return Plain("Inspector_IssueFix_SnapToGrid", "Inspector_IssueFix_SnapToGridTip");
        if (IssueFixPlanner.Placement(policy, issue, arrangement, level, beats, project) != null)
        {
            var (label, tip) = IssueFixPlanner.PlacementText(policy, issue, arrangement, level, beats);
            if (IssueFixPlanner.PlacementAlternative(policy, issue, arrangement, level, beats) == null) return Plain(label, tip);
            var (moveLabel, moveTip) = IssueFixPlanner.PlacementText(policy, issue);
            return new IssueFixPreview(new IssueTextRef(label), new IssueTextRef(tip), new IssueTextRef(moveLabel), new IssueTextRef(moveTip));
        }

        var (repair, nudge) = IssueFixPlanner.Find(issue, arrangement, level, beats);
        if (repair != null && level != null && repair.Default(level) != null) return Repair(repair);
        return nudge is { CanApply: true } ? Plain("Inspector_IssueFix_ToneEarlier", "Inspector_IssueFix_ToneEarlierTip") : null;
    }

    private static IssueFixPreview Plain(string label, string tip, params object[] labelArgs) =>
        new(new IssueTextRef(label, labelArgs.Length == 0 ? null : labelArgs), new IssueTextRef(tip), null, null);

    private static IssueFixPreview Trim(ArrangementIssue issue)
    {
        if (issue.Type == ArrangementIssueType.HarmonicVibrato) return Plain("Inspector_IssueFix_RemoveVibrato", "Inspector_IssueFix_RemoveVibratoTip");
        if (issue.Type == ArrangementIssueType.HopoIntoSameNote) return Plain("Inspector_IssueFix_RemoveHopo", "Inspector_IssueFix_RemoveHopoTip");
        if (issue.Type is ArrangementIssueType.AnchorBeforeFirstNote or ArrangementIssueType.AnchorBetweenNotes or ArrangementIssueType.AnchorInsideSustain
            or ArrangementIssueType.RuleFhpShiftOffNote)
        {
            return Plain("Inspector_IssueFix_MoveAnchorToNextNote", "Inspector_IssueFix_MoveAnchorToNextNoteTip");
        }

        if (issue.Type == ArrangementIssueType.SustainUnderFiveMs) return Plain("Inspector_IssueFix_ClearSustain", "Inspector_IssueFix_ClearSustainTip");
        if (issue.Type is not (ArrangementIssueType.SustainTooCloseToNext or ArrangementIssueType.HandShapeGap))
            return Plain("Inspector_IssueFix_TrimToBoundary", "Inspector_IssueFix_TrimToBoundaryTip");
        var gap = MinNoteDistanceText.Of(MinNoteDistanceText.GapOf(issue) ?? SpacingGap.AppDefault);
        return new IssueFixPreview(new IssueTextRef("Inspector_IssueFix_TrimToGap", [gap]), new IssueTextRef("Inspector_IssueFix_TrimToGapTip", [gap]),
            null, null);
    }

    private static IssueFixPreview Repair(IndexAnchorRepair repair)
    {
        var anchorFix = AnchorFix(repair);
        if (!repair.PrefersRefinger) return new IssueFixPreview(anchorFix.Label, anchorFix.Tip, null, null);
        var fingering = Fingering(repair.Refinger!);
        var tip = new IssueTextRef(repair.FromHandShape ? "Inspector_IssueFix_UseShapeFingeringTip" : "Inspector_IssueFix_RefingerTip",
            [repair.Anchor.Fret, fingering]);
        var label = repair.FromHandShape
            ? new IssueTextRef("Inspector_IssueFix_UseShapeFingering", [fingering])
            : new IssueTextRef("Inspector_IssueFix_Refinger", [repair.Evidence, fingering]);
        return repair.HasAnchorFix
            ? new IssueFixPreview(label, tip, anchorFix.Label, anchorFix.Tip)
            : new IssueFixPreview(label, tip, null, null);
    }

    private static (IssueTextRef Label, IssueTextRef Tip) AnchorFix(IndexAnchorRepair repair) => repair.WidenTo is { } width
        ? (new IssueTextRef("Inspector_IssueFix_WidenAnchor", [width]),
            new IssueTextRef("Inspector_IssueFix_WidenAnchorTip", [repair.Anchor.Fret, repair.Anchor.Width, width]))
        : (new IssueTextRef("Inspector_IssueFix_MoveAnchor", [repair.MoveAnchorTo ?? repair.Anchor.Fret]),
            new IssueTextRef("Inspector_IssueFix_MoveAnchorTip", [repair.Anchor.Fret, repair.MoveAnchorTo ?? repair.Anchor.Fret]));

    // "1-3": the fingers of the fretted strings, lowest string first (as the Issues tab writes it).
    private static string Fingering(ChordTemplate template) =>
        string.Join('-', template.Frets.Keys.Order()
            .Select(s => template.Fingers.TryGetValue(s, out var f) && f >= 0 ? f.ToString(System.Globalization.CultureInfo.InvariantCulture) : "x"));
}
