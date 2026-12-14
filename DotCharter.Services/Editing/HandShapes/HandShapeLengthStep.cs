namespace DotCharter.Services.Editing.HandShapes;

/// <summary>
///     Where one wheel step (<c>verb:handshape-length</c>) puts a hand shape's end.
///     <para>
///         After every edit <c>ChartSpacingEnforcer</c> pulls a shape's end back to the minimum note
///         distance before the first note at or after that end. A lengthen step that lands on the
///         next note's onset, or inside its gap, would be pulled back to where it started (or
///         earlier), and every further step the same: the shape could never grow over that note. So
///         such a step keeps going, one more step at a time, until the end the spacing pass leaves is
///         past that note. The shape then covers it, and the pass trims against the note after it.
///     </para>
///     <para>
///         The spacing rule itself is not touched: a step that still grows the shape after the trim
///         stops where it lands, so the gap before a note the shape does not cover stays. Shortening
///         is a plain step.
///     </para>
/// </summary>
public static class HandShapeLengthStep
{
    // A run of notes closer together than one step and the gap could otherwise keep the walk going
    // for a long time; past this many extra steps it gives up and takes the plain step.
    private const int MaxExtraSteps = 4096;

    /// <summary>
    ///     The new end of a shape from <paramref name="start" /> to <paramref name="end" /> after one
    ///     <paramref name="step" />. <paramref name="sortedOnsets" /> are the note and chord positions
    ///     in order; <paramref name="minDistance" /> is the gap the spacing pass leaves, measured at the
    ///     shape's start (<c>ChartSpacingEnforcer.GetMinDistance</c>).
    /// </summary>
    public static FractionalPosition NextEnd(FractionalPosition start, FractionalPosition end, FractionalPosition step,
        IReadOnlyList<FractionalPosition> sortedOnsets, FractionalPosition minDistance)
    {
        var plain = FractionalPosition.Max(start, end + step);
        if (step <= FractionalPosition.Zero || TrimmedEnd(plain, sortedOnsets, minDistance) > end) return plain;

        // The trim only moves an end that sits on or just before a note, so there is one here.
        var trapped = sortedOnsets[FirstAtOrAfter(sortedOnsets, plain)];
        var next = plain;
        for (var i = 0; i < MaxExtraSteps; i++)
        {
            next += step;
            if (TrimmedEnd(next, sortedOnsets, minDistance) > trapped) return next;
        }

        return plain;
    }

    /// <summary>The end the spacing pass leaves: a gap before the first onset at or after it.</summary>
    private static FractionalPosition TrimmedEnd(FractionalPosition end, IReadOnlyList<FractionalPosition> sortedOnsets,
        FractionalPosition minDistance)
    {
        var at = FirstAtOrAfter(sortedOnsets, end);
        return at == sortedOnsets.Count ? end : FractionalPosition.Min(end, sortedOnsets[at] - minDistance);
    }

    private static int FirstAtOrAfter(IReadOnlyList<FractionalPosition> sortedOnsets, FractionalPosition position)
    {
        int lo = 0, hi = sortedOnsets.Count;
        while (lo < hi)
        {
            var mid = (lo + hi) >> 1;
            if (sortedOnsets[mid] < position) lo = mid + 1;
            else hi = mid;
        }

        return lo;
    }
}
