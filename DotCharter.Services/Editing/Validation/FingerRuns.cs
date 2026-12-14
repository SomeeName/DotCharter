using DotCharter.Services.State;

namespace DotCharter.Services.Editing.Validation;

/// <summary>
///     D124: under one FHP, several single notes in a row fall on the ring finger and the pinky, with at least
///     one on the pinky, while the lowest fretted sound that FHP governs sits on neither the index nor the middle
///     finger. The hand is too low for the passage: moved so the lowest note sits under the index, the same notes are
///     played with the lower fingers (9 9 9 8 from FHP 6 is pinky, pinky, pinky, ring; from FHP 8 it is middle, middle,
///     middle, index). Read for <c>Rules/FingerRunRule</c>, its fix, and the FHP generator (<c>FretAnchors/FingerRunPass</c>).
///     <para>
///         The finger is the one Rocksmith derives, fret minus FHP plus one. Left alone: an FHP wider than four frets
///         (its fingers spread), a span with a slide (the slide decides the finger, D123 and I43), a run of only the ring
///         finger (the finished charts play the fret two above the index with the ring all the time) and a passage whose
///         lowest note sits above fret <see cref="Rules.FretHandPositionRule.HighestComfortableAnchorFret" /> (no
///         comfortable FHP is left to move to).
///     </para>
/// </summary>
public static class FingerRuns
{
    /// <summary>Fewest notes in a row on the ring finger and pinky that count as a run.</summary>
    internal const int MinRun = 3;

    private const int Ring = 3;
    private const int Pinky = 4;

    /// <summary>One run: the FHP, the run's first note, how many notes it holds and the lowest fret the FHP governs.</summary>
    public readonly record struct Run(FretAnchor Anchor, GuitarNote First, int Length, int Lowest);

    /// <summary>Every run over <paramref name="anchors" /> for the sounds of <paramref name="level" />, one per FHP.</summary>
    public static List<Run> Find(ChartLevel level, IReadOnlyList<FretAnchor> anchors)
    {
        ArgumentNullException.ThrowIfNull(level);
        ArgumentNullException.ThrowIfNull(anchors);
        var sorted = anchors.OrderBy(a => a.Position).ToList();
        var runs = new List<Run>();
        for (var i = 0; i < sorted.Count; i++)
        {
            if (i + 1 < sorted.Count && sorted[i + 1].Position == sorted[i].Position) continue;
            FractionalPosition? end = i + 1 < sorted.Count ? sorted[i + 1].Position : null;
            if (Of(level, sorted[i], end) is { } run) runs.Add(run);
        }

        return runs;
    }

    /// <summary>
    ///     D124's fix planned on <paramref name="anchors" />: the FHP moved onto the passage's lowest fret, same width.
    ///     When the FHP before it, or the one after it, then says the same, that one goes instead (an FHP after it that a
    ///     phrase needs of its own stays). Null when the move would put the FHP on or below the capo.
    /// </summary>
    public static (List<FretAnchor> Removed, (FretAnchor Old, FretAnchor New)? Changed)? Plan(ChartLevel level,
        IReadOnlyList<FretAnchor> anchors, IReadOnlyList<FractionalPosition> phraseStarts, Run run, int capo)
    {
        ArgumentNullException.ThrowIfNull(level);
        ArgumentNullException.ThrowIfNull(anchors);
        var anchor = run.Anchor;
        if (run.Lowest < FretLimits.MinAnchorFret(capo)) return null;
        var sorted = anchors.OrderBy(a => a.Position).ToList();
        var index = sorted.IndexOf(anchor);
        var next = index + 1 < sorted.Count ? sorted[index + 1] : null;
        var moved = anchor.Clone();
        moved.Fret = run.Lowest;
        var previous = index > 0 ? sorted[index - 1] : null;
        var removed = new List<FretAnchor>();
        (FretAnchor, FretAnchor)? changed = (anchor, moved);
        if (previous != null && Same(previous, moved) && !FhpRedundancy.HoldsPhrase(level, sorted, phraseStarts, anchor))
        {
            removed.Add(anchor);
            changed = null;
        }

        if (next != null && Same(next, moved) && !FhpRedundancy.HoldsPhrase(level, sorted, phraseStarts, next)) removed.Add(next);
        return (removed, changed);
    }

    /// <summary>D124: the fix for <paramref name="issue" /> as one undo step, or null (see <see cref="Plan" />).</summary>
    public static IChartAction? Fix(Arrangement arrangement, ChartLevel level, ArrangementIssue issue)
    {
        ArgumentNullException.ThrowIfNull(arrangement);
        ArgumentNullException.ThrowIfNull(level);
        ArgumentNullException.ThrowIfNull(issue);
        if (issue.Type != ArrangementIssueType.FingerRunOffIndex || issue.Anchor is not { } target) return null;
        var anchors = level.Anchors.ToList();
        if (Find(level, anchors).FirstOrDefault(r => ReferenceEquals(r.Anchor, target)) is not { Anchor: not null } run) return null;
        var phrases = PhraseMarkers.Playable(arrangement).Select(p => p.Position).ToList();
        if (Plan(level, anchors, phrases, run, arrangement.Capo) is not var (removed, changed)) return null;

        var actions = new List<IChartAction>();
        if (removed.Count > 0) actions.Add(new RemoveAnchorsAction(level.Anchors, removed));
        if (changed is var (old, now)) actions.Add(new MutateAnchorsAction(level.Anchors, [old], [old.Clone()], [now]));
        return AnchorShiftFixes.Guarded(arrangement, level, actions.Count == 1 ? actions[0] : new CompositeAction(actions));
    }

    private static bool Same(FretAnchor a, FretAnchor b) => a.Fret == b.Fret && a.Width == b.Width;

    // The run under `anchor` up to `end`, or null.
    private static Run? Of(ChartLevel level, FretAnchor anchor, FractionalPosition? end)
    {
        if (anchor.Width > HandModel.HandWidth) return null;
        bool In(FractionalPosition at) => at >= anchor.Position && (end is not { } e || at < e);
        var notes = level.Notes.Where(n => In(n.Position)).ToList();
        var chords = level.Chords.Where(c => In(c.Position)).ToList();
        if (notes.Any(n => n.SlideTo is > 0) || chords.Any(c => c.ChordNotes.Any(cn => cn.SlideTo is > 0))) return null;
        // A slide from before the FHP that is still sounding at it: the finger it slides with is decided there.
        if (level.Notes.Any(n => n.SlideTo is > 0 && n.Position < anchor.Position && n.EndPosition >= anchor.Position)) return null;

        var frets = notes.Where(n => n.Fret > 0).Select(n => n.Fret)
            .Concat(chords.SelectMany(c => c.ChordNotes).Where(cn => cn.Fret > 0).Select(cn => cn.Fret)).ToList();
        if (frets.Count == 0) return null;
        var lowest = frets.Min();
        if (lowest - anchor.Fret + 1 < Ring || lowest > Rules.FretHandPositionRule.HighestComfortableAnchorFret) return null;

        // Sounds in time order: a lone single note is a step of the run; a chord, a double stop or an open string ends it.
        var steps = notes.GroupBy(n => n.Position).Select(g => (At: g.Key, Note: g.Count() == 1 && g.First().Fret > 0 ? g.First() : null))
            .Concat(chords.Select(c => (At: c.Position, Note: (GuitarNote?)null)))
            .OrderBy(s => s.At).ToList();
        (GuitarNote? First, int Length, bool Pinky) current = (null, 0, false);
        (GuitarNote? First, int Length) best = (null, 0);
        foreach (var (_, note) in steps)
        {
            if (note == null || note.Fret - anchor.Fret + 1 < Ring)
            {
                current = (null, 0, false);
                continue;
            }

            current = (current.First ?? note, current.Length + 1, current.Pinky || note.Fret - anchor.Fret + 1 >= Pinky);
            if (current.Pinky && current.Length >= MinRun && current.Length > best.Length) best = (current.First, current.Length);
        }

        return best.First is { } first ? new Run(anchor, first, best.Length, lowest) : null;
    }
}
