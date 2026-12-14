using DotCharter.Services.Export.Validation;

namespace DotCharter.UI.ViewModels.Editor.Inspector;

/// <summary>Which inspector field an <see cref="ArrangementIssue" /> lands on.
/// <see cref="Card" /> is the fallback — an unmapped code still surfaces, on the
/// card header.</summary>
public enum InspectorField
{
    Fret,
    String,
    Length,
    SlideTo,
    Bend,
    Fingering,
    Name,
    Mute,
    Hopo,
    Harmonic,
    LinkNext,
    Position,
    Span,
    Anchor,
    Card
}

/// <summary>
///     Two pure tables the inspector needs and did not have (04-inspector-redesign.md
///     §9).
///     <para>
///         <b>Map</b> — <c>ArrangementIssue</c> has carried the back-references
///         (<c>Note</c>, <c>Chord</c>, <c>HandShape</c>, <c>Anchor</c>,
///         <c>StringIndex</c>) all along and the panel never used them, so every
///         finding was a row in a different tab rather than a marker on the field
///         that caused it.
///     </para>
///     <para>
///         <b>BlocksExport</b> — the editing validator and the export validator
///         are separate, so a charter saw <c>L15</c>/<c>L01</c> as chips that
///         blocked nothing and only learned they were export ERRORS after
///         pressing "check export readiness". This is the pairing, and a test
///         pins it so the two cannot drift apart silently.
///     </para>
///     <para>
///         Both are exhaustive over <see cref="ArrangementIssueType" /> BY TEST,
///         not by a <c>switch</c> the compiler checks — a new code must be given
///         an explicit home rather than degrading to <see cref="InspectorField.Card" />
///         forever.
///     </para>
/// </summary>
public static class InspectorIssueFieldMap
{
    public static InspectorField Map(ArrangementIssueType type) => type switch
    {
        // Fret — the number itself is wrong or unplayable.
        // (the fret findings below capo, above 24 and off the harmony are FretFindings, in Fallback)

        // Length — it is the SUSTAIN that is wrong, not the placement.
        ArrangementIssueType.OverlappingNotes => InspectorField.Length,
        ArrangementIssueType.TechniqueNoteWithoutSustain => InspectorField.Length,

        // String.
        ArrangementIssueType.InvalidBassArrangementString => InspectorField.String,

        // Slide.
        ArrangementIssueType.SlideFromOpenString => InspectorField.SlideTo,
        ArrangementIssueType.SlideEndsOnStartFret => InspectorField.SlideTo,
        ArrangementIssueType.PitchedSlideNotLinked => InspectorField.SlideTo,
        ArrangementIssueType.FingerChangeDuringSlide => InspectorField.SlideTo,
        ArrangementIssueType.AnchorCloseToUnpitchedSlide => InspectorField.SlideTo,

        // Bends.
        ArrangementIssueType.BendStrengthTooHigh => InspectorField.Bend,
        ArrangementIssueType.TooManyBendPoints => InspectorField.Bend,
        ArrangementIssueType.MissingBendValue => InspectorField.Bend,
        ArrangementIssueType.OverlappingBendValues => InspectorField.Bend,
        ArrangementIssueType.NaturalHarmonicWithBend => InspectorField.Bend,

        // Fingering (+ the string's rail pip when StringIndex is set).
        ArrangementIssueType.FingerSetForOpenString => InspectorField.Fingering,
        ArrangementIssueType.FingerMissingOnFrettedString => InspectorField.Fingering,
        ArrangementIssueType.FirstFingerNotOnLowestFret => InspectorField.Fingering,
        ArrangementIssueType.PossiblyWrongChordFingering => InspectorField.Fingering,
        ArrangementIssueType.BarreOverOpenStrings => InspectorField.Fingering,

        // Link-next. The pass CLEARS LinkNext and no provenance flag exists, so
        // validation-on-the-field is how the user sees WHY it will go.
        ArrangementIssueType.LinkNextMissingTargetNote => InspectorField.LinkNext,
        ArrangementIssueType.LinkNextFretMismatch => InspectorField.LinkNext,
        ArrangementIssueType.LinkNextSlideMismatch => InspectorField.LinkNext,
        ArrangementIssueType.LinkNextBendMismatch => InspectorField.LinkNext,
        ArrangementIssueType.IncorrectLinkNext => InspectorField.LinkNext,
        ArrangementIssueType.UnpitchedSlideWithLinkNext => InspectorField.LinkNext,
        ArrangementIssueType.MissingLinkNextChordNotes => InspectorField.LinkNext,
        ArrangementIssueType.NoteLinkedToChord => InspectorField.LinkNext,

        // HOPO.
        ArrangementIssueType.HammerOnOnOpenString => InspectorField.Hopo,
        ArrangementIssueType.TapOnOpenString => InspectorField.Hopo,
        ArrangementIssueType.PullOffWithoutPrecedingNote => InspectorField.Hopo,
        ArrangementIssueType.PullOffOntoHigherOrEqualFret => InspectorField.Hopo,
        ArrangementIssueType.HopoIntoSameNote => InspectorField.Hopo,
        ArrangementIssueType.PositionShiftIntoPullOff => InspectorField.Hopo,

        // Harmonic.
        ArrangementIssueType.SeventhFretHarmonicWithSustain => InspectorField.Harmonic,
        ArrangementIssueType.DoubleHarmonic => InspectorField.Harmonic,

        // Mute.
        ArrangementIssueType.MutedStringInNonMutedChord => InspectorField.Mute,

        // Anchors / FHP — card-level, with a "generate FHP" inline action.
        ArrangementIssueType.NoteWithoutAnchor => InspectorField.Anchor,
        ArrangementIssueType.NoteOutsideAnchorRange => InspectorField.Anchor,
        ArrangementIssueType.FingeringAnchorMismatch => InspectorField.Anchor,
        // EOF's own advice is "change the fret hand position to match", so the
        // anchor is the field to jump to — not the fingering.
        ArrangementIssueType.IndexFingerNotOnAnchorFret => InspectorField.Anchor,
        // The disagreement is about which FRET the sound plays under the shape,
        // and the sound is the movable half — the shape usually describes what
        // the passage is supposed to be.
        ArrangementIssueType.SoundViolatesHandShape => InspectorField.Fret,
        // The fix is an ANCHOR at the phrase start (restating the inherited
        // fret), so the anchor is what the user needs in front of them — the
        // phrase marker itself is correct and must not move.
        ArrangementIssueType.AnchorMissingAtPhraseStart => InspectorField.Anchor,
        // Either the bend is wrong or the fret is; the fret is the field that
        // decides which, since a bend is only legal above the capo.
        ArrangementIssueType.OpenNoteWithBend => InspectorField.Fret,
        ArrangementIssueType.AnchorOnOrBelowCapo => InspectorField.Anchor,
        ArrangementIssueType.AnchorTopFretTooHigh => InspectorField.Anchor,
        ArrangementIssueType.OverlappingAnchors => InspectorField.Anchor,

        // Span (hand shapes).
        ArrangementIssueType.AnchorInsideHandShape => InspectorField.Span,
        ArrangementIssueType.AnchorInsideHandShapeAtPhraseBoundary => InspectorField.Span,
        ArrangementIssueType.OverlappingHandShapes => InspectorField.Span,

        // Position.
        ArrangementIssueType.NoteAfterSongEnd => InspectorField.Position,
        ArrangementIssueType.NoteInsideNoguitarSection => InspectorField.Position,
        ArrangementIssueType.FirstNoteTooEarly => InspectorField.Position,
        ArrangementIssueType.PhraseChangeOnLinkNextNote => InspectorField.Position,
        ArrangementIssueType.ToneChangeOnNote => InspectorField.Position,

        _ => MapStructure(type)
    };

    private static InspectorField MapStructure(ArrangementIssueType type) => type switch
    {
        ArrangementIssueType.ShowlightSequence => InspectorField.Position,
        ArrangementIssueType.ShowlightAfterLastBeat => InspectorField.Position,
        ArrangementIssueType.LyricStyle => InspectorField.Position,
        ArrangementIssueType.HandShapeGap => InspectorField.Span,
        ArrangementIssueType.SectionNameVariety => InspectorField.Position,
        ArrangementIssueType.SustainCrossesBoundary => InspectorField.Length,
        ArrangementIssueType.HandShapeCrossesBoundary => InspectorField.Span,
        // These findings belong to the arrangement card.
        ArrangementIssueType.FirstPhraseNotEmpty => InspectorField.Card,
        ArrangementIssueType.NoEndPhrase => InspectorField.Card,
        ArrangementIssueType.MoreThan100Phrases => InspectorField.Card,
        ArrangementIssueType.EmptyPhrase => InspectorField.Card,
        ArrangementIssueType.ToneChangeWithoutMatchingTone => InspectorField.Card,
        ArrangementIssueType.ToneChangeWithoutDefinition => InspectorField.Card,
        // D05 is one non-positional summary per arrangement ("no audio, so
        // I29 could not run") — there is no sound to land it on.
        ArrangementIssueType.SongEndUnverifiedNoAudio => InspectorField.Card,
        // Arrangement-wide "this could not be checked" reports: they belong to no
        // note, chord or shape, so they sit on the card like their D05 sibling.
        ArrangementIssueType.NoBeatGridSoNoChecksRan => InspectorField.Card,
        ArrangementIssueType.ValidationRuleCrashed => InspectorField.Card,
        // D08 is the same shape one level in: one summary saying the fingering
        // checks could not run because these chords name no template. No single
        // sound owns it either.
        ArrangementIssueType.ChordWithoutTemplate => InspectorField.Card,
        // D09 likewise: one summary for the shapes that declare no grip at all.
        ArrangementIssueType.HandShapeWithoutTemplate => InspectorField.Card,
        // D10 names a PHRASE, which no sound owns.
        ArrangementIssueType.PhraseNameRewrittenForRocksmith => InspectorField.Card,
        // D14 names a phrase's level ladder; no single sound owns it either.
        ArrangementIssueType.DifficultyLevelCount => InspectorField.Card,
        // D11 is about a hand shape that does NOT exist, so no field of the chord
        // owns it; the fix is auto-fix or Generate hand shapes.
        ArrangementIssueType.ChordOutsideHandShape => InspectorField.Card,
        // D113 is about the template list as a whole; its fix moves chords across the arrangement.
        ArrangementIssueType.UnnamedTemplateCopy => InspectorField.Card,
        ArrangementIssueType.ChordNameTooLong => InspectorField.Card,
        // D134 marks the note where a near repeat differs from its riff: the fret is what usually slipped.
        ArrangementIssueType.NearRepeatBar => InspectorField.Fret,

        _ => MapToneConventions(type)
    };

    // D20, D21 and D25 sit on a tone change's time; the tone-body, slot and tuning
    // findings (D22-D24, D26) name no sound and fall to the arrangement card.
    private static InspectorField MapToneConventions(ArrangementIssueType type) => type switch
    {
        ArrangementIssueType.ToneChangeBeforeFirstNote => InspectorField.Position,
        ArrangementIssueType.SingleToneChange => InspectorField.Position,
        ArrangementIssueType.RepeatedTone => InspectorField.Position,
        ArrangementIssueType.ToneNameKeyMismatch => InspectorField.Card,
        ArrangementIssueType.ToneGearContent => InspectorField.Card,
        ArrangementIssueType.DuplicateToneName => InspectorField.Card,
        ArrangementIssueType.CustomTuning => InspectorField.Card,
        // D111 and D112 count the tones a whole arrangement switches between; no one field causes them.
        ArrangementIssueType.TonesNeedExtendedRange => InspectorField.Card,
        ArrangementIssueType.TooManyTonesToSwitch => InspectorField.Card,
        // D122, the charter's own effect limit, is about a tone body like D22-D24.
        ArrangementIssueType.RuleTooManyToneEffects => InspectorField.Card,
        _ => MapChartingRules(type)
    };

    /// <summary>The charter's own rules (D118-D121): a phrase or section start is a time, an FHP shift sits on its anchor.</summary>
    private static InspectorField MapChartingRules(ArrangementIssueType type) => type switch
    {
        ArrangementIssueType.RulePhraseWithoutSection or ArrangementIssueType.RuleEmptySectionNotNoguitar => InspectorField.Position,
        ArrangementIssueType.RuleFhpShiftOffNote or ArrangementIssueType.RuleOneFretFhpShift => InspectorField.Anchor,
        _ => MapGridAndLeadIn(type)
    };

    /// <summary>The beat-grid and lead-in findings (D40-D44), the sustain spacing (D90, D91) and the technique combinations (D70, D71); the rest belong to the arrangement card.</summary>
    private static InspectorField MapGridAndLeadIn(ArrangementIssueType type) => type switch
    {
        ArrangementIssueType.NoteNearlyOnGrid or ArrangementIssueType.NoteOffGrid
            or ArrangementIssueType.LeadInShort or ArrangementIssueType.NoCountMeasure => InspectorField.Position,
        ArrangementIssueType.TailShort => InspectorField.Card,
        ArrangementIssueType.SustainTooCloseToNext => InspectorField.Length,
        ArrangementIssueType.SustainUnderFiveMs => InspectorField.Length,
        ArrangementIssueType.HarmonicVibrato => InspectorField.Harmonic,
        ArrangementIssueType.UnpitchedSlideOneFret => InspectorField.SlideTo,
        _ => MapTempo(type)
    };

    /// <summary>
    ///     The tempo and meter findings (D60-D67) and the phrase-structure findings (D80, D81, D83, D84, a time each). A beat or a measure start is a time on the grid, so those
    ///     land on Position; the whole-chart comparisons and the anchor count belong to the arrangement card.
    /// </summary>
    private static InspectorField MapTempo(ArrangementIssueType type) => type switch
    {
        ArrangementIssueType.TempoOutOfRange or ArrangementIssueType.TempoSpike
            or ArrangementIssueType.MeterMissingOnFirstMeasure or ArrangementIssueType.MeterChangeUnmarked
            or ArrangementIssueType.PhraseTooLong or ArrangementIssueType.PhraseTooShort
            or ArrangementIssueType.SectionWithoutPhrase or ArrangementIssueType.NoGuitarSectionSplit => InspectorField.Position,
        ArrangementIssueType.TempoLooksDoubled or ArrangementIssueType.TempoLooksHalved
            or ArrangementIssueType.TempoAnchorSpam or ArrangementIssueType.TempoOffAudio => InspectorField.Card,
        // D110 counts the arrangement's unchecked guesses; its jump finds the first one, no field causes it.
        ArrangementIssueType.NeedsAudioCheck => InspectorField.Card,
        // D114-D117, an unplayable grip: the fingering is what changes.
        ArrangementIssueType.GripBarreOverLowerFret or ArrangementIssueType.GripCrossedFingers
            or ArrangementIssueType.GripFingerOnTwoFrets or ArrangementIssueType.GripStretchTooWide => InspectorField.Fingering,
        // I48, a linked slide's target with no tail: its sustain is what is missing.
        ArrangementIssueType.SlideTargetWithoutSustain => InspectorField.Length,
        // I50, single notes that form one grip with no hand shape: the shape is what is missing.
        ArrangementIssueType.HeldGripWithoutHandShape => InspectorField.Card,
        _ => Fallback(type)
    };

    // The codes named by a set rather than an arm: the anchor findings below, and I49, a leftover slide-in mark, whose
    // fix converts it (ArrangementIssueType.LeftoverSlideIn).
    private static InspectorField Fallback(ArrangementIssueType type) => FhpFindings.Contains(type) ? InspectorField.Anchor
        : FretFindings.Contains(type) ? InspectorField.Fret : type == ArrangementIssueType.LeftoverSlideIn ? InspectorField.SlideTo : InspectorField.Card;

    // L01 and I38 (a fret below the capo or above 24) and D132 and D133 (a note that does not fit the harmony): the fret
    // itself is wrong or unplayable, or likely the wrong one.
    private static readonly HashSet<ArrangementIssueType> FretFindings = [ArrangementIssueType.NoteFretBelowCapo,
        ArrangementIssueType.FretNumberMoreThan24, ArrangementIssueType.BassNoteOffGuitarChord, ArrangementIssueType.NoteOutsideKey];

    // FHP placement and reach (D50-D56), a pitched slide with no FHP shift at its end (D123), a finger run under a hand
    // that sits too low (D124), an FHP change that does nothing (D125-D127) and a late or one-note shift (D128, D129):
    // the anchor is what moves, or what decides
    // the bending finger.
    private static readonly HashSet<ArrangementIssueType> FhpFindings =
    [
        ArrangementIssueType.AnchorBeforeFirstNote, ArrangementIssueType.AnchorBetweenNotes,
        ArrangementIssueType.AnchorInsideSustain, ArrangementIssueType.AnchorOnHammerOnTarget,
        ArrangementIssueType.AnchorFretAbove21, ArrangementIssueType.AnchorFretAbove24, ArrangementIssueType.BendNeedsPinky,
        ArrangementIssueType.PitchedSlideWithoutFhpShift, ArrangementIssueType.FingerRunOffIndex,
        ArrangementIssueType.FhpWidthOnlyChange, ArrangementIssueType.FhpRepeated, ArrangementIssueType.FhpOneFretBounce,
        ArrangementIssueType.FhpShiftLate, ArrangementIssueType.FhpOneNoteMicroshift
    ];

    /// <summary>
    ///     True when the export validator would refuse the package over this
    ///     issue — i.e. the finding is not advice, it is a wall.
    ///     <para>
    ///         Paired with the fourteen <c>ChartExportValidator.Key*</c> constants
    ///         that produce an <c>ExportFindingSeverity.Error</c>. Four of them
    ///         (<c>KeyNoBeatMap</c>, <c>KeyNoArrangements</c>, <c>KeyNoNotes</c>,
    ///         <c>KeyTooManyTones</c>) are project-level and have no per-sound
    ///         editing counterpart, and <c>KeyLyricTooLong</c>,
    ///         <c>KeyLyricsOutOfOrder</c> and <c>KeyLyricMarkerText</c> are a vocal track,
    ///         so eight issue types map here.
    ///     </para>
    ///     <para>
    ///         <b>Known divergence, carried deliberately:</b> <c>L01</c> /
    ///         <see cref="ArrangementIssueType.NoteFretBelowCapo" /> now covers
    ///         chord notes in BOTH validators (the export validator was taught to
    ///         flag a chord note below the capo on the branch base), so marking
    ///         the chord-note case as blocking is TRUE.
    ///     </para>
    /// </summary>
    public static bool BlocksExport(ArrangementIssueType type) => type switch
    {
        // ChartExportValidator.KeyNoteBelowCapo
        ArrangementIssueType.NoteFretBelowCapo => true,
        // KeyFretOutOfRange
        ArrangementIssueType.FretNumberMoreThan24 => true,
        // KeyStringOutOfRange
        ArrangementIssueType.InvalidBassArrangementString => true,
        // KeyOverlappingNotes
        ArrangementIssueType.OverlappingNotes => true,
        // KeyMissingFhpCoverage
        ArrangementIssueType.NoteWithoutAnchor => true,
        ArrangementIssueType.NoteOutsideAnchorRange => true,
        // KeyTooManyPhrases
        ArrangementIssueType.MoreThan100Phrases => true,
        // KeyFirstPhraseNotAtStart
        ArrangementIssueType.FirstPhraseNotEmpty => true,
        _ => false
    };

    /// <summary>The fourteen export keys that produce an ERROR. Kept next to
    /// <see cref="BlocksExport" /> so the pairing test can assert against the
    /// validator's own constants rather than a copy of the list.</summary>
    public static IReadOnlyList<string> BlockingExportKeys { get; } = new[]
    {
        ChartExportValidator.KeyNoBeatMap,
        ChartExportValidator.KeyNoArrangements,
        ChartExportValidator.KeyNoNotes,
        ChartExportValidator.KeyMissingFhpCoverage,
        ChartExportValidator.KeyOverlappingNotes,
        ChartExportValidator.KeyTooManyPhrases,
        ChartExportValidator.KeyFirstPhraseNotAtStart,
        ChartExportValidator.KeyTooManyTones,
        ChartExportValidator.KeyFretOutOfRange,
        ChartExportValidator.KeyNoteBelowCapo,
        ChartExportValidator.KeyStringOutOfRange,
        ChartExportValidator.KeyLyricTooLong,
        ChartExportValidator.KeyLyricsOutOfOrder,
        ChartExportValidator.KeyLyricMarkerText
    };
}
