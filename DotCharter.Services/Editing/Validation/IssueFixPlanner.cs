using DotCharter.Services.Editing.Anchors;
using DotCharter.Services.Editing.ChordShapes;
using DotCharter.Services.Editing.HandShapes;
using DotCharter.Services.Editing.Tones;
using DotCharter.Services.Editing.Validation.Rules;
using DotCharter.Services.State;

namespace DotCharter.Services.Editing.Validation;

/// <summary>
///     The repairs the Issues tab offers for one finding, planned without the screen: the inspector's fix menu
///     (<c>IssueFixViewModel</c>), the Findings page's Fix all and the MCP <c>fix-finding</c> step all ask here, so each
///     makes the same edit. Every repair is computed on the live arrangement and level it is given, never kept.
///     <list type="bullet">
///         <item>E04 / I46, an index finger off the hand position: <see cref="IndexAnchorRepair" /> (re-finger the grip,
///         or widen or move the anchor; the other one is the alternative).</item>
///         <item>I30, a tone change on a note: <see cref="ToneChangeNudge" />, one 32nd note earlier.</item>
///         <item>D17/D18 across a boundary, D50-D52 and D120 an FHP off its sound, harmonic vibrato, a HOPO into the same note,
///         D15/D90/D91 spacing (the hand-shape gap among them): the trims.</item>
///         <item>D40 a sound just off the grid: <see cref="BeatGridSnap" />.</item>
///         <item>D110 spots the import guessed: <see cref="AudioCheckMarks" />, offered by the menu only (never by
///         <see cref="Default" />).</item>
///         <item>A lyric style finding: <see cref="LyricStyleFix" />.</item>
///         <item>D12 no closing fog change: <see cref="ShowlightFixes.ClosingFog" />, a fog in another colour at the audio end.</item>
///         <item>D01 a tone change to a tone the arrangement does not use: <see cref="DeclareTone" />, the tone ticked for
///         the arrangement (export picks its slot).</item>
///         <item>D113 unnamed copies that break a repeat: <see cref="MergeCopies" />, each such chord moved onto the
///         template of the chord before it.</item>
///         <item>D53, I42, I20, I43, E06 and a D51 whose next note sits inside a hand shape: the anchor moves
///         (<see cref="AnchorShiftFixes" />); D123, a pitched slide with no FHP shift: <see cref="SlideHandShift" />; D124,
///         a finger run under a hand that sits too low: <see cref="FingerRuns" />; D125 to D127, an FHP change that does
///         nothing: <see cref="FhpRedundancy" />; L15 two identical chords at one spot: <see cref="DuplicateChordFix" />; I49 a slide-in mark left on a note:
///         <see cref="SlideInConversion" />; I47, D25, L17, D20, D128, I21, I33, L06, D11, I26, D84 and D119:
///         <see cref="MechanicalFixes" />. The
///         Issues tab names these with <see cref="PlacementText" />.</item>
///     </list>
/// </summary>
public static class IssueFixPlanner
{
    /// <summary>The anchor repair or the tone-change move for <paramref name="issue" />, or neither.</summary>
    public static (IndexAnchorRepair? Repair, ToneChangeNudge? Nudge) Find(ArrangementIssue? issue, Arrangement? arrangement,
        ChartLevel? level, IList<BeatMarker>? beats)
    {
        if (issue is { Type: ArrangementIssueType.IndexFingerNotOnAnchorFret or ArrangementIssueType.FingeringAnchorMismatch, Anchor: { } anchor }
            && arrangement != null && level != null)
        {
            return (IndexAnchorRepair.For(arrangement, level, issue.Chord, issue.HandShape, anchor), null);
        }

        if (issue is { Type: ArrangementIssueType.ToneChangeOnNote, TimeMs: { } timeMs } && arrangement != null && beats != null)
            return (null, ToneChangeNudge.For(arrangement, beats, timeMs));
        return (null, null);
    }

    /// <summary>The trim on offer: a boundary, an FHP onto its sound, vibrato or HOPO cleared, or the spacing gap.</summary>
    public static IChartAction? Trim(ArrangementIssue? issue, Arrangement? arrangement, ChartLevel? level, IList<BeatMarker>? beats) =>
        issue != null && arrangement != null && level != null
            ? BoundaryCrossing.Trim(arrangement, level, issue) ?? FhpPlacement.MoveToNextSound(level, issue)
                ?? HarmonicVibratoFix.For(issue, level) ?? HopoSameFretFix.For(issue, level)
                ?? (beats == null ? null : ChartSpacingFix.For(level, issue, beats))
            : null;

    /// <summary>"Checked" for the first spot the import guessed (D110), or null for any other finding.</summary>
    public static IChartAction? AudioCheck(ArrangementIssue? issue, Arrangement? arrangement) =>
        issue?.Type == ArrangementIssueType.NeedsAudioCheck && arrangement != null ? AudioCheckMarks.CheckFirst(arrangement) : null;

    /// <summary>
    ///     The tone a D01 card would tick: the name its tone change asks for, while the arrangement does not use it yet.
    ///     Null for any other finding or an unnamed change.
    /// </summary>
    public static string? ToneToDeclare(ArrangementIssue? issue, Arrangement? arrangement)
    {
        if (issue?.Type != ArrangementIssueType.ToneChangeWithoutMatchingTone || arrangement == null) return null;
        if (issue.MessageArgs is not [string name, ..] || string.IsNullOrWhiteSpace(name)) return null;
        var tone = name.Trim();
        return ChartToneNames.IsDeclared(arrangement, tone) ? null : tone;
    }

    /// <summary>Ticks the D01 card's tone for the arrangement as one undo step, or null (see <see cref="ToneToDeclare" />).</summary>
    public static IChartAction? DeclareTone(ArrangementIssue? issue, Arrangement? arrangement) =>
        ToneToDeclare(issue, arrangement) is { } tone ? ArrangementToneTicks.TickAction(arrangement!, tone) : null;

    /// <summary>D113: every repeat an unnamed copy breaks, mended as one undo step, or null.</summary>
    public static IChartAction? MergeCopies(ArrangementIssue? issue, Arrangement? arrangement, IList<BeatMarker>? beats) =>
        issue?.Type == ArrangementIssueType.UnnamedTemplateCopy && arrangement != null && beats != null
            ? UnnamedTemplateCopies.Fix(arrangement, beats)
            : null;

    /// <summary>The snap onto the nearest grid line (D40), or null.</summary>
    public static IChartAction? Snap(ArrangementIssue? issue, ChartLevel? level, IList<BeatMarker>? beats) =>
        issue != null && level != null && beats != null ? BeatGridSnap.Snap(level, issue, beats) : null;

    /// <summary>
    ///     The anchor move (D53, I42, I20, I43, E06, a D51 into a hand shape) or the removed chord copy (L15), or null.
    ///     Planned on the live level, so a finding that moved on since it was shown gets no stale edit.
    /// </summary>
    public static IChartAction? Placement(IChordNamingPolicy policy, ArrangementIssue? issue, Arrangement? arrangement, ChartLevel? level, IList<BeatMarker>? beats,
        ChartProject? project = null)
    {
        if (issue == null || arrangement == null) return null;
        if (MechanicalFixes.For(policy, arrangement, level, issue, beats, project) is { } mechanical) return mechanical;
        if (level == null) return null;
        return AnchorShiftFixes.MoveShiftToPickedNote(arrangement, level, issue)
            ?? HandShapeAnchorFixes.TrimToAnchor(policy, arrangement, level, issue, beats) ?? AnchorShiftFixes.OutOfHandShape(arrangement, level, issue)
            ?? AnchorShiftFixes.ReanchorSlide(arrangement, level, issue) ?? SlideHandShift.Fix(arrangement, level, issue)
            ?? FingerRuns.Fix(arrangement, level, issue) ?? FhpRedundancy.Fix(arrangement, level, issue)
            ?? HeldGripHandShapes.Fix(policy, arrangement, level, issue)
            ?? (beats == null
                ? null
                : AnchorShiftFixes.RestateAtPhraseStart(arrangement, level, issue, beats)
                  ?? HandShapeAnchorFixes.SplitAtPhraseStart(arrangement, level, issue, beats))
            ?? DuplicateChordFix.For(level, issue) ?? SlideInConversion.For(arrangement, level, issue);
    }

    /// <summary>
    ///     The second <see cref="Placement" /> fix: for an I20 whose hand shape is trimmed to the anchor, the anchor move out
    ///     of the shape; null otherwise.
    /// </summary>
    public static IChartAction? PlacementAlternative(IChordNamingPolicy policy, ArrangementIssue? issue, Arrangement? arrangement, ChartLevel? level,
        IList<BeatMarker>? beats)
    {
        if (issue == null || arrangement == null || level == null) return null;
        if (HeldGripHandShapes.ArpeggioFix(policy, arrangement, level, issue) is { } arpeggio) return arpeggio;
        return HandShapeAnchorFixes.TrimToAnchor(policy, arrangement, level, issue, beats) != null
            ? AnchorShiftFixes.OutOfHandShape(arrangement, level, issue)
            : null;
    }

    /// <summary>The label and tip keys of the <see cref="Placement" /> fix on offer for <paramref name="issue" />.</summary>
    public static (string Label, string Tip) PlacementText(IChordNamingPolicy policy, ArrangementIssue? issue, Arrangement? arrangement = null,
        ChartLevel? level = null, IList<BeatMarker>? beats = null)
    {
        if (issue != null && arrangement != null && level != null)
        {
            if (HandShapeAnchorFixes.TrimToAnchor(policy, arrangement, level, issue, beats) != null)
                return ("Inspector_IssueFix_TrimShapeToAnchor", "Inspector_IssueFix_TrimShapeToAnchorTip");
            // I50 adds a normal bar first; the arpeggio bar (the keys below) is its alternative.
            if (HeldGripHandShapes.Fix(policy, arrangement, level, issue) != null)
                return ("Inspector_IssueFix_AddHandShape", "Inspector_IssueFix_AddHandShapeTip");
            if (beats != null && AnchorShiftFixes.RestateAtPhraseStart(arrangement, level, issue, beats) == null
                && HandShapeAnchorFixes.SplitAtPhraseStart(arrangement, level, issue, beats) != null)
            {
                return ("Inspector_IssueFix_SplitShapeAtPhrase", "Inspector_IssueFix_SplitShapeAtPhraseTip");
            }
        }

        return PlacementKeys(issue);
    }

    private static (string Label, string Tip) PlacementKeys(ArrangementIssue? issue) => issue?.Type switch
    {
        ArrangementIssueType.AnchorOnHammerOnTarget or ArrangementIssueType.PositionShiftIntoPullOff =>
            ("Inspector_IssueFix_ShiftToPickedNote", "Inspector_IssueFix_ShiftToPickedNoteTip"),
        ArrangementIssueType.FingerChangeDuringSlide or ArrangementIssueType.PitchedSlideWithoutFhpShift =>
            ("Inspector_IssueFix_ReanchorSlide", "Inspector_IssueFix_ReanchorSlideTip"),
        ArrangementIssueType.AnchorMissingAtPhraseStart => ("Inspector_IssueFix_RestateAnchor", "Inspector_IssueFix_RestateAnchorTip"),
        ArrangementIssueType.FingerRunOffIndex => ("Inspector_IssueFix_FhpToLowestNote", "Inspector_IssueFix_FhpToLowestNoteTip"),
        ArrangementIssueType.FhpWidthOnlyChange or ArrangementIssueType.FhpRepeated or ArrangementIssueType.FhpOneFretBounce =>
            ("Inspector_IssueFix_RemoveExtraFhp", "Inspector_IssueFix_RemoveExtraFhpTip"),
        ArrangementIssueType.HeldGripWithoutHandShape => ("Inspector_IssueFix_AddArpeggioHandShape", "Inspector_IssueFix_AddArpeggioHandShapeTip"),
        ArrangementIssueType.OverlappingNotes => ("Inspector_IssueFix_RemoveDuplicateChord", "Inspector_IssueFix_RemoveDuplicateChordTip"),
        ArrangementIssueType.LeftoverSlideIn => ("Inspector_IssueFix_SlideInToSlide", "Inspector_IssueFix_SlideInToSlideTip"),
        ArrangementIssueType.AnchorCloseToUnpitchedSlide => ("Inspector_IssueFix_ShortenSlideTail", "Inspector_IssueFix_ShortenSlideTailTip"),
        ArrangementIssueType.RepeatedTone => ("Inspector_IssueFix_RemoveRepeatedTone", "Inspector_IssueFix_RemoveRepeatedToneTip"),
        ArrangementIssueType.OverlappingHandShapes => ("Inspector_IssueFix_EndPreviousShape", "Inspector_IssueFix_EndPreviousShapeTip"),
        _ => MoreKeys(issue)
    };

    // The keys of the later MechanicalFixes fixes and their collaborators.
    private static (string Label, string Tip) MoreKeys(ArrangementIssue? issue) => issue?.Type switch
    {
        ArrangementIssueType.ToneChangeBeforeFirstNote => ("Inspector_IssueFix_StartWithTone", "Inspector_IssueFix_StartWithToneTip"),
        ArrangementIssueType.FhpShiftLate => ("Inspector_IssueFix_ShiftOntoLateNote", "Inspector_IssueFix_ShiftOntoLateNoteTip"),
        ArrangementIssueType.AnchorInsideHandShapeAtPhraseBoundary =>
            ("Inspector_IssueFix_SplitShapeAtBoundary", "Inspector_IssueFix_SplitShapeAtBoundaryTip"),
        ArrangementIssueType.MissingLinkNextChordNotes => ("Inspector_IssueFix_ShowChordNotes", "Inspector_IssueFix_ShowChordNotesTip"),
        ArrangementIssueType.FingerSetForOpenString => ("Inspector_IssueFix_OpenStringFinger", "Inspector_IssueFix_OpenStringFingerTip"),
        ArrangementIssueType.ChordOutsideHandShape => ("Inspector_IssueFix_CoverChord", "Inspector_IssueFix_CoverChordTip"),
        ArrangementIssueType.NoEndPhrase => ("Inspector_IssueFix_AddEndPhrase", "Inspector_IssueFix_AddEndPhraseTip"),
        ArrangementIssueType.NoGuitarSectionSplit => ("Inspector_IssueFix_JoinNoguitar", "Inspector_IssueFix_JoinNoguitarTip"),
        ArrangementIssueType.RuleEmptySectionNotNoguitar => ("Inspector_IssueFix_NameNoguitar", "Inspector_IssueFix_NameNoguitarTip"),
        _ => ("Inspector_IssueFix_AnchorToHandShape", "Inspector_IssueFix_AnchorToHandShapeTip")
    };

    /// <summary>Whether <paramref name="issue" /> has a repair on the menu: the checks <see cref="Default" /> runs, plus D110.</summary>
    public static bool CanOffer(IChordNamingPolicy policy, ArrangementIssue? issue, Arrangement? arrangement, ChartLevel? level, IList<BeatMarker>? beats,
        ChartProject? project = null)
    {
        if (ToneToDeclare(issue, arrangement) != null || MergeCopies(issue, arrangement, beats) != null) return true;
        if (LyricStyleFix.For(issue, project) != null || AudioCheck(issue, arrangement) != null
            || ShowlightFixes.ClosingFog(issue, project) != null || ShowlightFixes.ExtendBeatMap(issue, project) != null)
        {
            return true;
        }

        var (repair, nudge) = Find(issue, arrangement, level, beats);
        return repair != null || nudge != null || Trim(issue, arrangement, level, beats) != null || Snap(issue, level, beats) != null
               || Placement(policy, issue, arrangement, level, beats, project) != null;
    }

    /// <summary>
    ///     The default repair of <paramref name="issue" />, or null when it has none. D110 is never here: a guessed spot is
    ///     checked by listening, so Fix all and an outside client leave it to the charter.
    /// </summary>
    public static IChartAction? Default(IChordNamingPolicy policy, ArrangementIssue issue, Arrangement? arrangement, ChartLevel? level,
        IList<BeatMarker>? beats, ChartProject? project = null)
    {
        if (LyricStyleFix.For(issue, project) is { } lyric) return lyric.Action;
        if (ShowlightFixes.ClosingFog(issue, project) is { } fog) return fog.Action;
        if (ShowlightFixes.ExtendBeatMap(issue, project) is { } extend) return extend;
        if (arrangement == null) return null;
        if (DeclareTone(issue, arrangement) is { } declare) return declare;
        if (MergeCopies(issue, arrangement, beats) is { } merge) return merge;
        if (Trim(issue, arrangement, level, beats) is { } trim) return trim;
        if (Snap(issue, level, beats) is { } snap) return snap;
        if (Placement(policy, issue, arrangement, level, beats, project) is { } placement) return placement;
        var (repair, nudge) = Find(issue, arrangement, level, beats);
        if (repair != null) return level == null ? null : repair.Default(level);
        return nudge?.Action();
    }

    /// <summary>
    ///     The second fix: the anchor fix (widen or move) offered beside a re-fingering, the anchor move beside an I20
    ///     hand-shape trim, or the arpeggio bar beside I50's normal bar (<see cref="PlacementAlternative" />); null when the
    ///     finding has no such alternative.
    /// </summary>
    public static IChartAction? Alternative(IChordNamingPolicy policy, ArrangementIssue issue, Arrangement? arrangement, ChartLevel? level, IList<BeatMarker>? beats)
    {
        if (arrangement == null) return null;
        if (PlacementAlternative(policy, issue, arrangement, level, beats) is { } move) return move;
        return Find(issue, arrangement, level, beats).Repair is { PrefersRefinger: true, HasAnchorFix: true } repair && level != null
            ? repair.Alternative(level)
            : null;
    }
}
