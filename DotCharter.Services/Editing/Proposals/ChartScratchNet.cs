using DotCharter.Core.Diff;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     The net change of a scratch's steps: the steps with every group that ends where it started left out, so a removal
///     and a re-add of the same thing propose nothing, even with steps elsewhere in between. The steps run one at a time
///     on a copy of the base. Each step that works in places (<see cref="ChartOperationFootprint" />) has its measures
///     hashed just before it runs. After a step, the kept steps that share measures with it, directly or through each
///     other, form a group; when every measure of the group hashes now as it did before the group's first step there,
///     the group changes nothing in the end and is left out. Steps that work in other measures may sit in between and
///     stay. A step that works on the whole project is always kept, and nothing cancels across it. The shorter list is
///     then run on another copy of the base and diffed with the scratch (<see cref="ChartDiffEngine" /> on every
///     arrangement, plus the beat grid and the places' hash); when anything differs, the full list is proposed instead,
///     so leaving steps out never changes the result.
/// </summary>
public static class ChartScratchNet
{
    /// <summary>The steps that take <paramref name="start" /> to the same chart as <paramref name="steps" /> took it to <paramref name="result" />.</summary>
    public static IReadOnlyList<ChartOperationStep> Of(ChartProject start, ChartProject result, IReadOnlyList<ChartOperationStep> steps,
        ChartOperationRegistry operations)
    {
        ArgumentNullException.ThrowIfNull(start);
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(steps);
        ArgumentNullException.ThrowIfNull(operations);
        var union = steps.Select(s => ChartOperationFootprint.Of(start, [s])?.Spans).OfType<IReadOnlyList<ChartOperationSpan>>()
            .SelectMany(s => s).Distinct().ToList();
        if (union.Count == 0 || Shorter(start, steps, operations) is not { } kept || kept.Count == steps.Count) return steps;
        var check = ChartProjectCloner.Clone(start, retainIdentities: true);
        return Run(check, kept, operations) && Same(check, result, union) ? kept : steps;
    }

    // The steps without the groups that end where they started; null when a step does not run alone as it did in its batch.
    private static List<ChartOperationStep>? Shorter(ChartProject start, IReadOnlyList<ChartOperationStep> steps, ChartOperationRegistry operations)
    {
        var work = ChartProjectCloner.Clone(start, retainIdentities: true);
        var dropped = new bool[steps.Count];
        var spans = new Dictionary<Measure, ChartOperationSpan>();
        // The kept steps that a later step may still cancel with, in order; a whole-project step clears it.
        var open = new List<Kept>();
        for (var i = 0; i < steps.Count; i++)
        {
            var measures = ChartOperationFootprint.Of(work, [steps[i]]) is { } footprint ? MeasuresOf(work, footprint.Spans, spans) : null;
            var before = measures is null ? null : Hashes(work, measures, spans);
            if (!Run(work, [steps[i]], operations)) return null;
            if (before is null)
            {
                open.Clear();
                continue;
            }

            open.Add(new Kept(i, before));
            if (Cancelled(work, open, spans) is not { } group) continue;
            foreach (var step in group) dropped[step.Index] = true;
            open.RemoveAll(group.Contains);
        }

        return [.. steps.Where((_, i) => !dropped[i])];
    }

    // The smallest group that ends at the newest open step and leaves its measures as they were before it; null when none.
    // A group starts at an open step and takes in every later open step that shares measures with it, directly or through
    // another one; open steps working elsewhere stay out of it.
    private static List<Kept>? Cancelled(ChartProject work, List<Kept> open, Dictionary<Measure, ChartOperationSpan> spans)
    {
        var group = new List<Kept> { open[^1] };
        var covered = new HashSet<Measure>(open[^1].Before.Keys);
        var outside = new List<Kept>();
        var now = new Dictionary<Measure, string?>();
        for (var j = open.Count - 1; j >= 0; j--)
        {
            if (j < open.Count - 1 && !Join(open[j], group, covered, outside)) continue;
            if (Returns(work, group, spans, now)) return group;
        }

        return null;
    }

    // Takes the step into the group when it shares a measure with it, then every outside step that now does too.
    private static bool Join(Kept step, List<Kept> group, HashSet<Measure> covered, List<Kept> outside)
    {
        if (!covered.Overlaps(step.Before.Keys))
        {
            outside.Add(step);
            return false;
        }

        var joining = new Queue<Kept>([step]);
        while (joining.TryDequeue(out var next))
        {
            group.Add(next);
            covered.UnionWith(next.Before.Keys);
            foreach (var other in outside.Where(o => covered.Overlaps(o.Before.Keys)).ToList())
            {
                outside.Remove(other);
                joining.Enqueue(other);
            }
        }

        return true;
    }

    // True when every measure the group works in hashes now as it did before the group's first step there. Steps outside
    // the group never touch those measures, so that hash is also how they were before the group began.
    private static bool Returns(ChartProject work, List<Kept> group, Dictionary<Measure, ChartOperationSpan> spans, Dictionary<Measure, string?> now)
    {
        var seen = new HashSet<Measure>();
        foreach (var step in group.OrderBy(s => s.Index))
        {
            foreach (var (measure, hash) in step.Before)
            {
                if (!seen.Add(measure)) continue;
                if (!now.TryGetValue(measure, out var current)) now[measure] = current = Hash(work, [spans[measure]]);
                if (!string.Equals(current, hash, StringComparison.Ordinal)) return false;
            }
        }

        return true;
    }

    // The measures the spans cover, each of one arrangement; null when an arrangement they name is gone.
    private static List<Measure>? MeasuresOf(ChartProject project, IReadOnlyList<ChartOperationSpan> footprint, Dictionary<Measure, ChartOperationSpan> spans)
    {
        var measures = new List<Measure>();
        foreach (var span in footprint)
        {
            if (span.Arrangement.Resolve(project) is not { } arrangement) return null;
            var index = project.Arrangements.IndexOf(arrangement);
            foreach (var (from, to) in Lines(project.Beats, span.Start.BeatId, span.End.BeatId))
            {
                var measure = new Measure(index, from, to);
                spans.TryAdd(measure, span with { Start = new FractionalPosition(from), End = new FractionalPosition(to) });
                measures.Add(measure);
            }
        }

        return measures;
    }

    // [from, to) cut at the bar lines; the whole range as one piece when it holds no beat.
    private static IEnumerable<(int From, int To)> Lines(IList<BeatMarker> beats, int from, int to)
    {
        if (to <= from) to = from + 1;
        for (var at = from; at < to;)
        {
            var next = at + 1;
            while (next < to && next < beats.Count && !beats[next].IsMeasure) next++;
            yield return (at, next);
            at = next;
        }
    }

    // Each measure's hash as the project is now; null when one cannot be hashed.
    private static Dictionary<Measure, string>? Hashes(ChartProject project, List<Measure> measures, Dictionary<Measure, ChartOperationSpan> spans)
    {
        var hashes = new Dictionary<Measure, string>();
        foreach (var measure in measures)
        {
            if (hashes.ContainsKey(measure)) continue;
            if (Hash(project, [spans[measure]]) is not { } hash) return null;
            hashes[measure] = hash;
        }

        return hashes;
    }

    // Runs the steps on the project as one call; false when one cannot run. A step that changes nothing is no failure.
    private static bool Run(ChartProject project, IReadOnlyList<ChartOperationStep> steps, ChartOperationRegistry operations)
    {
        if (steps.Count == 0) return true;
        var rejections = new List<ChartProposalRejection>();
        var plan = operations.PlanAll(project, steps, rejections);
        if (rejections.Any(r => r.Code != ChartProposalRejectionCodes.NoChange || r.Step is not null)) return false;
        using (PlanTrial.Enter()) plan?.Action.Execute();
        return true;
    }

    private static bool Same(ChartProject a, ChartProject b, List<ChartOperationSpan> union) =>
        a.Arrangements.Count == b.Arrangements.Count &&
        a.Arrangements.Zip(b.Arrangements).All(p => string.Equals(p.First.Name, p.Second.Name, StringComparison.Ordinal) &&
                                                   ChartDiffEngine.Diff(p.First, p.Second).IsEmpty) &&
        Hash(a, []) == Hash(b, []) && Hash(a, union) is { } hash && hash == Hash(b, union);

    private static string? Hash(ChartProject project, List<ChartOperationSpan> spans) => ChartOperationFootprint.Over(project, spans)?.Content;

    // One measure of one arrangement: the arrangement's index and the measure's beats, [Start, End).
    private readonly record struct Measure(int Arrangement, int Start, int End);

    // An open step: its index in the scratch's steps and the hash of each measure it works in just before it ran.
    private sealed record Kept(int Index, Dictionary<Measure, string> Before);
}
