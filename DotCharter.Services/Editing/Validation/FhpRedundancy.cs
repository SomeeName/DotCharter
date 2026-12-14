using DotCharter.Services.State;

namespace DotCharter.Services.Editing.Validation;

/// <summary>
///     FHP changes that do nothing for the hand, read for the checks D125 to D127 (<c>Rules/FhpChangeRule</c>),
///     their fixes, and the FHP generator's last pass (<c>FretAnchors/FhpTidyPass</c>):
///     <list type="bullet">
///         <item>D125 width only: an FHP on the same fret as the one before it, wider than anything it holds needs.
///         Narrowing back to the hand's width, or widening for a sound that reaches past it, is a real change.</item>
///         <item>D126 repeat: an FHP identical to the one before it, inside <see cref="RepeatBeats" /> beat of it. The
///         FHP a phrase needs of its own (E06) is never one, and neither is a restatement further on: the finished
///         charts restate the hand often. The generator drops every repeat, however far.</item>
///         <item>D127 one-fret bounce: the hand goes one fret away and comes straight back (13, 14, 13) within
///         <see cref="BounceBeats" /> beat, while every single note it plays there also fits the FHP it left and none
///         needs the move: none sits on the new index fret or, for a move up, on the top fret of the old hand.</item>
///     </list>
///     An FHP where a pitched slide ends is the slide's (D123) and is never judged here, and two FHPs on one spot are
///     L16's.
/// </summary>
public static class FhpRedundancy
{
    /// <summary>
    ///     How far back, in beats, the identical FHP may start for a restatement to count as a repeat ("at one spot").
    ///     The finished charts restate the hand often, a beat or two after the last FHP: on the 190 reference
    ///     arrangements a 2-beat window reports 105 repeats in 60 arrangements, a half beat 13 (validation-and-fixing guide).
    /// </summary>
    internal const double RepeatBeats = 0.5;

    /// <summary>Longest a one-fret move may last before the hand comes back, in beats, to count as a bounce.</summary>
    internal const double BounceBeats = 1;

    /// <summary>Which of the three a finding is.</summary>
    public enum Kind
    {
        WidthOnly,
        Repeat,
        Bounce
    }

    /// <summary>
    ///     One finding: <see cref="Anchor" /> is the FHP that does nothing, <see cref="Previous" /> the one before it and,
    ///     for a bounce, <see cref="Back" /> the one that returns.
    /// </summary>
    public readonly record struct Finding(Kind Kind, FretAnchor Anchor, FretAnchor Previous, FretAnchor? Back);

    /// <summary>
    ///     Every finding over <paramref name="anchors" /> (the level's own, or a generated list) for the sounds of
    ///     <paramref name="level" />. <paramref name="phraseStarts" /> are the playable phrase starts, in order: an FHP
    ///     a phrase needs of its own is never a repeat. Pass none to judge without phrases (the generator).
    ///     <paramref name="repeatWithin" /> is how far back in beats a repeat may look (default <see cref="RepeatBeats" />).
    /// </summary>
    public static List<Finding> Find(ChartLevel level, IReadOnlyList<FretAnchor> anchors, IReadOnlyList<FractionalPosition> phraseStarts,
        double repeatWithin = RepeatBeats)
    {
        ArgumentNullException.ThrowIfNull(level);
        ArgumentNullException.ThrowIfNull(anchors);
        ArgumentNullException.ThrowIfNull(phraseStarts);
        var sorted = anchors.OrderBy(a => a.Position).ToList();
        var slideEnds = SlideEnds(level);
        var found = new List<Finding>();
        for (var i = 1; i < sorted.Count; i++)
        {
            var (before, anchor) = (sorted[i - 1], sorted[i]);
            if (before.Position == anchor.Position || slideEnds.Contains(anchor.Position)) continue;
            FractionalPosition? end = i + 1 < sorted.Count ? sorted[i + 1].Position : null;
            if (before.Fret == anchor.Fret)
            {
                if (before.Width != anchor.Width && anchor.Width > Math.Max(HandModel.HandWidth, Needed(level, anchor, end)))
                {
                    found.Add(new Finding(Kind.WidthOnly, anchor, before, null));
                }
                else if (before.Width == anchor.Width && (anchor.Position - before.Position).DoubleValue <= repeatWithin
                         && !HoldsPhrase(level, sorted, phraseStarts, anchor))
                {
                    found.Add(new Finding(Kind.Repeat, anchor, before, null));
                }

                continue;
            }

            if (end is { } back && sorted[i + 1] is var returning && !slideEnds.Contains(back)
                && IsBounce(level, before, anchor, returning))
            {
                found.Add(new Finding(Kind.Bounce, anchor, before, returning));
            }
        }

        return found;
    }

    /// <summary>
    ///     The anchors <paramref name="finding" />'s fix takes out and the one it changes in place (old, new), planned on
    ///     <paramref name="anchors" />: a repeat goes; a bounce goes with its return unless the return is the FHP a phrase
    ///     needs or has a width of its own; a width-only FHP goes when the one before it is wide enough, else (or when a
    ///     phrase needs it) takes the width its sounds need.
    /// </summary>
    public static (List<FretAnchor> Removed, (FretAnchor Old, FretAnchor New)? Changed) Plan(ChartLevel level,
        IReadOnlyList<FretAnchor> anchors, IReadOnlyList<FractionalPosition> phraseStarts, Finding finding)
    {
        ArgumentNullException.ThrowIfNull(level);
        ArgumentNullException.ThrowIfNull(anchors);
        var sorted = anchors.OrderBy(a => a.Position).ToList();
        var anchor = finding.Anchor;
        switch (finding.Kind)
        {
            case Kind.Repeat:
                return ([anchor], null);
            case Kind.Bounce:
            {
                var back = finding.Back!;
                var keepBack = back.Width != finding.Previous.Width || HoldsPhrase(level, sorted, phraseStarts, back);
                return (keepBack ? [anchor] : [anchor, back], null);
            }
            default:
            {
                var next = sorted.FirstOrDefault(a => a.Position > anchor.Position)?.Position;
                var needed = Math.Max(HandModel.HandWidth, Needed(level, anchor, next));
                if (needed <= finding.Previous.Width && !HoldsPhrase(level, sorted, phraseStarts, anchor)) return ([anchor], null);
                var changed = anchor.Clone();
                changed.Width = needed <= finding.Previous.Width ? finding.Previous.Width : needed;
                return ([], (anchor, changed));
            }
        }
    }

    /// <summary>
    ///     D125 to D127: the fix for <paramref name="issue" /> as one undo step, or null for another finding, one that no
    ///     longer holds, or a fix that would leave a phrase without its own FHP (E06).
    /// </summary>
    public static IChartAction? Fix(Arrangement arrangement, ChartLevel level, ArrangementIssue issue)
    {
        ArgumentNullException.ThrowIfNull(arrangement);
        ArgumentNullException.ThrowIfNull(level);
        ArgumentNullException.ThrowIfNull(issue);
        if (KindOf(issue.Type) is not { } kind || issue.Anchor is not { } target) return null;
        var phrases = PhraseMarkers.Playable(arrangement).Select(p => p.Position).ToList();
        var anchors = level.Anchors.ToList();
        if (Find(level, anchors, phrases).FirstOrDefault(f => f.Kind == kind && ReferenceEquals(f.Anchor, target)) is not
            { Anchor: not null } finding)
        {
            return null;
        }

        var (removed, changed) = Plan(level, anchors, phrases, finding);
        var actions = new List<IChartAction>();
        if (removed.Count > 0) actions.Add(new RemoveAnchorsAction(level.Anchors, removed));
        if (changed is var (old, now)) actions.Add(new MutateAnchorsAction(level.Anchors, [old], [old.Clone()], [now]));
        return actions.Count == 0
            ? null
            : AnchorShiftFixes.Guarded(arrangement, level, actions.Count == 1 ? actions[0] : new CompositeAction(actions));
    }

    /// <summary>The kind of a D125 to D127 finding, or null for any other.</summary>
    public static Kind? KindOf(ArrangementIssueType type) => type switch
    {
        ArrangementIssueType.FhpWidthOnlyChange => Kind.WidthOnly,
        ArrangementIssueType.FhpRepeated => Kind.Repeat,
        ArrangementIssueType.FhpOneFretBounce => Kind.Bounce,
        _ => null
    };

    /// <summary>
    ///     True when <paramref name="anchor" /> is the only FHP between its phrase's start and that phrase's first sound,
    ///     so the phrase would lose its own FHP without it (E06).
    /// </summary>
    internal static bool HoldsPhrase(ChartLevel level, IReadOnlyList<FretAnchor> anchors, IReadOnlyList<FractionalPosition> phraseStarts,
        FretAnchor anchor)
    {
        var index = -1;
        for (var i = 0; i < phraseStarts.Count && phraseStarts[i] <= anchor.Position; i++) index = i;
        if (index < 0) return false;
        var start = phraseStarts[index];
        FractionalPosition? end = index + 1 < phraseStarts.Count ? phraseStarts[index + 1] : null;
        if (PhraseStartAnchors.FirstSound(level, start, end) is not { } first || anchor.Position > first) return false;
        return !anchors.Any(a => !ReferenceEquals(a, anchor) && a.Position >= start && a.Position <= first);
    }

    // How wide the hand must be from `anchor` for every fretted sound (and pitched slide target) in [anchor, end).
    private static int Needed(ChartLevel level, FretAnchor anchor, FractionalPosition? end)
    {
        var top = Frets(level, anchor.Position, end).DefaultIfEmpty(anchor.Fret).Max();
        return top - anchor.Fret + 1;
    }

    private static IEnumerable<int> Frets(ChartLevel level, FractionalPosition from, FractionalPosition? to)
    {
        bool In(FractionalPosition at) => at >= from && (to is not { } t || at < t);
        foreach (var n in level.Notes.Where(n => In(n.Position)))
        {
            if (n.Fret > 0) yield return n.Fret;
            if (n.SlideTo is > 0 && !n.UnpitchedSlide) yield return n.SlideTo.Value;
        }

        foreach (var cn in level.Chords.Where(c => In(c.Position)).SelectMany(c => c.ChordNotes))
        {
            if (cn.Fret > 0) yield return cn.Fret;
            if (cn.SlideTo is > 0 && !cn.UnpitchedSlide) yield return cn.SlideTo.Value;
        }
    }

    // A one-fret move from `from` to `moved` that `back` undoes within BounceBeats, played only with single notes that
    // fit the hand it left and need nothing of the move.
    private static bool IsBounce(ChartLevel level, FretAnchor from, FretAnchor moved, FretAnchor back)
    {
        if (Math.Abs(moved.Fret - from.Fret) != 1 || back.Fret != from.Fret) return false;
        if ((back.Position - moved.Position).DoubleValue > BounceBeats) return false;
        bool In(FractionalPosition at) => at >= moved.Position && at < back.Position;
        if (level.Chords.Any(c => In(c.Position))) return false;
        var notes = level.Notes.Where(n => In(n.Position)).ToList();
        if (notes.Any(n => n.LeftHandFinger > 0 || n.SlideTo is > 0)) return false;
        var top = from.Fret + Math.Max(HandModel.HandWidth, from.Width) - 1;
        var up = moved.Fret > from.Fret;
        return notes.Where(n => n.Fret > 0)
            .All(n => n.Fret >= from.Fret && n.Fret <= top && n.Fret != moved.Fret && !(up && n.Fret == top));
    }

    private static HashSet<FractionalPosition> SlideEnds(ChartLevel level) =>
    [
        .. level.Notes.Select(SlideHandShift.Of).Concat(level.Chords.Select(SlideHandShift.Of))
            .OfType<SlideHandShift.Slide>().Select(s => s.End)
    ];
}
