using DotCharter.Services.State;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     What an applied chart-steps proposal changed, kept so it can be taken back later: the places its steps
///     worked on (its footprint), a copy of each arrangement it touched as it was just before Apply, and the content of
///     those places just after Apply. Only a proposal with a footprint keeps one.
/// </summary>
public sealed record ChartAppliedChange(
    IReadOnlyList<ChartOperationSpan> Spans,
    IReadOnlyDictionary<ChartArrangementTarget, Arrangement> Before,
    string AfterContent);

/// <summary>A held proposal that takes back what the applied proposal <see cref="Of" /> changed.</summary>
public sealed record HeldRevert(string Of, ChartAppliedChange Change);

/// <summary>
///     Revert by proposal id: puts back exactly what an applied proposal changed, in the places it worked on, and
///     nothing else, so an edit the charter made somewhere else since stays. It is refused when anything in those places
///     changed after the proposal went in (the footprint check run on the content after Apply).
/// </summary>
public static class ChartProposalRevert
{
    /// <summary>Copies of the arrangements <paramref name="spans" /> name, as they are now; null when one is gone.</summary>
    public static IReadOnlyDictionary<ChartArrangementTarget, Arrangement>? Capture(ChartProject project, IReadOnlyList<ChartOperationSpan> spans)
    {
        ArgumentNullException.ThrowIfNull(project);
        var copies = new Dictionary<ChartArrangementTarget, Arrangement>();
        foreach (var target in spans.Select(s => s.Arrangement).Distinct())
        {
            if (target.Resolve(project) is not { } arrangement) return null;
            copies[target] = ChartProjectCloner.CloneArrangement(arrangement, retainIdentities: true);
        }

        return copies;
    }

    /// <summary>True while nothing in the applied proposal's places changed since it went in.</summary>
    public static bool StillAsApplied(ChartProject project, ChartAppliedChange change) =>
        new ChartOperationFootprint(change.Spans, change.AfterContent).StillMatches(project);

    /// <summary>
    ///     The edit that puts the places back as they were before the proposal; null when they changed since it went in, an
    ///     arrangement or level is gone, a chord template the old content uses is gone, or there is nothing to put back.
    ///     <paramref name="changes" /> counts the items taken out and put back.
    /// </summary>
    public static IChartAction? Build(ChartProject project, ChartAppliedChange change, out int changes)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(change);
        changes = 0;
        if (!StillAsApplied(project, change)) return null;
        var parts = new List<IChartAction>();
        foreach (var (target, before) in change.Before)
        {
            if (target.Resolve(project) is not { } live || live.Levels.Count != before.Levels.Count) return null;
            var spans = change.Spans.Where(s => s.Arrangement == target).ToList();
            bool Inside(FractionalPosition at) => spans.Any(s => at >= s.Start && at < s.End);
            bool Overlaps(FractionalPosition from, FractionalPosition to) => spans.Any(s => from < s.End && to >= s.Start);
            for (var i = 0; i < live.Levels.Count; i++)
            {
                var (now, old) = (live.Levels[i], before.Levels[i]);
                Add(parts, now.Notes, old.Notes, n => Overlaps(n.Position, n.EndPosition), n => n.Position);
                Add(parts, now.Chords, old.Chords, c => Overlaps(c.Position, c.EndPosition), c => c.Position);
                Add(parts, now.Anchors, old.Anchors, a => Inside(a.Position), a => a.Position);
                Add(parts, now.HandShapes, old.HandShapes, h => Overlaps(h.Position, h.EndPosition), h => h.Position);
                Add(parts, now.FretHandMutes, old.FretHandMutes, m => Inside(m.Position), m => m.Position);
                var templates = old.Chords.Where(c => Overlaps(c.Position, c.EndPosition)).Select(c => c.TemplateId)
                    .Concat(old.HandShapes.Where(h => Overlaps(h.Position, h.EndPosition)).Select(h => h.TemplateId));
                if (templates.Any(id => id >= 0 && live.ChordTemplates.All(t => t.Id != id))) return null;
            }

            Add(parts, live.EventPoints, before.EventPoints, e => Inside(e.Position), e => e.Position);
            Add(parts, live.ToneChanges, before.ToneChanges, t => Inside(t.Position), t => t.Position);
            Add(parts, live.PhraseIterations, before.PhraseIterations, p => Inside(p.Position), p => p.Position);
        }

        changes = parts.Cast<ISpanSplice>().Sum(p => p.Count);
        return changes == 0 ? null : new CompositeAction(parts) { LabelKey = ChartSoundProposalApplier.HistoryLabelKey };
    }

    // One list: what is in the places now goes, what was there before comes back. Nothing when both are the same items.
    private static void Add<T>(List<IChartAction> parts, IList<T> live, IEnumerable<T> before, Func<T, bool> covered,
        Func<T, FractionalPosition> at) where T : class
    {
        var now = live.Where(covered).ToList();
        var back = before.Where(covered).ToList();
        if (now.Count == 0 && back.Count == 0) return;
        parts.Add(new SpanSplice<T>(live, now, back, at));
    }

    private interface ISpanSplice
    {
        int Count { get; }
    }

    // Takes the given items out of the list and puts the old ones in at their places in time order; undo does the reverse.
    // The old items are the copies taken before Apply, so one revert hands the same objects back on every redo.
    // Like an arrangement snapshot it puts back content from a copy, so it is never copied to linked places: what it
    // makes differ is unlinked.
    private sealed class SpanSplice<T>(IList<T> list, IReadOnlyList<T> remove, IReadOnlyList<T> restore, Func<T, FractionalPosition> at)
        : IChartAction, ISpanSplice, ILinkPolicyAction where T : class
    {
        private readonly List<(int Index, T Item)> _removed = [];

        public int Count => remove.Count + restore.Count;

        public LinkPolicy LinkPolicy => LinkPolicy.UnlinkOnDivergence;

        public void Execute()
        {
            _removed.Clear();
            for (var i = list.Count - 1; i >= 0; i--)
            {
                if (!remove.Any(r => ReferenceEquals(r, list[i]))) continue;
                _removed.Add((i, list[i]));
                list.RemoveAt(i);
            }

            foreach (var item in restore) list.Insert(IndexFor(at(item)), item);
        }

        public void Undo()
        {
            foreach (var item in restore)
            {
                for (var i = list.Count - 1; i >= 0; i--)
                {
                    if (ReferenceEquals(list[i], item)) list.RemoveAt(i);
                }
            }

            for (var i = _removed.Count - 1; i >= 0; i--) list.Insert(Math.Min(_removed[i].Index, list.Count), _removed[i].Item);
        }

        private int IndexFor(FractionalPosition position)
        {
            var index = 0;
            while (index < list.Count && at(list[index]) <= position) index++;
            return index;
        }
    }
}
