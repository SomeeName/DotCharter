namespace DotCharter.Services.Editing.Tempo;

/// <summary>
///     Tempo map ▸ Anchor every measure and Tempo map ▸ Remove all anchors, and their MCP steps. Both change only the
///     anchor flags (<see cref="BeatMarker.IsAnchor" />): no beat moves and no tempo changes. With every bar line an
///     anchor, a beat drag (<see cref="TempoMapRecalculator" />) re-spaces only the beats of its own measure.
/// </summary>
public static class BeatAnchorEdit
{
    /// <summary>
    ///     The beats of measures <paramref name="fromMeasure" /> to <paramref name="toMeasure" /> (1-based, inclusive, a bar
    ///     line starts a measure) as <c>[First, End)</c>. A bound left out is the first or last measure; with both left out it
    ///     is the whole grid, the beats before the first bar line too. Null when the measures are not on the grid.
    /// </summary>
    public static (int First, int End)? Span(IList<BeatMarker> beats, int? fromMeasure, int? toMeasure)
    {
        if (fromMeasure is null && toMeasure is null) return (0, beats.Count);
        var starts = new List<int>();
        for (var i = 0; i < beats.Count; i++)
        {
            if (beats[i].IsMeasure) starts.Add(i);
        }

        var from = fromMeasure ?? 1;
        var to = toMeasure ?? starts.Count;
        if (from < 1 || to < from || to > starts.Count) return null;
        return (starts[from - 1], to < starts.Count ? starts[to] : beats.Count);
    }

    /// <summary>Makes the first beat of every measure in the span an anchor. Anchors already there stay. Returns how many beats became anchors.</summary>
    public static int AnchorMeasures(IList<BeatMarker> beats, int first, int end)
    {
        var added = 0;
        for (var i = first; i < end; i++)
        {
            if (!beats[i].IsMeasure || beats[i].IsAnchor) continue;
            beats[i].IsAnchor = true;
            added++;
        }

        return added;
    }

    /// <summary>Clears the anchor flag of every beat in the span, mid-measure and fermata anchors too. Returns how many were cleared.</summary>
    public static int ClearAnchors(IList<BeatMarker> beats, int first, int end)
    {
        var cleared = 0;
        for (var i = first; i < end; i++)
        {
            if (!beats[i].IsAnchor) continue;
            beats[i].IsAnchor = false;
            cleared++;
        }

        return cleared;
    }
}
