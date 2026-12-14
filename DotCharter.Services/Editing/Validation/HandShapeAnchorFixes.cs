using DotCharter.Core.Linking;
using DotCharter.Services.Editing.ChordShapes;
using DotCharter.Services.Editing.Fingering;
using DotCharter.Services.Editing.HandShapes;
using DotCharter.Services.State;

namespace DotCharter.Services.Editing.Validation;

/// <summary>
///     The Issues-tab fixes that edit the hand shape so an anchor can stay where it is:
///     <list type="bullet">
///         <item>I20 (an anchor inside a hand shape) when the anchor sits a rounding step before the shape's end, or the
///         shape's last sound has already ended there: the shape ends on the anchor, as the editor's resize does
///         (<see cref="HandShapeResize" />), so its grip follows the sounds it still covers; when a chord starts on the
///         anchor the shape is split there instead, so that chord keeps a shape with its own grip. Either way the shape
///         before the anchor leaves the minimum note distance (D15). The anchor move
///         (<see cref="AnchorShiftFixes.OutOfHandShape" />) stays on offer as the alternative.</item>
///         <item>E06 (a phrase with no anchor of its own) when a hand shape crosses the phrase start: the shape is split
///         there as the editor's split does (<see cref="HandShapeSplitter.PlanSplits" />, the tail takes the grip of its
///         own sounds) and the hand position in force is stated again at the phrase start. Only when both parts still
///         play a sound and the anchor fits what the tail plays.</item>
///         <item>I21 (an anchor at a phrase start inside a hand shape): the shape is split at the phrase start the same
///         way, so the first chord of the new phrase gets a hand shape of its own, as DLC Builder's help asks. Only when
///         both parts still play a sound.</item>
///     </list>
///     Both are planned on the live level and return null when they are not clean.
/// </summary>
public static class HandShapeAnchorFixes
{
    /// <summary>How close to the shape's end an anchor counts as sitting on it: an import's rounding step.</summary>
    public const double NearEndMs = 5;

    // The app's default for "hand shape follows the chord template" (AppConfig.SyncHandShapeToChordTemplate).
    private const bool SyncToChords = true;

    /// <summary>
    ///     I20: the hand shape ends on its anchor (or, when a chord starts on the anchor, splits there so the chord keeps a
    ///     shape of its own), leaving the minimum note distance before the anchor; null when that is not clean.
    /// </summary>
    public static IChartAction? TrimToAnchor(IChordNamingPolicy policy, Arrangement arrangement, ChartLevel level, ArrangementIssue issue, IList<BeatMarker>? beats)
    {
        ArgumentNullException.ThrowIfNull(arrangement);
        ArgumentNullException.ThrowIfNull(level);
        ArgumentNullException.ThrowIfNull(issue);
        if (beats == null || issue is not { Type: ArrangementIssueType.AnchorInsideHandShape, Anchor: { } anchor }
            || !level.Anchors.Contains(anchor))
        {
            return null;
        }

        var shape = issue.HandShape ?? AnchorShiftFixes.ShapeAround(level, anchor.Position);
        if (shape is null || !level.HandShapes.Contains(shape)) return null;
        var at = anchor.Position;
        var spacing = issue.Spacing ?? SpacingGap.AppDefault;
        if (at <= shape.Position || at >= shape.EndPosition) return null;

        var kept = Sounds(level).Where(s => s.Start >= shape.Position && s.Start < at).ToList();
        if (kept.Count == 0) return null;
        var nearEnd = shape.EndPosition.GetPositionMs(beats) - at.GetPositionMs(beats) <= NearEndMs;
        var ended = !Sounds(level).Any(s => s.Start >= at && s.Start < shape.EndPosition) && kept.Max(s => s.End) <= at;
        if (!nearEnd && !ended) return null;

        if (level.Chords.Any(c => c.Position >= at && c.Position < shape.EndPosition))
            return Split(arrangement, level, shape, at, beats, null, spacing);

        var next = shape.Clone();
        next.EndPosition = at;
        if (!LeavesGap(level, next, beats, spacing)) return null;
        var grips = new List<ResizeHandShapesAction.GripRewrite>();
        var minted = new List<ChordTemplate>();
        HandShapeResize.RebuildGrips(policy, new FingeringGenerationService(), arrangement, SyncToChords, level.Notes, level.Chords,
            level.HandShapes, [shape], [next], grips, minted);
        return AnchorShiftFixes.Guarded(arrangement, level,
            HandShapeResize.Build(level.HandShapes, arrangement, [shape], [shape.Clone()], [next], grips, minted, null));
    }

    /// <summary>E06: the hand shape across the phrase start split there and the anchor stated again at it, or null.</summary>
    public static IChartAction? SplitAtPhraseStart(Arrangement arrangement, ChartLevel level, ArrangementIssue issue, IList<BeatMarker> beats)
    {
        ArgumentNullException.ThrowIfNull(arrangement);
        ArgumentNullException.ThrowIfNull(level);
        ArgumentNullException.ThrowIfNull(issue);
        ArgumentNullException.ThrowIfNull(beats);
        if (issue is not { Type: ArrangementIssueType.AnchorMissingAtPhraseStart, TimeMs: { } ms }) return null;
        var phrases = PhraseMarkers.Playable(arrangement);
        var index = phrases.FindIndex(p => ValidationTimeMatch.Coincide(p.Position.GetPositionMs(beats), ms));
        if (index < 0) return null;
        var start = phrases[index].Position;
        if (AnchorShiftFixes.ShapeAround(level, start) is not { } shape) return null;
        if (PhraseStartAnchors.Needed(arrangement, level, phrases, index, new FretAnchorGenerationService()) is not { } needed)
            return null;
        needed.Position = start;

        // Both parts must still play something, and what the tail plays must fit the restated anchor.
        if (!Sounds(level).Any(s => s.Start >= shape.Position && s.Start < start)) return null;
        if (!Sounds(level).Any(s => s.Start >= start && s.Start < shape.EndPosition)) return null;
        var after = level.Anchors.Where(a => a.Position > start).MinBy(a => a.Position);
        if (!AnchorShiftFixes.Fits(level, needed, start, after?.Position)) return null;
        return Split(arrangement, level, shape, start, beats, needed, issue.Spacing ?? SpacingGap.AppDefault);
    }

    /// <summary>I21: the hand shape around the anchor at a phrase start split there, or null.</summary>
    public static IChartAction? SplitAtPhraseBoundary(Arrangement arrangement, ChartLevel level, ArrangementIssue issue, IList<BeatMarker> beats)
    {
        ArgumentNullException.ThrowIfNull(arrangement);
        ArgumentNullException.ThrowIfNull(level);
        ArgumentNullException.ThrowIfNull(issue);
        ArgumentNullException.ThrowIfNull(beats);
        if (issue is not { Type: ArrangementIssueType.AnchorInsideHandShapeAtPhraseBoundary, Anchor: { } anchor }
            || !level.Anchors.Contains(anchor))
        {
            return null;
        }

        var at = anchor.Position;
        var shape = issue.HandShape ?? AnchorShiftFixes.ShapeAround(level, at);
        if (shape is null || !level.HandShapes.Contains(shape) || at <= shape.Position || at >= shape.EndPosition) return null;
        if (!Sounds(level).Any(s => s.Start >= shape.Position && s.Start < at)) return null;
        if (!Sounds(level).Any(s => s.Start >= at && s.Start < shape.EndPosition)) return null;
        return Split(arrangement, level, shape, at, beats, null, issue.Spacing ?? SpacingGap.AppDefault);
    }

    // The editor's split of `shape` at `at` (the tail takes the grip of its own sounds), the head ending the minimum note
    // distance before the next attack, plus `anchor` when one is added; null when the head cannot leave that gap.
    private static IChartAction? Split(Arrangement arrangement, ChartLevel level, HandShape shape, FractionalPosition at,
        IList<BeatMarker> beats, FretAnchor? anchor, SpacingGap spacing)
    {
        var splits = HandShapeSplitter.ComputeSplits([shape], [at]);
        if (splits.Count == 0) return null;
        var plan = HandShapeSplitter.PlanSplits(new FingeringGenerationService(), SyncToChords, arrangement, level.Notes, level.Chords, splits);
        if (plan.Added.FirstOrDefault(h => h.Position == shape.Position) is not { } head || !LeavesGap(level, head, beats, spacing)) return null;
        var actions = new List<IChartAction>();
        if (plan.NewTemplates.Count > 0) actions.Add(new AddChordTemplatesAction(arrangement.ChordTemplates, plan.NewTemplates));
        actions.Add(new RemoveHandShapesAction(level.HandShapes, plan.Replaced));
        actions.Add(new AddHandShapesAction(level.HandShapes, plan.Added));
        if (anchor is not null) actions.Add(new AddAnchorsAction(level.Anchors, [anchor]));
        return AnchorShiftFixes.Guarded(arrangement, level, new CompositeAction(actions));
    }

    // Shortens `shape` (a new state, not yet in the level) to leave the minimum note distance before the next attack, as
    // the editor's spacing pass does (D15); false when it cannot without dropping a sound it covers.
    private static bool LeavesGap(ChartLevel level, HandShape shape, IList<BeatMarker> beats, SpacingGap spacing)
    {
        var gaps = HandShapeGap.For(level, beats, spacing);
        gaps.TrimToGap(shape);
        return !gaps.IsTooClose(shape);
    }

    private static IEnumerable<(FractionalPosition Start, FractionalPosition End)> Sounds(ChartLevel level)
    {
        foreach (var n in level.Notes) yield return (n.Position, n.EndPosition);
        foreach (var c in level.Chords) yield return (c.Position, c.EndPosition);
    }
}
