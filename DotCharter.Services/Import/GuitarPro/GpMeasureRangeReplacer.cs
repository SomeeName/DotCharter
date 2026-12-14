using DotCharter.Services.Editing;

namespace DotCharter.Services.Import.GuitarPro;

/// <summary>What a measure-range import changed in the arrangement.</summary>
public readonly record struct GpMeasureRangeStats(int Removed, int Added);

/// <summary>
///     Puts the tab's notes, chords, hand shapes and hand positions into one span of a chart level, in
///     place of the chart's own. The tab has already been laid onto the chart's measures, so both sides
///     count positions on the same beat grid. Everything that starts outside the span stays as it is,
///     with two exceptions at the edges, both so the result still plays: a chart hand shape that runs
///     into the span ends where the span starts, and a tab hand shape that runs out of it ends where it
///     ends. Grips are copied over with their fingering, ghost strings and flags, reusing a chart grip
///     when an identical one is already there.
/// </summary>
internal static class GpMeasureRangeReplacer
{
    public static GpMeasureRangeStats Replace(Arrangement target, ChartLevel level, Arrangement source,
        FractionalPosition start, FractionalPosition end)
    {
        bool Inside(FractionalPosition position) => position.IsWithin(start, end);

        var sourceLevel = ChartLevels.Hardest(source) ?? new ChartLevel();

        // The hand position the chart plays from the end of the span on, read before the span is cleared.
        var anchorAfter = FretAnchorLookup.InEffectAt(level.Anchors, end);

        var removed = RemoveInside(level.Notes, n => Inside(n.Position)) + RemoveInside(level.Chords, c => Inside(c.Position)) +
                      RemoveInside(level.HandShapes, s => Inside(s.Position)) + RemoveInside(level.Anchors, a => Inside(a.Position));
        foreach (var shape in level.HandShapes.Where(s => s.Position < start && s.EndPosition > start))
            shape.EndPosition = start;

        var created = new List<ChordTemplate>();
        var templateIds = new Dictionary<int, int>();
        int TemplateFor(int sourceId)
        {
            if (sourceId < 0) return sourceId;
            if (templateIds.TryGetValue(sourceId, out var id)) return id;
            var template = source.FindChordTemplate(sourceId);
            id = template == null ? -1 : ChordTemplateResolver.ResolveAuthored(target, template, created).Id;
            templateIds[sourceId] = id;
            return id;
        }

        var notes = sourceLevel.Notes.Where(n => Inside(n.Position)).ToList();
        var chords = sourceLevel.Chords.Where(c => Inside(c.Position)).ToList();
        foreach (var chord in chords) chord.TemplateId = TemplateFor(chord.TemplateId);
        var shapes = sourceLevel.HandShapes.Where(s => Inside(s.Position)).ToList();
        foreach (var shape in shapes)
        {
            shape.TemplateId = TemplateFor(shape.TemplateId);
            if (shape.EndPosition > end) shape.EndPosition = end;
        }

        var anchors = sourceLevel.Anchors.Where(a => Inside(a.Position)).ToList();

        // The tab's hand position at the first beat of the span, when the tab set it earlier.
        if (anchors.All(a => a.Position != start) && FretAnchorLookup.InEffectAt(sourceLevel.Anchors, start) is { } carried)
            anchors.Add(new FretAnchor(start, carried.Fret, carried.Width));

        // The chart's own hand position comes back where the span ends, unless it already starts there.
        if (anchorAfter != null && level.Anchors.All(a => a.Position != end) && anchorAfter.Position < end)
        {
            var inEffect = FretAnchorLookup.InEffectAt([.. level.Anchors, .. anchors], end);
            if (inEffect == null || inEffect.Fret != anchorAfter.Fret || inEffect.Width != anchorAfter.Width)
                anchors.Add(new FretAnchor(end, anchorAfter.Fret, anchorAfter.Width));
        }

        foreach (var template in created) target.ChordTemplates.Add(template);
        AddSorted(level.Notes, notes, n => n.Position);
        AddSorted(level.Chords, chords, c => c.Position);
        AddSorted(level.HandShapes, shapes, s => s.Position);
        AddSorted(level.Anchors, anchors, a => a.Position);
        target.MarkEdited();
        return new GpMeasureRangeStats(removed, notes.Count + chords.Count + shapes.Count + anchors.Count);
    }

    private static int RemoveInside<T>(IList<T> items, Func<T, bool> inside)
    {
        var doomed = items.Where(inside).ToList();
        foreach (var item in doomed) items.Remove(item);
        return doomed.Count;
    }

    /// <summary>Adds <paramref name="added" /> and keeps the list in position order (a stable sort, so
    ///     the notes of one chord keep their string order).</summary>
    private static void AddSorted<T>(IList<T> items, IEnumerable<T> added, Func<T, FractionalPosition> position)
    {
        var all = items.Concat(added).OrderBy(position).ToList();
        items.Clear();
        foreach (var item in all) items.Add(item);
    }
}
