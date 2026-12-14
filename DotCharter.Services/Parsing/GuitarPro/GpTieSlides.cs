namespace DotCharter.Services.Parsing.GuitarPro;

/// <summary>Decides how a slide on either half of a Guitar Pro tie affects merging the two halves.</summary>
internal static class GpTieSlides
{
    /// <summary>
    ///     Whether a tie between two sounds may be folded into ONE sound given
    ///     their slides. A tie says "this is the same struck note held longer",
    ///     so the pair collapses unless a slide makes the two halves genuinely
    ///     different gestures:
    ///     <list type="bullet">
    ///     <item>Neither slides: the ordinary tie.</item>
    ///     <item>A dead-note slide direction on either half and nothing on the other;
    ///     the marker stays on the merged sound until its fret is resolved.</item>
    ///     <item>IDENTICAL slide state on both halves. Guitar Pro copies a
    ///     slide-out onto BOTH sides of a tie, which is what a whole-note chord
    ///     tied across a barline and slid off looks like; split, it would show
    ///     two chords, two hand shapes and a visible break at the barline.</item>
    ///     <item>The first half has no slide and the tail carries a PITCHED slide:
    ///     a slide tied across a bar line, kept as one sliding sound
    ///     rather than a plain strike plus a sliding strike at the tie.</item>
    ///     </list>
    ///     Anything else keeps two linked sounds. That covers a PITCHED slide on
    ///     the first half, which travels to a landing the second half IS, and an
    ///     UNPITCHED slide-out on the tail only: Guitar Pro holds the note
    ///     and slides off at the very end, while one merged sound would slide
    ///     across the whole sustain from the first attack.
    /// </summary>
    public static bool Compatible(IGuitarSound current, IGuitarSound next)
    {
        var currentSlides = current.SlideTo.HasValue || current.UnpitchedSlide;
        var nextSlides = next.SlideTo.HasValue || next.UnpitchedSlide;

        if (!currentSlides && !nextSlides) return true;
        if (current.SlideTo == next.SlideTo && current.UnpitchedSlide == next.UnpitchedSlide) return true;
        if (GpDeadNoteSlide.IsPending(current) && !nextSlides) return true;
        if (currentSlides) return false;
        return GpDeadNoteSlide.IsPending(next) || !next.UnpitchedSlide;
    }

    /// <summary>Moves a tie tail's pitched slide (or dead-note marker) onto the
    /// merged sound. Only fires for the tail-only cases of <see cref="Compatible" />;
    /// when both halves already carry the same slide the merged sound keeps its own.</summary>
    public static void AdoptTailSlide(IGuitarSound current, IGuitarSound next)
    {
        if (current.SlideTo.HasValue || current.UnpitchedSlide) return;
        current.SlideTo = next.SlideTo;
        current.UnpitchedSlide = next.UnpitchedSlide;
    }
}
