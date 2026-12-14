using DotCharter.Services.State;

namespace DotCharter.Services.Editing.Validation;

/// <summary>
///     A pitched slide moves the fretting hand by the slide's distance, so the fret hand position (FHP) in force where
///     it ends should differ from the one where it starts. This reads that for D123 (<c>Rules/SlideHandShiftRule</c>) and
///     plans its fix.
///     <para>
///         A slide counts when it is pitched, has a length, and runs between two fretted frets that differ, on a single
///         note or on any note of a chord. Unpitched slides are I47's (<c>AnchorRule</c>). A slide whose end sits inside
///         a hand shape is left alone: the shape holds one FHP for its whole length (I20), and the generator keeps it too.
///     </para>
///     <para>
///         The fix is the generator's own slide rule (P2 in <c>FretAnchorGenerationService</c>): the FHP at the
///         slide's end is the one at its start moved by the slide's distance, the same width, so the finger that starts
///         the slide ends it. When a later sound falls outside it, the hand comes back, and the slide is played with a
///         higher finger instead (<see cref="Plan" />). The generator runs the same placement as its last slide pass
///         (<c>FretAnchors/SlideLandingPass</c>).
///     </para>
/// </summary>
public static class SlideHandShift
{
    /// <summary>One pitched slide: where it starts and ends, the frets, and the note or chord that plays it.</summary>
    public readonly record struct Slide(FractionalPosition Start, FractionalPosition End, int From, int To, GuitarNote? Note,
        Chord? Chord)
    {
        /// <summary>How far the slide moves the hand, in frets (negative for a slide down).</summary>
        public int Shift => To - From;
    }

    /// <summary>The pitched slide of <paramref name="note" /> that moves the hand, or null.</summary>
    public static Slide? Of(GuitarNote note)
    {
        ArgumentNullException.ThrowIfNull(note);
        return Moves(note.Fret, note.SlideTo, note.UnpitchedSlide, note.Sustain)
            ? new Slide(note.Position, note.EndPosition, note.Fret, note.SlideTo!.Value, note, null)
            : null;
    }

    /// <summary>
    ///     The pitched slide of <paramref name="chord" /> that moves the hand, or null. With several sliding notes the one
    ///     that moves the hand least counts, as the generator reads it.
    /// </summary>
    public static Slide? Of(Chord chord)
    {
        ArgumentNullException.ThrowIfNull(chord);
        Slide? best = null;
        foreach (var cn in chord.ChordNotes)
        {
            if (!Moves(cn.Fret, cn.SlideTo, cn.UnpitchedSlide, cn.Sustain)) continue;
            var slide = new Slide(chord.Position, chord.Position + cn.Sustain, cn.Fret, cn.SlideTo!.Value, null, chord);
            if (best is not { } b || slide.Shift < b.Shift) best = slide;
        }

        return best;
    }

    /// <summary>
    ///     The FHP in force at the start of <paramref name="slide" /> when the one in force at its end has the same fret,
    ///     so the chart says the hand stayed; null when the hand moves, no FHP is in force, or the end sits inside a hand
    ///     shape.
    /// </summary>
    public static FretAnchor? Unshifted(ChartLevel level, Slide slide, Func<FractionalPosition, FretAnchor?> activeAt)
    {
        ArgumentNullException.ThrowIfNull(level);
        ArgumentNullException.ThrowIfNull(activeAt);
        if (activeAt(slide.Start) is not { } start || activeAt(slide.End) is not { } end || end.Fret != start.Fret) return null;
        return AnchorShiftFixes.ShapeAround(level, slide.End) is null ? start : null;
    }

    /// <summary>
    ///     D123: the FHPs <see cref="Plan" /> places, as one undo step, leaving no FHP that repeats its neighbour (D126). Null for any other finding, when the slide is not
    ///     in the level or moves the hand already, or when no placement is clean (off the neck, a later sound fits no
    ///     FHP, a move would sit in a hand shape or on a hammer-on or pull-off, or a phrase would lose its own FHP).
    /// </summary>
    public static IChartAction? Fix(Arrangement arrangement, ChartLevel level, ArrangementIssue issue)
    {
        ArgumentNullException.ThrowIfNull(arrangement);
        ArgumentNullException.ThrowIfNull(level);
        ArgumentNullException.ThrowIfNull(issue);
        if (issue.Type != ArrangementIssueType.PitchedSlideWithoutFhpShift) return null;
        var found = issue switch
        {
            { Note: { } n } when level.Notes.Contains(n) => Of(n),
            { Chord: { } c } when level.Chords.Contains(c) => Of(c),
            _ => null
        };
        if (found is not { } slide || Plan(level, level.Anchors, slide, arrangement.Capo) is not { } placed) return null;

        // A placed FHP may land right next to an identical one (D126): keep one of the two, never a repeat.
        var after = level.Anchors.Where(a => placed.All(p => p.Position != a.Position)).Concat(placed).ToList();
        var phrases = PhraseMarkers.Playable(arrangement).Select(p => p.Position).ToList();
        var repeats = FhpRedundancy.Find(level, after, phrases)
            .Where(f => f.Kind == FhpRedundancy.Kind.Repeat && (placed.Contains(f.Anchor) || placed.Contains(f.Previous)))
            .Select(f => f.Anchor).ToList();
        placed = [.. placed.Where(p => !repeats.Contains(p))];

        var actions = new List<IChartAction>();
        var removed = repeats.Where(level.Anchors.Contains).ToList();
        if (removed.Count > 0) actions.Add(new RemoveAnchorsAction(level.Anchors, removed));
        foreach (var anchor in placed)
        {
            if (ArrangementValidationContext.FindAnchorAt(level, anchor.Position) is { } there)
                actions.Add(new MutateAnchorsAction(level.Anchors, [there], [there.Clone()], [anchor]));
            else
                actions.Add(new AddAnchorsAction(level.Anchors, [anchor]));
        }

        return actions.Count == 0
            ? null
            : AnchorShiftFixes.Guarded(arrangement, level, actions.Count == 1 ? actions[0] : new CompositeAction(actions));
    }

    /// <summary>
    ///     The FHPs that make <paramref name="slide" /> move the hand under <paramref name="anchors" />, each to be put in
    ///     place of any at its position; null when the slide already moves the hand or no placement is clean. The landing
    ///     FHP is the start one moved by the slide's distance. When a later sound before the next FHP falls outside it,
    ///     the hand comes back, and the finished charts slide with another finger instead: an FHP on the slide's start
    ///     moved against the slide, so the hand lands where it started (I43 holds either way). When that does not fit
    ///     the sounds at the start, the start FHP is stated again on the first sound the landing one does not reach.
    /// </summary>
    public static IReadOnlyList<FretAnchor>? Plan(ChartLevel level, IReadOnlyList<FretAnchor> anchors, Slide slide, int capo)
    {
        ArgumentNullException.ThrowIfNull(level);
        ArgumentNullException.ThrowIfNull(anchors);
        if (Unshifted(level, slide, at => FretAnchorLookup.InEffectAt(anchors, at)) is not { } start) return null;

        var landing = Moved(start, slide.End, start.Fret + slide.Shift);
        if (!OnNeck(landing, capo)) return null;
        var next = anchors.Where(a => a.Position > slide.End).MinBy(a => a.Position);
        if (FirstMisfit(level, landing, slide.End, next?.Position) is not { } at) return [landing];

        var under = Moved(start, slide.Start, start.Fret - slide.Shift);
        if (OnNeck(under, capo) && CanShiftAt(level, slide.Start)
            && FirstMisfit(level, under, slide.Start, slide.End) is null)
        {
            return [under, Moved(start, slide.End, start.Fret)];
        }

        if (at == slide.End || !CanShiftAt(level, at) || !AnchorShiftFixes.Fits(level, start, at, next?.Position)) return null;
        return [landing, Moved(start, at, start.Fret)];
    }

    private static FretAnchor Moved(FretAnchor anchor, FractionalPosition at, int fret)
    {
        var moved = anchor.Clone();
        moved.Position = at;
        moved.Fret = fret;
        return moved;
    }

    private static bool OnNeck(FretAnchor anchor, int capo) =>
        anchor.Fret >= FretLimits.MinAnchorFret(capo) && anchor.Fret <= FretLimits.MaxAnchorFretFor(anchor.Width);

    private static bool Moves(int from, int? to, bool unpitched, FractionalPosition sustain) =>
        !unpitched && from > 0 && to is > 0 && to.Value != from && sustain > FractionalPosition.Zero;

    // The first sound in [from, to) with a fretted fret the anchor does not reach (open strings always fit).
    private static FractionalPosition? FirstMisfit(ChartLevel level, FretAnchor anchor, FractionalPosition from, FractionalPosition? to)
    {
        var top = anchor.Fret + Math.Max(4, anchor.Width) - 1;
        bool Out(int fret) => fret > 0 && (fret < anchor.Fret || fret > top);
        bool In(FractionalPosition at) => at >= from && (to is not { } t || at < t);
        var misfits = level.Notes.Where(n => In(n.Position) && Out(n.Fret)).Select(n => n.Position)
            .Concat(level.Chords.Where(c => In(c.Position) && c.ChordNotes.Any(cn => Out(cn.Fret))).Select(c => c.Position));
        return misfits.Any() ? misfits.Min() : null;
    }

    // The hand moves on a picked sound outside any hand shape, as the other FHP checks want it.
    private static bool CanShiftAt(ChartLevel level, FractionalPosition at) =>
        AnchorShiftFixes.ShapeAround(level, at) is null
        && !level.Notes.Any(n => n.Position == at && n.Hopo is HopoType.HammerOn or HopoType.PullOff)
        && !level.Chords.Any(c => c.Position == at && c.ChordNotes.Any(cn => cn.Hopo is HopoType.HammerOn or HopoType.PullOff));
}
