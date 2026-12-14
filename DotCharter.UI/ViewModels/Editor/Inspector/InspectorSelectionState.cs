namespace DotCharter.UI.ViewModels.Editor.Inspector;

/// <summary>
///     What the Sound tab SHOWS for the current selection: the selection kind, the
///     card-visibility matrix derived from it and the summary sentences.
///     <para>
///         A pure read over the three selection lists: nothing is cached, so every
///         getter answers for the selection as it is now. The inspector forwards
///         these under its own names (the views bind them there) and raises
///         <see cref="DerivedPropertyNames" /> when the selection moves.
///     </para>
/// </summary>
public sealed class InspectorSelectionState
{
    /// <summary>Every inspector property that is a function of this state, raised together on a selection change.</summary>
    public static readonly IReadOnlyList<string> DerivedPropertyNames =
    [
        nameof(SelectionKind), nameof(ShowSpanCard), nameof(ShowNoteTechnique), nameof(ShowChordTechnique),
        nameof(ShowNoteBends), nameof(ShowChordBends), nameof(ShowBendSummary), nameof(BendSummary),
        nameof(SelectionShapeSummary), nameof(AppliesToLabel), nameof(SelectionSummary)
    ];

    private readonly IReadOnlyList<GuitarNote> _notes;
    private readonly IReadOnlyList<Chord> _chords;
    private readonly IReadOnlyList<HandShape> _handShapes;
    private readonly ILocalizationService _localization;

    public InspectorSelectionState(IReadOnlyList<GuitarNote> notes, IReadOnlyList<Chord> chords,
        IReadOnlyList<HandShape> handShapes, ILocalizationService localization)
    {
        _notes = notes;
        _chords = chords;
        _handShapes = handShapes;
        _localization = localization;
    }

    /// <summary>
    ///     THE one switch the Sound tab reads (04-inspector-redesign.md §3).
    ///     Derived from the selection in a fixed priority order, so the tab's
    ///     content is a function of the SELECTION rather than of which tab header
    ///     the user last clicked.
    /// </summary>
    public SoundSelectionKind SelectionKind => KindOf(_notes.Count, _chords.Count, _handShapes.Count);

    /// <summary>The kind for these counts: hand shapes first, then nothing, one sound, several.</summary>
    public static SoundSelectionKind KindOf(int notes, int chords, int shapes)
    {
        var sounds = notes + chords;
        if (shapes > 0) return sounds > 0 ? SoundSelectionKind.ShapeAndSounds : SoundSelectionKind.HandShape;
        if (sounds == 0) return SoundSelectionKind.Empty;
        if (sounds == 1) return chords == 1 ? SoundSelectionKind.Chord : SoundSelectionKind.Note;
        return notes > 0 && chords > 0 ? SoundSelectionKind.MultiMixed : SoundSelectionKind.MultiSame;
    }

    // Card visibility, straight off the matrix. Kept as named booleans rather
    // than converters in the view so the matrix is readable in ONE place.

    public bool ShowSpanCard => SelectionKind is SoundSelectionKind.HandShape
        or SoundSelectionKind.ShapeAndSounds;

    public bool ShowNoteTechnique => SelectionKind is SoundSelectionKind.Note
        or SoundSelectionKind.MultiSame or SoundSelectionKind.MultiMixed;

    public bool ShowChordTechnique => SelectionKind is SoundSelectionKind.Chord
        or SoundSelectionKind.ShapeAndSounds;

    /// <summary>Bends only ever render for exactly ONE sound. rscharter does the
    /// same, and it is the honest reading — a curve editor over eight different
    /// curves cannot be told the truth about any of them. States 4–6 get the
    /// one-line <see cref="BendSummary" /> readout instead.</summary>
    public bool ShowNoteBends => SelectionKind == SoundSelectionKind.Note;

    public bool ShowChordBends => SelectionKind == SoundSelectionKind.Chord;

    public bool ShowBendSummary => SelectionKind is SoundSelectionKind.MultiSame
        or SoundSelectionKind.MultiMixed;

    /// <summary>"3 of 8 selected sounds carry bends" — what states 4–6 show in
    /// place of a curve editor they could not honestly drive.</summary>
    public string BendSummary
    {
        get
        {
            var fold = SelectionShapeFold.Over(_notes, _chords);
            return _localization.Format("Inspector_BendSummary",
                fold.WithBends, fold.Total);
        }
    }

    /// <summary>Fret range / strings used / distinct shapes — the multi-selection's
    /// honest substitute for a diagram.</summary>
    public string SelectionShapeSummary
    {
        get
        {
            var fold = SelectionShapeFold.Over(_notes, _chords);
            if (!fold.HasSounds) return string.Empty;
            return _localization.Format("Inspector_SelectionShapeSummary",
                fold.MinFret, fold.MaxFret,
                fold.MinString + 1, fold.MaxString + 1,
                fold.DistinctShapes);
        }
    }

    /// <summary>"applies to N sounds" — the scope sentence every card header
    /// carries. Replaces the old WarningFaint "applies to all" strip, which
    /// used the WARNING colour for an entirely normal state.</summary>
    public string AppliesToLabel =>
        _localization.Plural("Inspector_Scope_SoundsOne", "Inspector_Scope_Sounds",
            _notes.Count + _chords.Count);

    // ----- Selection summary header (UX1) -----

    public string SelectionSummary
    {
        get
        {
            var n = _notes.Count;
            var c = _chords.Count;
            var loc = _localization;
            if (n == 0 && c == 0) return loc["Inspector_Selection_None"];
            if (n > 0 && c == 0)
            {
                return n == 1
                    ? loc["Inspector_Selection_NoteSingular"]
                    : loc.Format("Inspector_Selection_NotesPlural", n);
            }

            if (c > 0 && n == 0)
            {
                return c == 1
                    ? loc["Inspector_Selection_ChordSingular"]
                    : loc.Format("Inspector_Selection_ChordsPlural", c);
            }

            return loc.Format("Inspector_Selection_Mixed", n, c);
        }
    }
}
