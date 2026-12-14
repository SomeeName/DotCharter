namespace DotCharter.UI.Controls;

/// <summary>
///     The 3D preview's copy of <see cref="RocksmithSlideIns.Sounding" />, built again only when the chart changed (a new
///     history revision, other lists, other counts or another capo), so a frame does not copy the level. The anchors
///     give the slide-in start frets; an anchor edit is a new revision too. A chart without
///     slide-ins gets its own lists back and costs one scan per edit.
/// </summary>
internal sealed class SoundingLevelCache
{
    private SoundingLevel? _level;
    private object? _notes;
    private object? _chords;
    private object? _handShapes;
    private object? _anchors;
    private int _anchorCount;
    private int _noteCount;
    private int _chordCount;
    private int _shapeCount;
    private int _capo;
    private long _revision = -1;
    private SoundingLevel? _selectionLevel;
    private long _selectionVersion = -1;
    private long _drawnVersion;
    private DrawnSelection _selection = new([], [], [], -1);

    public SoundingLevel Get(IList<GuitarNote> notes, IList<Chord> chords, IList<HandShape> handShapes, int capo,
        long revision, IList<FretAnchor>? anchors = null)
    {
        var same = _level != null && revision == _revision && capo == _capo && ReferenceEquals(notes, _notes)
                   && ReferenceEquals(chords, _chords) && ReferenceEquals(handShapes, _handShapes)
                   && ReferenceEquals(anchors, _anchors) && (anchors?.Count ?? 0) == _anchorCount
                   && notes.Count == _noteCount && chords.Count == _chordCount && handShapes.Count == _shapeCount;
        if (same) return _level!;

        _level = RocksmithSlideIns.Sounding(notes, chords, handShapes, capo, anchors: anchors);
        (_notes, _chords, _handShapes, _capo, _revision) = (notes, chords, handShapes, capo, revision);
        (_noteCount, _chordCount, _shapeCount) = (notes.Count, chords.Count, handShapes.Count);
        (_anchors, _anchorCount) = (anchors, anchors?.Count ?? 0);
        return _level;
    }

    /// <summary>
    ///     The selection as the 3D preview draws it (<see cref="SoundingLevel.Selection" />): a selected slide-in note or
    ///     chord also selects its start note and moved copy, so the highlight shows. Built again only when the level from
    ///     <see cref="Get" /> or the selection version changed. The version that comes back moves whenever the lists do,
    ///     a chart edit that rebuilt the copies included, so the frame snapshot never keeps a stale highlight; an
    ///     unversioned selection (below 0) is built every call and stays unversioned.
    /// </summary>
    public DrawnSelection Selection(IReadOnlyList<GuitarNote> notes, IReadOnlyList<Chord> chords,
        IReadOnlyList<HandShape> handShapes, long selectionVersion)
    {
        if (selectionVersion >= 0 && selectionVersion == _selectionVersion && ReferenceEquals(_level, _selectionLevel))
            return _selection;

        var (n, c, h) = _level?.Selection(notes, chords, handShapes) ?? (notes, chords, handShapes);
        _selection = new DrawnSelection(n, c, h, selectionVersion < 0 ? -1 : ++_drawnVersion);
        (_selectionLevel, _selectionVersion) = (_level, selectionVersion);
        return _selection;
    }
}

/// <summary>The selection as the 3D preview draws it, with the version to hand the frame snapshot.</summary>
internal sealed record DrawnSelection(
    IReadOnlyList<GuitarNote> Notes,
    IReadOnlyList<Chord> Chords,
    IReadOnlyList<HandShape> HandShapes,
    long Version);
