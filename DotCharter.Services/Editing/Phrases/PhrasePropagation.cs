using DotCharter.Services.State;

namespace DotCharter.Services.Editing.Phrases;

/// <summary>What a phrase propagation would do: the one composite (not run yet) and how many iterations it rewrites.</summary>
/// <param name="Action">The removals and additions over every target, or null when there is nothing to rewrite.</param>
/// <param name="Source">The iteration the content is copied from, or null when the arrangement has none like it.</param>
/// <param name="Targets">How many other iterations of the same phrase the action rewrites.</param>
public sealed record PhrasePropagationPlan(CompositeAction? Action, PhraseIteration? Source, int Targets);

/// <summary>
///     The plan behind "edit one repeat, apply to all" (<see cref="PhraseIterationPropagationService" />), apart from
///     the history and the active level so the editor and a chart-steps proposal build the same edit. The span and
///     clipping rules are those on <see cref="PhraseIterationPropagationService" />.
/// </summary>
public static class PhrasePropagation
{
    /// <summary>The history label of a propagation.</summary>
    public const string HistoryLabelKey = "History_PropagatePhrase";

    /// <summary>
    ///     Plans copying <paramref name="source" />'s span of <paramref name="level" /> over every other iteration of its
    ///     phrase in <paramref name="arrangement" />. The source is matched by reference, else by position and phrase.
    /// </summary>
    public static PhrasePropagationPlan Plan(Arrangement arrangement, ChartLevel level, PhraseIteration source)
    {
        ArgumentNullException.ThrowIfNull(arrangement);
        ArgumentNullException.ThrowIfNull(level);
        ArgumentNullException.ThrowIfNull(source);

        // Both stores: a chart placed in the editor has markers and no explicit iterations.
        var iterations = PhraseMarkers.Iterations(arrangement).Iterations.OrderBy(pi => pi.Position).ToList();
        var resolved = iterations.FirstOrDefault(pi => ReferenceEquals(pi, source))
                       ?? iterations.FirstOrDefault(pi => pi.Position == source.Position && pi.PhraseId == source.PhraseId);
        if (resolved == null) return new PhrasePropagationPlan(null, null, 0);

        var targets = iterations.Where(pi => !ReferenceEquals(pi, resolved) && pi.PhraseId == resolved.PhraseId).ToList();
        if (targets.Count == 0) return new PhrasePropagationPlan(null, resolved, 0);

        var sourceStart = resolved.Position;
        var sourceEnd = SpanEnd(iterations, resolved);
        var actions = new List<IChartAction>();
        foreach (var target in targets)
        {
            var targetStart = target.Position;
            var targetEnd = SpanEnd(iterations, target);
            var offset = targetStart - sourceStart;

            // Replace: clear the target's whole span first.
            actions.Add(new RemoveNotesAction(level.Notes, InSpan(level.Notes, n => n.Position, targetStart, targetEnd).ToList()));
            actions.Add(new RemoveChordsAction(level.Chords, InSpan(level.Chords, c => c.Position, targetStart, targetEnd).ToList()));
            actions.Add(new RemoveAnchorsAction(level.Anchors, InSpan(level.Anchors, a => a.Position, targetStart, targetEnd).ToList()));
            actions.Add(new RemoveHandShapesAction(level.HandShapes,
                InSpan(level.HandShapes, h => h.Position, targetStart, targetEnd).ToList()));

            actions.Add(new AddNotesAction(level.Notes, CloneNotes(level, sourceStart, sourceEnd, offset, targetEnd)));
            actions.Add(new AddChordsAction(level.Chords, CloneChords(level, sourceStart, sourceEnd, offset, targetEnd)));
            actions.Add(new AddAnchorsAction(level.Anchors, CloneAnchors(level, sourceStart, sourceEnd, offset, targetEnd)));
            actions.Add(new AddHandShapesAction(level.HandShapes, CloneHandShapes(level, sourceStart, sourceEnd, offset, targetEnd)));
        }

        return new PhrasePropagationPlan(new CompositeAction(actions) { LabelKey = HistoryLabelKey }, resolved, targets.Count);
    }

    /// <summary>The span of an iteration ends at the next iteration's position (any phrase); null = open-ended (last iteration).</summary>
    private static FractionalPosition? SpanEnd(IReadOnlyList<PhraseIteration> sorted, PhraseIteration iteration)
    {
        var index = 0;
        while (index < sorted.Count && !ReferenceEquals(sorted[index], iteration)) index++;
        return index + 1 < sorted.Count ? sorted[index + 1].Position : null;
    }

    private static IEnumerable<T> InSpan<T>(IEnumerable<T> items, Func<T, FractionalPosition> position,
        FractionalPosition start, FractionalPosition? end)
    {
        foreach (var item in items)
        {
            var p = position(item);
            if (p < start) continue;
            if (end.HasValue && p >= end.Value) continue;
            yield return item;
        }
    }

    private static List<GuitarNote> CloneNotes(ChartLevel level, FractionalPosition sourceStart, FractionalPosition? sourceEnd,
        FractionalPosition offset, FractionalPosition? targetEnd)
    {
        var clones = new List<GuitarNote>();
        foreach (var note in InSpan(level.Notes, n => n.Position, sourceStart, sourceEnd))
        {
            var clone = note.Clone();
            clone.Position += offset;
            if (targetEnd.HasValue && clone.Position >= targetEnd.Value) continue;
            for (var i = 0; i < clone.BendValues.Count; i++)
                clone.BendValues[i].Position += offset;

            if (targetEnd.HasValue && clone.Position + clone.Sustain > targetEnd.Value)
                clone.Sustain = targetEnd.Value - clone.Position;
            clones.Add(clone);
        }

        return clones;
    }

    private static List<Chord> CloneChords(ChartLevel level, FractionalPosition sourceStart, FractionalPosition? sourceEnd,
        FractionalPosition offset, FractionalPosition? targetEnd)
    {
        var clones = new List<Chord>();
        foreach (var chord in InSpan(level.Chords, c => c.Position, sourceStart, sourceEnd))
        {
            var clone = chord.Clone();
            clone.Position += offset;
            if (targetEnd.HasValue && clone.Position >= targetEnd.Value) continue;
            foreach (var chordNote in clone.ChordNotes)
            {
                for (var i = 0; i < chordNote.BendValues.Count; i++)
                    chordNote.BendValues[i].Position += offset;
                if (targetEnd.HasValue && clone.Position + chordNote.Sustain > targetEnd.Value)
                    chordNote.Sustain = targetEnd.Value - clone.Position;
            }

            clones.Add(clone);
        }

        return clones;
    }

    private static List<FretAnchor> CloneAnchors(ChartLevel level, FractionalPosition sourceStart, FractionalPosition? sourceEnd,
        FractionalPosition offset, FractionalPosition? targetEnd)
    {
        var clones = new List<FretAnchor>();
        foreach (var anchor in InSpan(level.Anchors, a => a.Position, sourceStart, sourceEnd))
        {
            var clone = anchor.Clone();
            clone.Position += offset;
            if (targetEnd.HasValue && clone.Position >= targetEnd.Value) continue;
            clones.Add(clone);
        }

        return clones;
    }

    private static List<HandShape> CloneHandShapes(ChartLevel level, FractionalPosition sourceStart, FractionalPosition? sourceEnd,
        FractionalPosition offset, FractionalPosition? targetEnd)
    {
        var clones = new List<HandShape>();
        foreach (var handShape in InSpan(level.HandShapes, h => h.Position, sourceStart, sourceEnd))
        {
            var clone = handShape.Clone();
            clone.Position += offset;
            clone.EndPosition += offset;
            if (targetEnd.HasValue && clone.Position >= targetEnd.Value) continue;
            if (targetEnd.HasValue && clone.EndPosition > targetEnd.Value)
                clone.EndPosition = targetEnd.Value;
            clones.Add(clone);
        }

        return clones;
    }
}
