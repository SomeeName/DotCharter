namespace DotCharter.Services.Editing.Anchors;

/// <summary>
///     The third way to end an E04 disagreement: keep the hand position on
///     its fret and make it WIDER, for a stretch. A grip fingered 3 on fret 6 and
///     4 on fret 7 under a hand position on fret 3 is a stretch from fret 3: a
///     4-wide anchor shows fret 6 as the little finger, a 5-wide one shows it as
///     the ring finger, as the chart says. Moving the anchor to fret 4 instead
///     would leave the notes on fret 3 outside the hand.
///     <para>
///         <b>Widening is offered only when nothing else under the anchor changes.</b>
///         A wider anchor changes the finger the game shows for every fret above
///         its own (<see cref="IndexFingerPosition.Stretch" />). So any other chord
///         or fingered note under the anchor whose fingering the game shows as
///         written at the current width must still show as written at the new one,
///         and the hand's top fret must stay on the neck. Otherwise the move fix
///         stays.
///     </para>
/// </summary>
public static class AnchorWidening
{
    /// <summary>
    ///     The width <paramref name="anchor" /> on <paramref name="level" /> should
    ///     grow to so <paramref name="template" />'s fingering agrees with it, or
    ///     null when widening does not help or would change another sound under it.
    /// </summary>
    public static int? Width(Arrangement arrangement, ChartLevel level, FretAnchor anchor, ChordTemplate template)
    {
        ArgumentNullException.ThrowIfNull(arrangement);
        ArgumentNullException.ThrowIfNull(level);
        ArgumentNullException.ThrowIfNull(anchor);
        ArgumentNullException.ThrowIfNull(template);

        var capo = arrangement.Capo;
        if (IndexFingerPosition.Find(template, capo)?.WidthReaching(anchor) is not { } width) return null;
        if (anchor.Fret + width - 1 > FretLimits.MaxFret) return null;

        var end = SpanEnd(level, anchor);
        foreach (var chord in level.Chords)
        {
            if (chord.TemplateId == template.Id || !Under(chord.Position, anchor, end)) continue;
            if (arrangement.FindChordTemplate(chord.TemplateId) is not { } other) continue;
            var fingers = other.Fingers.Select(f => (Fret: other.Frets.GetValueOrDefault(f.Key, -1), Finger: f.Value));
            if (Breaks(fingers, anchor, width, capo)) return null;
        }

        foreach (var note in level.Notes)
        {
            if (!Under(note.Position, anchor, end)) continue;
            if (Breaks([(note.Fret, note.LeftHandFinger)], anchor, width, capo)) return null;
        }

        return width;
    }

    /// <summary>
    ///     The finger Rocksmith shows for <paramref name="fret" /> under an anchor
    ///     on <paramref name="anchorFret" /> that is <paramref name="width" /> frets
    ///     wide: <c>clamp(1 + (fret − anchor.fret) − (width − 4), 1, 4)</c>.
    /// </summary>
    public static int ShownFinger(int fret, int anchorFret, int width) =>
        Math.Clamp(1 + (fret - anchorFret) - (width - 4), 1, 4);

    // True when these fingers all show as written at the anchor's width and
    // not all of them do at the new width.
    private static bool Breaks(IEnumerable<(int Fret, int Finger)> fingers, FretAnchor anchor, int width, int capo)
    {
        var stated = fingers.Where(f => f.Finger is >= 1 and <= 4 && f.Fret > capo).ToList();
        if (stated.Count == 0) return false;
        return stated.All(f => ShownFinger(f.Fret, anchor.Fret, anchor.Width) == f.Finger)
               && !stated.All(f => ShownFinger(f.Fret, anchor.Fret, width) == f.Finger);
    }

    private static bool Under(FractionalPosition position, FretAnchor anchor, FractionalPosition? end) =>
        position >= anchor.Position && (end is not { } stop || position < stop);

    private static FractionalPosition? SpanEnd(ChartLevel level, FretAnchor anchor)
    {
        FractionalPosition? end = null;
        foreach (var other in level.Anchors)
        {
            if (other.Position > anchor.Position && (end is not { } e || other.Position < e)) end = other.Position;
        }

        return end;
    }
}
