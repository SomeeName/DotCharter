namespace DotCharter.Core.Fretboard;

/// <summary>
///     The fretting hand, in one place: how many frets it covers, how wide a grip may get and how far it may reach.
///     The FHP generator, the chart checks, the fixes, the refret and the playability score all read these numbers
///     from here, so they judge a passage by the same hand.
///     <para>
///         Some limits look alike but answer different questions, and each is tuned on its own (the FHP and fingering
///         evals are measured against them). They stay separate members on purpose:
///         <list type="bullet">
///             <item><see cref="HandWidth" />: the frets one hand position covers, one finger per fret (4).</item>
///             <item><see cref="WidestGrip" />: the widest grip that is still playable at all (6 frets apart).</item>
///             <item>
///                 <see cref="WidestFittingGrip" />: the widest grip that still counts as ONE hand shape when a note
///                 is added to it (5 frets apart).
///             </item>
///             <item><see cref="HeldNoteStretch" />: how far a newly fretted note may lie from a held one (4 frets).</item>
///             <item><see cref="Reach" />: how wide one FHP may open at a spot on the neck (4 at the nut, up to 7).</item>
///         </list>
///     </para>
/// </summary>
public static class HandModel
{
    /// <summary>
    ///     The frets one hand position covers without moving: one finger per fret, index to pinky, so an FHP on fret
    ///     5 covers frets 5 to 8. EOF's fret range tolerance is the same flat 4 across the neck, and the anchor
    ///     generator, its smoothing, the FHP tidy-up checks, the finger-run check, the refret and the bass hand walk
    ///     all use this box.
    /// </summary>
    public const int HandWidth = 4;

    /// <summary>
    ///     The most frets a held grip may span from its lowest to its highest fretted fret and still be playable,
    ///     anywhere on the neck (the grip check and the fingering generator). It is the loosest limit here, because it
    ///     only rules out grips no hand can hold; frets get narrower up the neck, so the physical reach check usually
    ///     bites first, and this cap keeps a grip high up the neck from passing just because its frets are small.
    /// </summary>
    public const int WidestGrip = 6;

    /// <summary>
    ///     The most frets a grip may span (lowest to highest fretted string) and still count as one hand position when
    ///     it grows over another note: the let-ring hand shapes of the tab import and the hand-shape resize. Tighter
    ///     than <see cref="WidestGrip" />, because a grip that only fits with a full stretch is usually a new hand
    ///     shape, not the old one held on.
    /// </summary>
    public const int WidestFittingGrip = 5;

    /// <summary>
    ///     While a note is held, how many frets away a newly fretted note may be before the held note has to be let
    ///     go (the held-note grips of a hand shape). Counted as a distance between frets, so frets 3 and 7 still go
    ///     together. It equals <see cref="HandWidth" /> today, but it is a separate choice: a stretch while holding a
    ///     note, not the box an FHP covers.
    /// </summary>
    public const int HeldNoteStretch = 4;

    /// <summary>
    ///     How wide one FHP may open when its lowest fret is <paramref name="baseFret" />, in frets: 4 below fret 7,
    ///     5 from fret 7, 6 from fret 13 and 7 from fret 18, because frets get narrower up the neck (Log Charter's
    ///     rule for extending a window). A run that reaches past this must move the hand to a new FHP rather than
    ///     stretch, and the playability score counts a stretch past it.
    /// </summary>
    public static int Reach(int baseFret) =>
        baseFret >= 18 ? 7 :
        baseFret >= 13 ? 6 :
        baseFret >= 7 ? 5 : HandWidth;
}
