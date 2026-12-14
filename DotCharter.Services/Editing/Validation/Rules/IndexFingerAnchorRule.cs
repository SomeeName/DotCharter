using DotCharter.Services.Editing.Anchors;
namespace DotCharter.Services.Editing.Validation.Rules;

/// <summary>
///     Editor on Fire's finger/hand-position agreement check, ported per note
///     (<c>EOF_SRC/song.c:12577</c>):
///     <para>
///         <i>"If there is a fret hand position in effect, this string is defined
///         as being fretted with the index finger, but is also defined as using
///         the index finger at a different fret than the FHP"</i> — EOF returns
///         <c>-2</c>, refuses to save cleanly, and shows
///         <i>"This note is specified as using the index finger, but the fret
///         hand position is on a different fret. It's recommended to change the
///         fret hand position to match."</i>
///     </para>
///     <para>
///         <b>The FHP fret IS where the index finger is.</b> That is not a
///         convention, it is the arithmetic Rocksmith itself uses to decide which
///         finger plays a fret: <c>1 + (fret − anchor.fret) − (anchor.width − 4)</c>.
///         So a chord authored with finger 1 on fret 1 under an anchor on fret 12
///         does not merely look wrong — the game derives a different finger than
///         the one the chart says, and the on-screen fingering contradicts the
///         tab. The owner hit exactly this on the first note of their Polkadot
///         Stingray chart: finger-1 barre, anchor at 12.
///     </para>
///     <para>
///         Only the INDEX finger's fret is checked — it is the only one whose
///         position the FHP fixes, and an unfingered string carries no claim to
///         contradict. EOF reads an authored finger 1 alone; a chord fingered
///         with no finger 1 (2-3-4 on fret 5) states the index just as surely, so
///         <c>IndexFingerPosition.Find</c> infers it from the lowest finger
/// and the message says so.
///     </para>
///     <para>
///         <b>A chord with no finger 1 under a hand shape I46 reports is left to
/// I46</b> — the same grip, the same anchor, one mistake. Two
///         findings offered two different fixes for it; the I46 one names both.
///     </para>
/// </summary>
public sealed class IndexFingerAnchorRule : IArrangementRule
{
    public void Validate(ArrangementValidationContext context, ICollection<ArrangementIssue> issues)
    {
        var arr = context.Arrangement;
        var beats = context.Beats;

        foreach (var level in arr.Levels)
        {
            if (level.Anchors.Count == 0) continue;

            foreach (var chord in level.Chords)
            {
                // The negative-id guard is Arrangement.FindChordTemplate's, kept
                // here because the context's index does not carry it.
                var template = chord.TemplateId < 0 ? null : context.ChordTemplateById(chord.TemplateId);
                if (template == null || template.Fingers.Count == 0) continue;

                var anchor = context.ActiveAnchor(level, chord.Position);
                if (anchor == null) continue;

                // Shared with the CORRECTOR (AppConfig.SyncAnchorToChordFingering)
                // so the two cannot drift: a fixer that "corrects" an anchor this
                // rule still flags — or flags one it just wrote — is worse than
                // having neither. Open-string and barre handling live there.
                // Width-aware: a 5-wide anchor on fret 3 shows fret 4 as
                // the index too, so a stretch fingered from there is not flagged.
                if (IndexFingerPosition.Find(template, arr.Capo) is not { } index || index.Allows(anchor)) continue;
                // One mistake, one finding: a grip with no finger 1 under a
                // hand shape I46 reports is that shape's missing barre, and the
                // I46 sentence already names the inferred fret and both fixes.
                if (index.Inferred && UnderReportedShape(context, level, chord, anchor)) continue;

                var stated = index.Inferred
                    ? new IssueTextRef("Validation_IndexFingerStated_Inferred",
                        [index.FromFinger, index.FromFret, IndexFretText.Of(index)])
                    : new IssueTextRef("Validation_IndexFingerStated_Authored", [index.Fret]);
                // A hand shape over the chord that plays its frets the way the
                // anchor wants: the chord was left behind by a shape-only edit,
                // and the text says so (its first fix re-points the chord).
                var shapeFingered = IndexAnchorRepair.ShapeGrip(arr, level, chord, template, anchor) != null;
                var (key, args) = Text(arr, level, template, anchor, stated, shapeFingered);
                issues.Add(ArrangementIssues.Make(
                    ArrangementIssueType.IndexFingerNotOnAnchorFret,
                    key,
                    chord.Position.GetPositionMs(beats),
                    chord: chord,
                    anchor: anchor, args: args));
            }

            foreach (var hs in level.HandShapes) CheckHandShape(context, level, hs, issues);
        }
    }

    /// <summary>
    ///     The hand shape's own grip, checked with the same arithmetic. A grip played as single notes (one
    ///     fretted note and a ghost gem, say) has no chord for the loop above to find, so a finger-1 grip on fret 4
    ///     under an FHP on fret 2 went unreported. Skipped when a chord on the same grip under the shape already
    ///     carries the finding.
    ///     <para>
    ///         <b>Only a grip that STATES its index finger (an authored finger 1) is checked here.</b> A grip with no
    ///         finger 1 is I46's ground, and on the owner's finished charts (190 arrangements) every one of the 80
    ///         findings an inferred index added was a single-note grip like 2-3 on one fret, repeated once per
    ///         shape; none was the issue's case.
    ///     </para>
    /// </summary>
    private static void CheckHandShape(ArrangementValidationContext context, ChartLevel level, HandShape hs,
        ICollection<ArrangementIssue> issues)
    {
        var arr = context.Arrangement;
        var template = context.HandShapeTemplate(hs);
        if (template == null || template.Fingers.Count == 0) return;
        var anchor = context.ActiveAnchor(level, hs.Position);
        if (anchor == null) return;
        if (IndexFingerPosition.Find(template, arr.Capo) is not { Inferred: false } index || index.Allows(anchor)) return;
        if (HasChordOnGrip(level, hs, template.Id)) return;

        var stated = new IssueTextRef("Validation_IndexFingerStated_ShapeAuthored", [index.Fret]);
        var (key, args) = Text(arr, level, template, anchor, stated, false);
        issues.Add(ArrangementIssues.Make(ArrangementIssueType.IndexFingerNotOnAnchorFret, key,
            hs.Position.GetPositionMs(context.Beats), handShape: hs, anchor: anchor, args: args));
    }

    /// <summary>True when a chord on the shape's own grip sits under it: that chord's E04 already names the grip.</summary>
    private static bool HasChordOnGrip(ChartLevel level, HandShape hs, int templateId)
    {
        foreach (var chord in level.Chords)
        {
            if (chord.TemplateId == templateId && hs.Covers(chord.Position)) return true;
        }

        return false;
    }

    /// <summary>
    ///     The finding's sentence. It names the anchor's width when the width
    ///     matters: when widening it on its fret is the fix (the same answer the
    ///     fix offers, <see cref="AnchorWidening" />), or when it is not 4 wide.
    /// </summary>
    private static (string Key, object[] Args) Text(Arrangement arr, ChartLevel level, ChordTemplate template,
        FretAnchor anchor, IssueTextRef stated, bool shapeFingered)
    {
        if (shapeFingered) return ("Validation_IndexFingerNotOnAnchorFret_ShapeFingering", [stated, anchor.Fret]);
        if (AnchorWidening.Width(arr, level, anchor, template) is { } width)
            return ("Validation_IndexFingerNotOnAnchorFret_Widen", [stated, anchor.Fret, anchor.Width, width]);
        return anchor.Width != 4
            ? ("Validation_IndexFingerNotOnAnchorFret_Width", [stated, anchor.Fret, anchor.Width])
            : ("Validation_IndexFingerNotOnAnchorFret", [stated, anchor.Fret]);
    }

    /// <summary>
    ///     True when a hand shape on <paramref name="level" /> covering the chord,
    ///     bound to the chord's own template, is reported by I46 against the same
    ///     anchor (<see cref="HandShapeRule.MissingBarreAnchor" />, the predicate
    ///     the rule itself runs). Asked only for a chord E04 would otherwise
    ///     report, so the scan of the level's shapes stays off the clean path.
    /// </summary>
    private static bool UnderReportedShape(ArrangementValidationContext context, ChartLevel level, Chord chord,
        FretAnchor anchor)
    {
        for (var i = 0; i < level.HandShapes.Count; i++)
        {
            var hs = level.HandShapes[i];
            if (hs.TemplateId != chord.TemplateId || !hs.Covers(chord.Position)) continue;
            if (ReferenceEquals(HandShapeRule.MissingBarreAnchor(context, level, i), anchor)) return true;
        }

        return false;
    }
}
