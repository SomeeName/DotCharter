using DotCharter.Services.Editing.Fingering;

namespace DotCharter.Services.Editing.Arrangements;

/// <summary>
///     One tuning conversion over the copy (<see cref="TuningConversionService" />): which measures move by an
///     octave, the first placement of every note and chord on the new neck, which sounds moved (the refret engine's
///     ranges) and the report.
///     <para>
///         A FIGURE is a measure: when a note in it is out of the new range, every sound of that measure in every level
///         moves by the same octave, so an octave pop keeps its octave and the levels stay alike. Only when no octave
///         fits the whole measure does a note move on its own.
///     </para>
/// </summary>
internal sealed class TuningConversionRun
{
    private static readonly int[] UpFirst = [12, 24, -12, -24];
    private static readonly int[] DownFirst = [-12, -24, 12, 24];

    private readonly Arrangement _copy;
    private readonly TuningNeck _from;
    private readonly int[] _measureOfBeat;
    private readonly Dictionary<int, int> _measureShift = [];
    private readonly Dictionary<ChartLevel, SortedSet<FractionalPosition>> _moved = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<GuitarNote, int> _originalString = new(ReferenceEqualityComparer.Instance);
    private readonly List<TuningConversionNote> _report = [];
    private readonly HashSet<(TuningConversionNoteKind, FractionalPosition)> _reported = [];
    private readonly TuningTemplateMap _templates;
    private readonly TuningNeck _to;

    public TuningConversionRun(IList<BeatMarker> beats, Arrangement source, Arrangement copy, IFingeringGenerationService fingering,
        ArrangementFingeringStyle? songStyle)
    {
        _copy = copy;
        _from = new TuningNeck(source);
        _to = new TuningNeck(copy);
        _templates = new TuningTemplateMap(copy, _from, _to, fingering, songStyle);
        _measureOfBeat = new int[beats.Count];
        var measure = 0;
        for (var i = 0; i < beats.Count; i++)
        {
            if (i == 0 || beats[i].IsMeasure) measure++;
            _measureOfBeat[i] = measure;
        }
    }

    /// <summary>The report so far, in chart order.</summary>
    public IReadOnlyList<TuningConversionNote> Report => [.. _report.OrderBy(n => n.Position).ThenBy(n => n.Kind)];

    /// <summary>Chooses the octave of every measure, then places every level's notes, chords and hand shapes.</summary>
    public void Place()
    {
        ChooseMeasureShifts();
        foreach (var level in _copy.Levels) PlaceLevel(level);
        foreach (var shape in _copy.Levels.SelectMany(l => l.HandShapes)) PlaceHandShape(shape);
        _templates.DropStaleTemplates();
    }

    /// <summary>The runs of neighbouring sounds of <paramref name="level" /> that moved, first and last position each.</summary>
    public List<(FractionalPosition Start, FractionalPosition End)> MovedSpans(ChartLevel level)
    {
        var spans = new List<(FractionalPosition, FractionalPosition)>();
        if (!_moved.TryGetValue(level, out var moved)) return spans;
        (FractionalPosition Start, FractionalPosition End)? open = null;
        foreach (var position in level.Notes.Select(n => n.Position).Concat(level.Chords.Select(c => c.Position)).Distinct().Order())
        {
            if (moved.Contains(position))
            {
                open = open is { } run ? (run.Start, position) : (position, position);
                continue;
            }

            if (open is { } done) spans.Add(done);
            open = null;
        }

        if (open is { } last) spans.Add(last);
        return spans;
    }

    /// <summary>Reports every slide and hammer-on/pull-off that played on one string and now crosses to another.</summary>
    public void ReportCrossings(ChartLevel level)
    {
        var notes = level.Notes.OrderBy(n => n.Position).ToList();
        for (var i = 1; i < notes.Count; i++)
        {
            var (prev, cur) = (notes[i - 1], notes[i]);
            if (!_originalString.TryGetValue(prev, out var prevString) || !_originalString.TryGetValue(cur, out var curString)) continue;
            if (prevString != curString || prev.StringIndex == cur.StringIndex) continue;
            if (cur.Hopo is HopoType.HammerOn or HopoType.PullOff) Add(TuningConversionNoteKind.LegatoCrossesStrings, cur.Position);
            else if (prev.SlideTo != null) Add(TuningConversionNoteKind.SlideCrossesStrings, prev.Position);
        }
    }

    private void ChooseMeasureShifts()
    {
        var sounds = _copy.Levels.SelectMany(level =>
            level.Notes.Select(n => (Level: level, n.Position, Pitches: Pitches([(n.StringIndex, n.Fret)])))
                .Concat(level.Chords.Select(c => (Level: level, c.Position, Pitches: Pitches(c.ChordNotes.Select(cn => (cn.StringIndex, cn.Fret)))))));
        foreach (var measure in sounds.GroupBy(s => MeasureOf(s.Position)))
        {
            var pitches = measure.SelectMany(s => s.Pitches).ToList();
            if (OctaveShift(pitches) is not { } shift || shift == 0) continue;
            _measureShift[measure.Key] = shift;
            var count = measure.GroupBy(s => s.Level, ReferenceEqualityComparer.Instance).Max(g => g.Count());
            AddOctave(measure.Min(s => s.Position), shift, count);
        }
    }

    private List<int> Pitches(IEnumerable<(int String, int Fret)> parts) =>
        [.. parts.Select(p => _from.MidiFor(p.String, p.Fret)).OfType<int>()];

    /// <summary>0 when every pitch plays, else the nearest octave shift that makes them all play; null when none does.</summary>
    private int? OctaveShift(IReadOnlyList<int> pitches)
    {
        if (_to.CanPlayAll(pitches)) return 0;
        var order = pitches.Any(p => p < _to.Lowest) ? UpFirst : DownFirst;
        foreach (var shift in order)
            if (_to.CanPlayAll(pitches.Select(p => p + shift))) return shift;
        return null;
    }

    /// <summary>The shift for one sound: its measure's, or (reported) its own when the measure's does not fit it.</summary>
    private int? ShiftFor(FractionalPosition position, IReadOnlyList<int> pitches)
    {
        var measureShift = _measureShift.GetValueOrDefault(MeasureOf(position));
        if (_to.CanPlayAll(pitches.Select(p => p + measureShift))) return measureShift;
        var own = OctaveShift(pitches);
        if (own is { } shift && shift != 0) AddOctave(position, shift, 1);
        return own;
    }

    private void PlaceLevel(ChartLevel level)
    {
        foreach (var note in level.Notes) _originalString[note] = note.StringIndex;
        var sounds = level.Notes.Select(n => (n.Position, Sound: (object)n))
            .Concat(level.Chords.Select(c => (c.Position, Sound: (object)c)))
            .OrderBy(s => s.Position).ToList();
        var hand = 0;
        GuitarNote? prev = null;
        var dropped = new List<object>();
        foreach (var (_, sound) in sounds)
        {
            if (sound is Chord chord)
            {
                if (!PlaceChord(level, chord, ref hand)) dropped.Add(chord);
                continue;
            }

            var note = (GuitarNote)sound;
            var preferred = prev != null && _originalString[prev] == note.StringIndex && Joined(prev, note) ? prev.StringIndex : -1;
            if (!PlaceNote(level, note, hand, preferred))
            {
                dropped.Add(note);
                continue;
            }

            prev = note;
            if (note.Fret > 0) hand = note.Fret;
        }

        foreach (var sound in dropped)
        {
            if (sound is Chord chord) level.Chords.Remove(chord);
            else level.Notes.Remove((GuitarNote)sound);
        }
    }

    private static bool Joined(GuitarNote prev, GuitarNote note) =>
        note.Hopo is HopoType.HammerOn or HopoType.PullOff || prev.SlideTo != null || prev.LinkNext;

    private bool PlaceNote(ChartLevel level, GuitarNote note, int hand, int preferred)
    {
        if (_from.MidiFor(note.StringIndex, note.Fret) is not { } pitch) return note.StringIndex < _to.StringCount;
        var shift = ShiftFor(note.Position, [pitch]);
        var keep = shift == 0 ? _to.KeepString(_from, note.StringIndex) : -1;
        var placed = shift is { } semitones
            ? TuningPlacement.Place(_to, [new PlacementPart(pitch + semitones, _from.OpenPitch(note.StringIndex) ?? 0, keep)], hand,
                preferred)[0]
            : null;
        if (placed is not var (s, fret))
        {
            Add(TuningConversionNoteKind.Dropped, note.Position);
            return false;
        }

        if (s == note.StringIndex && fret == note.Fret) return true;
        var delta = fret - note.Fret;
        // A string only renamed (same open note, same fret) is kept, not moved: the refret engine leaves it be.
        if (s != keep || delta != 0) MarkMoved(level, note.Position);
        note.StringIndex = s;
        note.Fret = fret;
        note.SlideTo = MoveFret(note.SlideTo, delta, 1);
        note.SlideInFret = MoveFret(note.SlideInFret, delta, 0);
        note.GraceFret = MoveFret(note.GraceFret, delta, 0);
        return true;
    }

    private static int? MoveFret(int? fret, int delta, int min) =>
        fret is { } value ? Math.Clamp(value + delta, min, FretLimits.MaxFret) : null;

    private bool PlaceChord(ChartLevel level, Chord chord, ref int hand)
    {
        var pitches = Pitches(chord.ChordNotes.Select(cn => (cn.StringIndex, cn.Fret)));
        if (ShiftFor(chord.Position, pitches) is not { } shift)
        {
            Add(TuningConversionNoteKind.Dropped, chord.Position);
            return false;
        }

        var template = _copy.FindChordTemplate(chord.TemplateId);
        IReadOnlyDictionary<int, int> shape = template != null && chord.ChordNotes.All(cn => template.Frets.ContainsKey(cn.StringIndex))
            ? template.Frets
            : chord.ChordNotes.GroupBy(cn => cn.StringIndex).ToDictionary(g => g.Key, g => g.First().Fret);
        var placed = _templates.Resolve(template != null ? chord.TemplateId : -1, shape, shift, hand);
        var dropped = MoveChordNotes(chord, placed.Map);
        chord.TemplateId = placed.TemplateId;
        if (placed.Moved || dropped) MarkMoved(level, chord.Position);
        if (chord.ChordNotes.Where(cn => cn.Fret > 0).Select(cn => cn.Fret).DefaultIfEmpty(0).Min() is var low and > 0) hand = low;
        return chord.ChordNotes.Count > 0;
    }

    /// <summary>Moves each chord note where its shape's string went; true when a note had to be left out.</summary>
    private bool MoveChordNotes(Chord chord, IReadOnlyDictionary<int, (int String, int Fret)?> map)
    {
        var dropped = false;
        foreach (var chordNote in chord.ChordNotes.ToList())
        {
            if (!map.TryGetValue(chordNote.StringIndex, out var target) || target is not var (s, fret))
            {
                chord.ChordNotes.Remove(chordNote);
                Add(TuningConversionNoteKind.Dropped, chord.Position);
                dropped = true;
                continue;
            }

            if (s == chordNote.StringIndex && fret == chordNote.Fret) continue;
            chordNote.SlideTo = MoveFret(chordNote.SlideTo, fret - chordNote.Fret, 1);
            chordNote.StringIndex = s;
            chordNote.Fret = fret;
        }

        return dropped;
    }

    private void PlaceHandShape(HandShape shape)
    {
        if (_copy.FindChordTemplate(shape.TemplateId) is not { } template) return;
        var shift = _measureShift.GetValueOrDefault(MeasureOf(shape.Position));
        shape.TemplateId = _templates.Resolve(shape.TemplateId, template.Frets, shift, 0).TemplateId;
    }

    private void MarkMoved(ChartLevel level, FractionalPosition position)
    {
        if (!_moved.TryGetValue(level, out var set)) _moved[level] = set = [];
        set.Add(position);
    }

    private int MeasureOf(FractionalPosition position)
    {
        var beat = Math.Max(0, position.BeatId);
        if (_measureOfBeat.Length == 0) return beat / 4 + 1;
        return beat < _measureOfBeat.Length ? _measureOfBeat[beat] : _measureOfBeat[^1] + (beat - _measureOfBeat.Length) / 4 + 1;
    }

    private void AddOctave(FractionalPosition position, int shift, int count)
    {
        var kind = shift > 0 ? TuningConversionNoteKind.OctaveUp : TuningConversionNoteKind.OctaveDown;
        if (_reported.Add((kind, position))) _report.Add(new TuningConversionNote(kind, MeasureOf(position), position, count, Math.Abs(shift)));
    }

    private void Add(TuningConversionNoteKind kind, FractionalPosition position)
    {
        if (_reported.Add((kind, position))) _report.Add(new TuningConversionNote(kind, MeasureOf(position), position));
    }
}
