using DotCharter.Services.State;

namespace DotCharter.Services.Editing.Validation;

/// <summary>
///     The Issues-tab fixes that move a fret hand position (FHP anchor) to where a charter would put it. Each one
///     moves the hand only where the sounds it then covers fit under it, and never across a phrase start, so it does not
///     trade one finding for another:
///     <list type="bullet">
///         <item>D53 (a shift on a hammer-on) and I42 (a shift into a pull-off): the anchor moves back to the picked note
///         the legato run starts from, where the hand really moves.</item>
///         <item>I20 (an anchor inside a hand shape), and a D51 whose next note sits inside a hand shape: the anchor
///         moves onto the start of the hand shape, where the hand forms the grip; when the shape already starts on another
///         anchor, it moves out to the first sound after the shape, or goes when it only repeats the anchor in force.</item>
///         <item>I43 (the sliding finger changes): the anchor at the end of the slide is set so the same finger lands.</item>
///         <item>E06 (a phrase with no anchor of its own): the hand position in force is stated again at the phrase start
///         (<see cref="PhraseStartAnchors.Needed" />, the auto-fix's reading).</item>
///     </list>
///     Every fix is planned on the live level it is given and returns null when it is not clean.
/// </summary>
public static class AnchorShiftFixes
{
    /// <summary>D53 or I42: the shift moved back onto the picked note of its legato run, or null.</summary>
    public static IChartAction? MoveShiftToPickedNote(Arrangement arrangement, ChartLevel level, ArrangementIssue issue)
    {
        ArgumentNullException.ThrowIfNull(arrangement);
        ArgumentNullException.ThrowIfNull(level);
        ArgumentNullException.ThrowIfNull(issue);
        FretAnchor? anchor;
        FractionalPosition at;
        if (issue is { Type: ArrangementIssueType.AnchorOnHammerOnTarget, Anchor: { } onHammerOn })
        {
            anchor = onHammerOn;
            at = onHammerOn.Position;
        }
        else if (issue.Type == ArrangementIssueType.PositionShiftIntoPullOff && (issue.Note?.Position ?? issue.Chord?.Position) is { } p)
        {
            at = p;
            anchor = ArrangementValidationContext.FindAnchorAt(level, at);
        }
        else
        {
            return null;
        }

        if (anchor is null || !level.Anchors.Contains(anchor)) return null;
        return PickedNote(level, at) is { } picked ? MoveBack(arrangement, level, anchor, picked) : null;
    }

    /// <summary>
    ///     I20, or a D51 whose next sound sits inside a hand shape: the anchor onto the start of that shape, out past its
    ///     end, or removed when it repeats the anchor in force there. Null for any other finding or when no move is clean.
    /// </summary>
    public static IChartAction? OutOfHandShape(Arrangement arrangement, ChartLevel level, ArrangementIssue issue)
    {
        ArgumentNullException.ThrowIfNull(arrangement);
        ArgumentNullException.ThrowIfNull(level);
        ArgumentNullException.ThrowIfNull(issue);
        if (issue.Anchor is not { } anchor || !level.Anchors.Contains(anchor)) return null;
        var shape = issue.Type switch
        {
            ArrangementIssueType.AnchorInsideHandShape => issue.HandShape ?? ShapeAround(level, anchor.Position),
            ArrangementIssueType.AnchorBetweenNotes => ShapeOverNextSound(level, anchor.Position),
            _ => null
        };
        if (shape is null || !level.HandShapes.Contains(shape)) return null;

        var inForce = ArrangementValidationContext.FindActiveAnchor(level, shape.Position);
        if (inForce is not null && inForce != anchor && inForce.Fret == anchor.Fret && inForce.Width == anchor.Width
            && Between(level, inForce.Position, anchor.Position).Count == 0)
        {
            return Guarded(arrangement, level, new RemoveAnchorsAction(level.Anchors, [anchor]));
        }

        if (shape.Position > anchor.Position)
            return Fits(level, anchor, anchor.Position, shape.Position) ? Move(arrangement, level, anchor, shape.Position) : null;
        if (ArrangementValidationContext.FindAnchorAt(level, shape.Position) is null)
            return Fits(level, anchor, shape.Position, anchor.Position) ? MoveBack(arrangement, level, anchor, shape.Position) : null;
        return PastShape(arrangement, level, anchor, shape);
    }

    /// <summary>
    ///     I43: the smallest anchor change that puts the slide on one finger, or null. In order: the anchor the slide lands
    ///     on set to the fret that keeps the sliding finger; the anchor in force at the slide's start removed, so the one
    ///     before it keeps the finger; that start anchor set to the fret the landing finger needs. Each is taken only when
    ///     every sound it governs still fits (no new L05) and no phrase loses its anchor (E06).
    /// </summary>
    public static IChartAction? ReanchorSlide(Arrangement arrangement, ChartLevel level, ArrangementIssue issue)
    {
        ArgumentNullException.ThrowIfNull(arrangement);
        ArgumentNullException.ThrowIfNull(level);
        ArgumentNullException.ThrowIfNull(issue);
        if (issue is not { Type: ArrangementIssueType.FingerChangeDuringSlide, Note: { SlideTo: { } slideEnd } note }
            || !level.Notes.Contains(note))
        {
            return null;
        }

        var start = ArrangementValidationContext.FindActiveAnchor(level, note.Position);
        var end = ArrangementValidationContext.FindAnchorAt(level, note.EndPosition);
        if (start is null || end is null || start == end) return null;

        var finger = Finger(note.Fret, start);
        var fret = slideEnd + 1 - finger - (end.Width - 4);
        if (fret != end.Fret && fret >= FretLimits.MinAnchorFret(arrangement.Capo) && fret <= FretLimits.MaxAnchorFret)
        {
            var changed = end.Clone();
            changed.Fret = fret;
            var after = ArrangementValidationContext.FindAnchorAt(level, end.Position) is { } self ? Next(level, self) : null;
            if (Fits(level, changed, end.Position, after?.Position)
                && Guarded(arrangement, level, new MutateAnchorsAction(level.Anchors, [end], [end.Clone()], [changed])) is { } moveEnd)
            {
                return moveEnd;
            }
        }

        var endFinger = Finger(slideEnd, end);
        var next = Next(level, start);
        if (ArrangementValidationContext.FindPreviousAnchor(level, start.Position) is { } before
            && Finger(note.Fret, before) == endFinger && Fits(level, before, before.Position, next?.Position)
            && Guarded(arrangement, level, new RemoveAnchorsAction(level.Anchors, [start])) is { } remove)
        {
            return remove;
        }

        var startFret = note.Fret + 1 - endFinger - (start.Width - 4);
        if (startFret == start.Fret || startFret < FretLimits.MinAnchorFret(arrangement.Capo)
            || startFret > FretLimits.MaxAnchorFret)
        {
            return null;
        }

        var moved = start.Clone();
        moved.Fret = startFret;
        return Fits(level, moved, start.Position, next?.Position)
            ? Guarded(arrangement, level, new MutateAnchorsAction(level.Anchors, [start], [start.Clone()], [moved]))
            : null;
    }

    /// <summary>E06: the hand position in force stated again at the phrase start the finding names, or null.</summary>
    public static IChartAction? RestateAtPhraseStart(Arrangement arrangement, ChartLevel level, ArrangementIssue issue,
        IList<BeatMarker> beats)
    {
        ArgumentNullException.ThrowIfNull(arrangement);
        ArgumentNullException.ThrowIfNull(level);
        ArgumentNullException.ThrowIfNull(issue);
        ArgumentNullException.ThrowIfNull(beats);
        if (issue is not { Type: ArrangementIssueType.AnchorMissingAtPhraseStart, TimeMs: { } ms }) return null;
        var phrases = PhraseMarkers.Playable(arrangement);
        var index = phrases.FindIndex(p => ValidationTimeMatch.Coincide(p.Position.GetPositionMs(beats), ms));
        if (index < 0) return null;
        if (PhraseStartAnchors.Needed(arrangement, level, phrases, index, new FretAnchorGenerationService()) is not { } needed)
            return null;

        // On a phrase start inside a hand shape the anchor would be I21; the first sound is the next spot that counts.
        if (ShapeAround(level, needed.Position) is not null)
        {
            FractionalPosition? end = index + 1 < phrases.Count ? phrases[index + 1].Position : null;
            if (PhraseStartAnchors.FirstSound(level, needed.Position, end) is not { } first || ShapeAround(level, first) is not null)
                return null;
            needed.Position = first;
        }

        return new AddAnchorsAction(level.Anchors, [needed]);
    }

    // The first sound of the legato run that ends on the sound at `at`: back along each legato note's string, through
    // every hammer-on and pull-off, to the note that was picked. The latest such note when several strings are legato.
    private static FractionalPosition? PickedNote(ChartLevel level, FractionalPosition at)
    {
        var strings = level.Notes.Where(n => n.Position == at && n.Hopo is HopoType.HammerOn or HopoType.PullOff)
            .Select(n => n.StringIndex)
            .Concat(level.Chords.Where(c => c.Position == at)
                .SelectMany(c => c.ChordNotes.Where(cn => cn.Hopo is HopoType.HammerOn or HopoType.PullOff).Select(cn => cn.StringIndex)))
            .Distinct().ToList();
        if (strings.Count == 0) return null;

        FractionalPosition? picked = null;
        foreach (var s in strings)
        {
            var from = at;
            while (Before(level, s, from) is var (position, legato))
            {
                from = position;
                if (!legato) break;
            }

            if (from == at) return null;
            if (picked is null || from > picked.Value) picked = from;
        }

        return picked;
    }

    // The latest sound on string `s` before `at`: its position and whether it is itself a hammer-on or pull-off.
    private static (FractionalPosition Position, bool Legato)? Before(ChartLevel level, int s, FractionalPosition at)
    {
        (FractionalPosition Position, bool Legato)? best = null;
        foreach (var n in level.Notes)
        {
            if (n.StringIndex == s && n.Position < at && (best is null || n.Position > best.Value.Position))
                best = (n.Position, n.Hopo is HopoType.HammerOn or HopoType.PullOff);
        }

        foreach (var c in level.Chords)
        {
            if (c.Position >= at || (best is not null && c.Position <= best.Value.Position)) continue;
            if (c.ChordNotes.FirstOrDefault(cn => cn.StringIndex == s) is { } cn)
                best = (c.Position, cn.Hopo is HopoType.HammerOn or HopoType.PullOff);
        }

        return best;
    }

    // Moving `anchor` earlier to `to`: the anchor before it must start before `to`, and the sounds from `to` up to the
    // anchor's old place must fit under it.
    private static IChartAction? MoveBack(Arrangement arrangement, ChartLevel level, FretAnchor anchor, FractionalPosition to)
    {
        var previous = ArrangementValidationContext.FindPreviousAnchor(level, anchor.Position);
        if (previous is not null && previous.Position >= to) return null;
        if (ShapeAround(level, to) is not null || !Fits(level, anchor, to, anchor.Position)) return null;
        return Move(arrangement, level, anchor, to);
    }

    // Out past the end of `shape`: the sounds left inside it must fit the anchor the shape starts on.
    private static IChartAction? PastShape(Arrangement arrangement, ChartLevel level, FretAnchor anchor, HandShape shape)
    {
        var atStart = ArrangementValidationContext.FindAnchorAt(level, shape.Position)!;
        if (!Fits(level, atStart, anchor.Position, shape.EndPosition)) return null;
        FractionalPosition? next = null;
        foreach (var (start, _) in Sounds(level))
        {
            if (start >= shape.EndPosition && (next is null || start < next.Value)) next = start;
        }

        if (next is not { } target || level.Anchors.Any(a => a != anchor && a.Position > anchor.Position && a.Position <= target))
            return Guarded(arrangement, level, new RemoveAnchorsAction(level.Anchors, [anchor]));
        if (ShapeAround(level, target) is not null || level.Notes.Any(n => n.Position == target && n.Hopo is HopoType.HammerOn or HopoType.PullOff))
            return null;
        // From the target on the anchor governs what it governed before; only the sounds left in the shape change hands.
        return Move(arrangement, level, anchor, target);
    }

    private static IChartAction? Move(Arrangement arrangement, ChartLevel level, FretAnchor anchor, FractionalPosition to)
    {
        var moved = anchor.Clone();
        moved.Position = to;
        return Guarded(arrangement, level, new MutateAnchorsAction(level.Anchors, [anchor], [anchor.Clone()], [moved]));
    }

    // A fix that leaves a phrase of this level without its own anchor (E06) is no fix: tried, checked, undone.
    internal static IChartAction? Guarded(Arrangement arrangement, ChartLevel level, IChartAction action)
    {
        var before = UncoveredPhrases(arrangement, level);
        action.Execute();
        try
        {
            return UncoveredPhrases(arrangement, level) > before ? null : action;
        }
        finally
        {
            action.Undo();
        }
    }

    private static int UncoveredPhrases(Arrangement arrangement, ChartLevel level)
    {
        var phrases = PhraseMarkers.Playable(arrangement);
        var count = 0;
        for (var i = 0; i < phrases.Count; i++)
        {
            FractionalPosition? end = i + 1 < phrases.Count ? phrases[i + 1].Position : null;
            if (PhraseStartAnchors.FirstSound(level, phrases[i].Position, end) is { } first
                && !PhraseStartAnchors.IsCovered(level, phrases[i].Position, first))
            {
                count++;
            }
        }

        return count;
    }

    // Every fretted sound starting in [from, to) sits under `anchor` (open strings always do); a null `to` runs on.
    internal static bool Fits(ChartLevel level, FretAnchor anchor, FractionalPosition from, FractionalPosition? to)
    {
        var top = anchor.Fret + Math.Max(4, anchor.Width) - 1;
        bool In(FractionalPosition p) => p >= from && (to is not { } t || p < t);
        bool Under(int fret) => fret <= 0 || (fret >= anchor.Fret && fret <= top);
        return level.Notes.Where(n => In(n.Position)).All(n => Under(n.Fret))
               && level.Chords.Where(c => In(c.Position)).All(c => c.ChordNotes.All(cn => Under(cn.Fret)));
    }

    private static List<FretAnchor> Between(ChartLevel level, FractionalPosition from, FractionalPosition to) =>
        [.. level.Anchors.Where(a => a.Position > from && a.Position < to)];

    private static FretAnchor? Next(ChartLevel level, FretAnchor anchor) =>
        level.Anchors.Where(a => a.Position > anchor.Position).MinBy(a => a.Position);

    internal static HandShape? ShapeAround(ChartLevel level, FractionalPosition at) =>
        level.HandShapes.FirstOrDefault(h => h.Position < at && h.EndPosition > at);

    // The hand shape over the first sound after `at`, when that shape starts after `at` or around it.
    private static HandShape? ShapeOverNextSound(ChartLevel level, FractionalPosition at)
    {
        FractionalPosition? next = null;
        foreach (var (start, _) in Sounds(level))
        {
            if (start > at && (next is null || start < next.Value)) next = start;
        }

        return next is { } n ? level.HandShapes.FirstOrDefault(h => h.Position < n && h.EndPosition > n) : null;
    }

    private static int Finger(int fret, FretAnchor anchor) => Math.Clamp(1 + (fret - anchor.Fret) - (anchor.Width - 4), 1, 4);

    private static IEnumerable<(FractionalPosition Start, FractionalPosition End)> Sounds(ChartLevel level)
    {
        foreach (var n in level.Notes) yield return (n.Position, n.EndPosition);
        foreach (var c in level.Chords) yield return (c.Position, c.EndPosition);
    }
}
