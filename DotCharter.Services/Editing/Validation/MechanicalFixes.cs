using DotCharter.Services.Editing.ChordShapes;
using DotCharter.Services.Editing.Tones;
using DotCharter.Services.Editing.Validation.Rules;
using DotCharter.Services.State;

namespace DotCharter.Services.Editing.Validation;

/// <summary>
///     Findings whose message already names the one edit that clears them, each repaired as one undo step on the live
///     chart. <see cref="IssueFixPlanner.Placement" /> asks here, so the Issues tab, <c>fixFinding</c> and Fix all
///     make the same edit.
///     <list type="bullet">
///         <item>I47, an anchor within 4 ms of an unpitched slide's end: the anchor stays and the slide's tail gets a
///         1/32 note shorter (a 1/16 when a 1/32 is still too close), so the slide ends clearly before the anchor.</item>
///         <item>D25, a tone change to the tone that is already on: the change is removed.</item>
///         <item>L17, a hand shape that starts before the previous one ends: the previous one ends where it starts.</item>
///         <item>D20, a tone change before the first note: its tone becomes the starting tone and the change is removed
///         (only removed when another change follows it before the first note, since that one wins).</item>
///         <item>D128, an FHP shift one note late: the FHP moves onto the first of the notes that already need it, unless
///         that spot is inside a hand shape (I20) or the move leaves a phrase without its own FHP.</item>
///         <item>I21, an anchor at a phrase start inside a hand shape: <see cref="HandShapeAnchorFixes.SplitAtPhraseBoundary" />.</item>
///         <item>I33, L06 and D11: <see cref="ChordGripFixes" />; I26, D84 and D119: <see cref="StructureFixes" />.</item>
///     </list>
/// </summary>
public static class MechanicalFixes
{
    /// <summary>How close (whole ms, as DLC Builder rounds) an unpitched slide's end may sit to an anchor (AnchorRule).</summary>
    private const int SlideEndGapMs = 4;

    /// <summary>The fix of <paramref name="issue" /> when it is one of the findings above, or null.</summary>
    public static IChartAction? For(IChordNamingPolicy policy, Arrangement arrangement, ChartLevel? level, ArrangementIssue issue,
        IList<BeatMarker>? beats, ChartProject? project = null)
    {
        ArgumentNullException.ThrowIfNull(issue);
        return issue.Type switch
        {
            ArrangementIssueType.AnchorCloseToUnpitchedSlide when level != null && beats != null => ShortenSlideTail(level, issue, beats),
            ArrangementIssueType.RepeatedTone when beats != null => RemoveRepeatedTone(arrangement, issue, beats),
            ArrangementIssueType.ToneChangeBeforeFirstNote when beats != null => StartWithTone(arrangement, issue, beats),
            ArrangementIssueType.OverlappingHandShapes when level != null => EndPreviousShape(level, issue),
            ArrangementIssueType.FhpShiftLate when level != null => ShiftOntoLateNotes(arrangement, level, issue),
            ArrangementIssueType.AnchorInsideHandShapeAtPhraseBoundary when level != null && beats != null =>
                HandShapeAnchorFixes.SplitAtPhraseBoundary(arrangement, level, issue, beats),
            _ => ChordGripFixes.For(policy, arrangement, issue, beats, project) ?? (beats == null ? null : StructureFixes.For(arrangement, issue, beats))
        };
    }

    /// <summary>
    ///     I47: every unpitched slide on <paramref name="level" /> ending within 4 ms of the anchor loses a 1/32 note of its
    ///     tail, or a 1/16 when that is still too close. Null when a slide is too short to lose either.
    /// </summary>
    private static IChartAction? ShortenSlideTail(ChartLevel level, ArrangementIssue issue, IList<BeatMarker> beats)
    {
        if (issue is not { TimeMs: { } timeMs, Anchor: { } anchor } || !level.Anchors.Contains(anchor)) return null;
        var anchorMs = (int)Math.Round(timeMs);
        var close = level.Notes.Where(n => n.UnpitchedSlide && Math.Abs(EndMs(n, n.EndPosition, beats) - anchorMs) < SlideEndGapMs).ToList();
        if (close.Count == 0 || close.Any(n => Shortened(n, anchorMs, beats) == null)) return null;
        return new MutateNotesAction(level.Notes, close, n => n.Sustain = Shortened(n, anchorMs, beats)!.Value - n.Position);
    }

    /// <summary>The slide's new end: a 1/32 note earlier, else a 1/16, as long as it is clear of the anchor and after the note's start.</summary>
    private static FractionalPosition? Shortened(GuitarNote note, int anchorMs, IList<BeatMarker> beats)
    {
        var end = note.EndPosition;
        for (var step = 0; step < 2; step++)
        {
            end = ToneChangeNudge.ThirtySecondEarlier(end, beats);
            if (end <= note.Position) return null;
            if (Math.Abs(EndMs(note, end, beats) - anchorMs) >= SlideEndGapMs) return end;
        }

        return null;
    }

    /// <summary>The end the export writes, in whole ms: the rounded start plus the rounded length.</summary>
    private static int EndMs(GuitarNote note, FractionalPosition end, IList<BeatMarker> beats) =>
        (int)Math.Round(note.Position.GetPositionMs(beats)) + (int)Math.Round(end.GetPositionMs(beats) - note.Position.GetPositionMs(beats));

    /// <summary>D25: the change at the finding's time that switches to the tone already on, removed.</summary>
    private static IChartAction? RemoveRepeatedTone(Arrangement arrangement, ArrangementIssue issue, IList<BeatMarker> beats)
    {
        if (issue.TimeMs is not { } timeMs) return null;
        var active = string.IsNullOrWhiteSpace(arrangement.StartingTone) ? arrangement.ToneBase : arrangement.StartingTone;
        foreach (var change in arrangement.ToneChanges.OrderBy(c => c.Position).ToList())
        {
            var repeated = !string.IsNullOrWhiteSpace(change.ToneName) && SameName(change.ToneName, active);
            if (repeated && ValidationTimeMatch.Coincide(change.Position.GetPositionMs(beats), timeMs))
                return new RemoveToneChangesAction(arrangement.ToneChanges, [change]);
            active = change.ToneName;
        }

        return null;
    }

    /// <summary>
    ///     D20: the change before the first note removed, and its tone made the starting tone, unless a later change before
    ///     the first note takes over anyway.
    /// </summary>
    private static IChartAction? StartWithTone(Arrangement arrangement, ArrangementIssue issue, IList<BeatMarker> beats)
    {
        if (issue.TimeMs is not { } timeMs) return null;
        var changes = arrangement.ToneChanges.OrderBy(c => c.Position).ToList();
        var index = changes.FindIndex(c => ValidationTimeMatch.Coincide(c.Position.GetPositionMs(beats), timeMs));
        if (index < 0 || string.IsNullOrWhiteSpace(changes[index].ToneName)) return null;
        var change = changes[index];
        var remove = new RemoveToneChangesAction(arrangement.ToneChanges, [change]);
        var firstSound = arrangement.Levels.SelectMany(l => l.Notes.Select(n => n.Position).Concat(l.Chords.Select(c => c.Position)))
            .DefaultIfEmpty(change.Position).Min();
        if (index + 1 < changes.Count && changes[index + 1].Position < firstSound) return remove;
        return new CompositeAction([new SetStartingToneAction(arrangement, change.ToneName), remove]);
    }

    private static bool SameName(string? a, string? b) => string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>L17: the hand shape before the finding's one ends where that one starts.</summary>
    private static IChartAction? EndPreviousShape(ChartLevel level, ArrangementIssue issue)
    {
        if (issue.HandShape is not { } shape || !level.HandShapes.Contains(shape)) return null;
        var previous = level.HandShapes.Where(h => !ReferenceEquals(h, shape) && h.Position < shape.Position)
            .OrderBy(h => h.Position).LastOrDefault();
        if (previous == null || previous.EndPosition <= shape.Position) return null;
        var trimmed = previous.Clone();
        trimmed.EndPosition = shape.Position;
        return new MutateHandShapesAction(level.HandShapes, [previous], [previous.Clone()], [trimmed]);
    }

    /// <summary>D128: the late FHP moved onto the first note that already needs it, or null when that is not clean.</summary>
    private static IChartAction? ShiftOntoLateNotes(Arrangement arrangement, ChartLevel level, ArrangementIssue issue)
    {
        if (issue.Anchor is not { } anchor || !level.Anchors.Contains(anchor)) return null;
        if (HandShiftTimingRule.LateShiftTarget(level, anchor) is not { } to || AnchorShiftFixes.ShapeAround(level, to) != null) return null;
        var moved = anchor.Clone();
        moved.Position = to;
        return AnchorShiftFixes.Guarded(arrangement, level, new MutateAnchorsAction(level.Anchors, [anchor], [anchor.Clone()], [moved]));
    }
}
