using System.Globalization;
using DotCharter.Presentation.Screens.Editor.InspectorV2;
using DotCharter.UI.ViewModels.Panels;

namespace DotCharter.UI.ViewModels.Editor.Inspector;

/// <summary>
///     Inspector v2's view of the chart: the selected note or chord as a <see cref="SoundSnapshot" />, and
///     Apply through the Inspector's existing edit paths, never a new one. A note's string, fret, finger,
///     mute, legato and dense-table techniques and a chord's per-string techniques stage into <see cref="InspectorStagedEdits" />
///     and are written by its <c>ApplyAll</c>; a chord's frets, fingers and ghosts go into the Shape page's grip
///     draft and are written by its Save, as a board click there would, with the techniques in the same undo step.
///     Next is the sound queue's.
/// </summary>
public sealed class InspectorSoundSource : IInspectorSoundSource, IDisposable
{
    private readonly ChartEditorViewModel _editor;
    private readonly IHistoryService _history;
    private readonly InspectorStagedEdits _staged;
    private readonly GripInspectorViewModel _grip;
    private readonly SoundQueueViewModel _queue;
    private SoundSnapshot? _current;
    private string? _name;

    public InspectorSoundSource(ChartEditorViewModel editor, IHistoryService history, InspectorStagedEdits staged,
        GripInspectorViewModel grip, SoundQueueViewModel queue)
    {
        _editor = editor;
        _history = history;
        _staged = staged;
        _grip = grip;
        _queue = queue;
        _editor.Selection.SelectionChanged += OnChartChanged;
        _history.HistoryChanged += OnChartChanged;
        _staged.BendsChanged += OnBendsChanged;
        _staged.ApplyStepChanged += OnChartChanged;
    }

    public event Action? Changed;

    public SoundSnapshot Current => _current ??= Read();

    /// <summary>The editor setting "Stage Inspector edits until Apply" (off by default: each edit is written at once).</summary>
    public bool StagesEdits => _staged.ApplyStep;

    /// <summary>Shows the Issues area; the Inspector sets it.</summary>
    public Action? OpenIssues { get; set; }

    public void ShowDetails() => OpenIssues?.Invoke();

    public void StageName(string name) => _name = name;

    public event Action? BendsStaged;

    public IReadOnlyList<int> StagedBendStrings => _staged.BendStrings;

    public void DiscardBend(int stringIndex) => _staged.DiscardBend(stringIndex);

    public void PickString(int stringIndex) => _staged.PickString(stringIndex);

    /// <summary>A v3 layout is on screen: a curve drawn in its Bends section waits for its Apply like every other edit.</summary>
    public bool HoldsDrafts
    {
        get => _staged.HoldsBends;
        set => _staged.HoldsBends = value;
    }

    private void OnBendsChanged() => BendsStaged?.Invoke();

    public void Dispose()
    {
        _editor.Selection.SelectionChanged -= OnChartChanged;
        _history.HistoryChanged -= OnChartChanged;
        _staged.BendsChanged -= OnBendsChanged;
        _staged.ApplyStepChanged -= OnChartChanged;
    }

    public bool Apply(IReadOnlyList<PendingEdit> edits) => Apply(edits, ChordApplyRung.ThisChord);

    public bool ApplyToEveryUse(IReadOnlyList<PendingEdit> edits) => Apply(edits, ChordApplyRung.EveryUse);

    /// <summary>Writes on the rung v3 chose (this chord, or every use of its shape), never the one the Classic Inspector
    ///     last showed; the Classic choice is put back afterwards.</summary>
    private bool Apply(IReadOnlyList<PendingEdit> edits, ChordApplyRung rung)
    {
        var classic = _grip.ScopeIndex;
        _grip.ScopeIndex = GripInspectorViewModel.ScopeOf(rung);
        try
        {
            return Write(edits);
        }
        finally
        {
            _grip.ScopeIndex = classic;
        }
    }

    private bool Write(IReadOnlyList<PendingEdit> edits)
    {
        var selection = _editor.Selection;
        if (selection.SelectedNotes.Count + selection.SelectedChords.Count > 1 && edits.Count > 0) return ApplyToSeveral(edits);
        if (selection.SelectedNotes.Count + selection.SelectedChords.Count == 0 && Current.IsHandShape)
        {
            var saved = StageGrip(edits) && _grip.SaveFingeringWith(null);
            _current = null;
            return saved;
        }
        if (selection.SelectedNotes.Count + selection.SelectedChords.Count != 1 || edits.Count == 0) return false;
        var wrote = false;
        var anchor = MoveAnchor(edits, selection.SelectedNotes.FirstOrDefault()?.Position ?? selection.SelectedChords.First().Position);
        if (selection.SelectedNotes.FirstOrDefault() is { } note)
        {
            StageNote(note, edits);
            if (edits.FirstOrDefault(e => e.Key.Field == PendingFields.Length) is { Value: { } steps }) _staged.StageLength(steps);
            wrote = Join(anchor, _staged.HasAnyDraft ? _staged.TakeAll() : null) is { } action && _history.Do(action);
        }
        else
        {
            // Pass other and accent are the whole chord's: their per-string edits land on the chord.
            foreach (var e in edits.Where(e => IsTechnique(e.Key.Field)))
                _staged.StageTechnique(new StagedKey(Field(e.Key.Field), e.Key.Field is PendingFields.PassOther or PendingFields.Accent ? null : e.Key.StringIndex), ValueOf(e));
            // One Apply is one undo step: the anchor and the techniques ride along with the grip save when there is one.
            var first = Join(anchor, _staged.HasAnyDraft ? _staged.TakeAll() : null);
            wrote = StageGrip(edits) ? _grip.SaveFingeringWith(first) : first is not null && _history.Do(first);
        }
        _current = null;
        return wrote;
    }

    /// <summary>Several sounds: the Move steps first (each the keyboard's step, so each its own undo step), then every
    ///     Set on all value as ONE undo step through the Selection page.</summary>
    private bool ApplyToSeveral(IReadOnlyList<PendingEdit> edits)
    {
        int? Of(string field) => edits.FirstOrDefault(e => e.Key.Field == field)?.Value;
        var wrote = false;
        if (Of(PendingFields.MoveFret) is { } fret and not 0) wrote |= _staged.ApplyMove(BulkMove.Fret, fret);
        for (var i = 0; i < Math.Abs(Of(PendingFields.MoveString) ?? 0); i++) wrote |= _staged.ApplyMove(BulkMove.String, Math.Sign(Of(PendingFields.MoveString)!.Value));
        if (Of(PendingFields.MoveLength) is { } length and not 0) wrote |= _staged.ApplyMove(BulkMove.Sustain, length);
        var flags = AllFlags.Where(f => Of(f.Field) is not null).ToDictionary(f => f.Flag, f => Of(f.Field) == 1);
        var draft = new BulkDraft
        {
            Mute = Of(PendingFields.AllMute) is { } mute ? (MuteType)mute : null,
            Strum = Of(PendingFields.AllStrum) is { } strum ? (PickDirectionType)strum : null,
            Legato = Of(PendingFields.AllLegato) is { } legato ? (HopoType)legato : null,
            Harmonic = Of(PendingFields.AllHarmonic) is { } harmonic ? (HarmonicType)harmonic : null,
            Slide = Of(PendingFields.AllSlide) == 0 ? 0 : null,
            UnpitchedSlide = Of(PendingFields.AllSlide) is { } kind and > 0 ? kind == 2 : null,
            Flags = flags
        };
        _current = null;
        if (draft.IsEmpty) return wrote;
        _staged.BulkSource = (BulkSource)(edits.FirstOrDefault(e => e.Key.Field == PendingFields.AllTarget)?.Value ?? 0);
        _staged.StageBulk(draft);
        return (_staged.TakeAll() is { } action && _history.Do(action)) || wrote;
    }

    private static readonly (string Field, BulkFlag Flag)[] AllFlags =
    [
        (PendingFields.AllAccent, BulkFlag.Accent), (PendingFields.AllTremolo, BulkFlag.Tremolo), (PendingFields.AllVibrato, BulkFlag.Vibrato),
        (PendingFields.AllLinkNext, BulkFlag.LinkNext), (PendingFields.AllPassOther, BulkFlag.PassOtherNotes), (PendingFields.AllIgnore, BulkFlag.Ignore)
    ];

    /// <summary>What several selected sounds hold: how many notes and chords, the first one's place, how many bend.</summary>
    private SoundSelection Several(int strings)
    {
        var selection = _editor.Selection;
        var beats = _editor.ActiveProject?.Beats ?? [];
        // The first sound in time; on a chord, its lowest string.
        var firstChord = selection.SelectedChords.Where(c => c.ChordNotes.Count > 0).MinBy(c => c.Position);
        var firstNote = selection.SelectedNotes.MinBy(n => n.Position);
        var useChord = firstChord is not null && (firstNote is null || firstChord.Position < firstNote.Position);
        var low = useChord ? firstChord!.ChordNotes.MinBy(n => n.StringIndex)! : null;
        var (stringIndex, fret, ms) = useChord ? (low!.StringIndex, low.Fret, firstChord!.GetTimeMs(beats))
            : firstNote is { } n0 ? (n0.StringIndex, n0.Fret, n0.GetTimeMs(beats)) : (strings, 0, 0.0);
        var time = TimeSpan.FromMilliseconds(Math.Max(0, ms));
        var bends = selection.SelectedNotes.Count(n => n.BendValues.Count > 0) + selection.SelectedChords.Count(c => c.ChordNotes.Any(n => n.BendValues.Count > 0));
        return new SoundSelection(selection.SelectedNotes.Count, selection.SelectedChords.Count, strings - stringIndex, fret,
            string.Create(CultureInfo.InvariantCulture, $"{(int)time.TotalMinutes}:{time.Seconds:00}.{time.Milliseconds / 10:00}"), bends)
        {
            Findings = _queue.FindingsOn(selection.SelectedNotes.Cast<ITimedElement>().Concat(selection.SelectedChords))
        };
    }

    public void Step(int delta)
    {
        if (delta >= 0) _queue.NextMatch();
        else _queue.PreviousMatch();
    }

    /// <summary>A staged "Move anchor": the anchor in force at <paramref name="at" /> moved to the new fret.</summary>
    private IChartAction? MoveAnchor(IReadOnlyList<PendingEdit> edits, FractionalPosition at)
    {
        if (edits.FirstOrDefault(e => e.Key.Field == PendingFields.Anchor) is not { Value: { } fret }) return null;
        if (_editor.ActiveLevel is not { } level || FretAnchorLookup.InEffectAt(level.Anchors, at) is not { } anchor) return null;
        var moved = anchor.Clone();
        moved.Fret = fret;
        return new MutateAnchorsAction(level.Anchors, [anchor], [anchor.Clone()], [moved]);
    }

    private static IChartAction? Join(IChartAction? first, IChartAction? second) =>
        first is null ? second : second is null ? first : new CompositeAction([first, second]);

    private void StageNote(GuitarNote note, IReadOnlyList<PendingEdit> edits)
    {
        var placed = edits.Where(e => e.Key.Field == PendingFields.Fret && e.Value is not null).ToList();
        if (placed.Count > 0)
        {
            var target = placed[^1];
            _staged.StagePlacement(new PlacementDraft { StringIndex = target.Key.StringIndex, Fret = target.Value });
        }
        var at = placed.Count > 0 ? placed[^1].Key.StringIndex : note.StringIndex;
        foreach (var e in edits.Where(e => e.Key.Field is not (PendingFields.Fret or PendingFields.Bend) && e.Key.StringIndex == at))
            _staged.StageTechnique(new StagedKey(Field(e.Key.Field)), e.Key.Field == PendingFields.Finger ? e.Value ?? -1 : ValueOf(e));
    }

    /// <summary>Puts the chord's fret, finger and ghost edits into the grip's draft; false when there are none
    /// or the grip cannot save them.</summary>
    private bool StageGrip(IReadOnlyList<PendingEdit> edits)
    {
        var grip = edits.Where(e => e.Key is { Field: PendingFields.Fret or PendingFields.Finger or PendingFields.Ghost, StringIndex: not null }).ToList();
        var options = edits.Where(e => e.Key.Field is PendingFields.Arpeggio or PendingFields.DoubleStop or PendingFields.Name).ToList();
        if (grip.Count == 0 && options.Count == 0) return false;
        // The grip idles while another Classic section shows; make it read this chord first.
        _grip.SyncForEdit();
        foreach (var e in options)
        {
            if (e.Key.Field == PendingFields.Arpeggio) _grip.Arpeggio = e.Value == 1;
            else if (e.Key.Field == PendingFields.DoubleStop) _grip.DoubleStop = e.Value == 1;
            else if (_name is { } name) _grip.ChordNameText = name;
        }
        _name = null;
        foreach (var e in grip.Where(e => e.Key.Field == PendingFields.Fret)) _grip.SetBoardString(e.Key.StringIndex!.Value, e.Value);
        foreach (var e in grip.Where(e => e.Key.Field == PendingFields.Finger)) _grip.SetFinger(e.Key.StringIndex!.Value, e.Value ?? -1);
        foreach (var e in grip.Where(e => e.Key.Field == PendingFields.Ghost)) _grip.SetGhost(e.Key.StringIndex!.Value, e.Value == 1);
        return _grip.SaveFingeringCommand.CanExecute(null);
    }

    private static bool IsTechnique(string field) => field is not (PendingFields.Fret or PendingFields.Finger or PendingFields.Ghost
        or PendingFields.Bend or PendingFields.Anchor or PendingFields.Length or PendingFields.Arpeggio or PendingFields.DoubleStop or PendingFields.Name);

    /// <summary>The value to stage: a slide target stays null for "no slide", every other field reads null as off.</summary>
    private static int? ValueOf(PendingEdit e) => e.Key.Field == PendingFields.SlideTo ? e.Value : e.Value ?? 0;

    private static TechniqueField Field(string field) => field switch
    {
        PendingFields.Mute => TechniqueField.Mute,
        PendingFields.Legato => TechniqueField.Hopo,
        PendingFields.Harmonic => TechniqueField.Harmonic,
        PendingFields.PopSlap => TechniqueField.BassPicking,
        PendingFields.Accent => TechniqueField.Accent,
        PendingFields.Tremolo => TechniqueField.Tremolo,
        PendingFields.Vibrato => TechniqueField.Vibrato,
        PendingFields.LinkNext => TechniqueField.LinkNext,
        PendingFields.SlideTo => TechniqueField.SlideTo,
        PendingFields.Slide => TechniqueField.UnpitchedSlide,
        PendingFields.PassOther => TechniqueField.PassOtherNotes,
        PendingFields.Ignore => TechniqueField.Ignore,
        PendingFields.Pick => TechniqueField.PickDirection,
        _ => TechniqueField.Finger
    };

    private void OnChartChanged() => OnChartChanged(null, EventArgs.Empty);

    private void OnChartChanged(object? sender, EventArgs e)
    {
        _current = null;
        Changed?.Invoke();
    }

    private SoundSnapshot Read()
    {
        var arrangement = _editor.ActiveArrangement;
        var selection = _editor.Selection;
        var count = selection.SelectedNotes.Count + selection.SelectedChords.Count;
        if (arrangement == null) return SoundSnapshot.Nothing;
        var colors = StringColorLayout.Of(arrangement);
        if (count == 0) return HandShapeOnly(arrangement, colors) ?? SoundSnapshot.Nothing;
        if (count > 1) return new SoundSnapshot(SoundKind.Multi, [], colors) { Count = count, Selection = Several(arrangement.Tuning.Length) };
        var labels = TuningDisplayNames.For(arrangement)?.ToList() ?? [];
        var beats = _editor.ActiveProject?.Beats ?? [];
        string Label(int i) => i < labels.Count ? labels[i] : (i + 1).ToString(CultureInfo.InvariantCulture);
        var strings = Enumerable.Range(0, arrangement.Tuning.Length).Select(i => new SoundString(Label(i), null)).ToList();
        if (selection.SelectedNotes.FirstOrDefault() is { } note)
        {
            if (note.StringIndex >= 0 && note.StringIndex < strings.Count)
            {
                var read = Read(strings[note.StringIndex].Label, note, note.LeftHandFinger < 0 ? null : note.LeftHandFinger, note.PassOtherNotes, note.Ignore, note.Accent);
                strings[note.StringIndex] = read with { More = read.Techniques with { Pick = (int)note.PickDirection } };
            }
            // The head names the note by its pitch ("A#3"), as the design's "Note A#3".
            var pitch = SoundingPitch.NameFor(arrangement, note.StringIndex, note.Fret) ?? "";
            return Snapshot(SoundKind.Note, strings, colors, pitch, note.Position, note.GetTimeMs(beats)) with { Length = _staged.GridStepsOf(note.Sustain) };
        }
        var chord = selection.SelectedChords[0];
        var template = arrangement.FindChordTemplate(chord.TemplateId);
        // A ghost string belongs to the hand shape over the chord (its grip), as the grip page shows it.
        var shape = _editor.ActiveLevel?.HandShapes.FirstOrDefault(h => h.Covers(chord.Position));
        var grip = shape is null ? null : arrangement.FindChordTemplate(shape.TemplateId);
        bool Ghost(int i) => shape is not null && grip is not null ? shape.IsGhost(grip, i) : template?.IsGhost(i) == true;
        foreach (var n in chord.ChordNotes.Where(n => n.StringIndex >= 0 && n.StringIndex < strings.Count))
        {
            var finger = template?.GetFinger(n.StringIndex) ?? -1;
            strings[n.StringIndex] = Read(strings[n.StringIndex].Label, n, finger < 0 ? null : finger, chord.PassOtherNotes, n.Ignore, chord.Accent) with { Ghost = Ghost(n.StringIndex) };
        }
        var uses = _editor.ActiveLevel?.Chords.Count(c => c.TemplateId == chord.TemplateId) ?? 1;
        return Snapshot(SoundKind.Chord, strings, colors, template?.Name ?? "", chord.Position, chord.GetTimeMs(beats)) with
        {
            Uses = uses,
            Arpeggio = template?.IsArpeggio ?? false,
            DoubleStop = template?.NopInRs ?? false
        };
    }

    /// <summary>A hand shape selected on its own, read as a chord on its template: the grip page's fingers, ghosts and frets.</summary>
    private SoundSnapshot? HandShapeOnly(Arrangement arrangement, StringColorLayout colors)
    {
        var level = _editor.ActiveLevel;
        var shape = level == null ? null : _editor.Selection.SelectedHandShapes.FirstOrDefault(level.HandShapes.Contains);
        if (shape is null || arrangement.FindChordTemplate(shape.TemplateId) is not { } template) return null;
        var labels = TuningDisplayNames.For(arrangement)?.ToList() ?? [];
        var strings = Enumerable.Range(0, arrangement.Tuning.Length)
            .Select(i => new SoundString(i < labels.Count ? labels[i] : (i + 1).ToString(CultureInfo.InvariantCulture), null)).ToList();
        foreach (var (index, fret) in template.Frets.Where(f => f.Key >= 0 && f.Key < strings.Count))
            strings[index] = strings[index] with { Fret = fret, Finger = template.GetFinger(index) is var f and >= 0 ? f : null, Ghost = shape.IsGhost(template, index) };
        var beats = _editor.ActiveProject?.Beats ?? [];
        return Snapshot(SoundKind.Chord, strings, colors, template.Name, shape.Position, shape.GetTimeMs(beats)) with
        {
            IsHandShape = true,
            Uses = level!.HandShapes.Count(h => h.TemplateId == shape.TemplateId),
            Arpeggio = template.IsArpeggio,
            DoubleStop = template.NopInRs
        };
    }

    private SoundSnapshot Snapshot(SoundKind kind, List<SoundString> strings, StringColorLayout colors, string name,
        FractionalPosition at, double ms)
    {
        var anchor = _editor.ActiveLevel is { } level ? FretAnchorLookup.InEffectAt(level.Anchors, at) : null;
        var time = TimeSpan.FromMilliseconds(Math.Max(0, ms));
        return new SoundSnapshot(kind, strings, colors)
        {
            Name = name,
            Time = string.Create(CultureInfo.InvariantCulture, $"{(int)time.TotalMinutes}:{time.Seconds:00}.{time.Milliseconds / 10:00}"),
            AnchorFret = anchor?.Fret,
            AnchorWidth = anchor?.Width ?? 4,
            Position = _queue.PositionLabel,
            Pitch = (s, fret) => SoundingPitch.NameFor(_editor.ActiveArrangement, s, fret) ?? "–",
            IsBass = _editor.ActiveArrangement is { } arrangement && ArrangementInstrument.IsBassPart(arrangement)
        };
    }

    /// <summary>One played string with every technique the v2 layouts show; a chord's accent and pass other are the whole chord's.</summary>
    private static SoundString Read(string label, IGuitarSound s, int? finger, bool passOther, bool ignore, bool accent) =>
        new(label, s.Fret, finger, (int)s.Mute, (int)s.Hopo, More:
            new SoundTechniques
            {
                Harmonic = (int)s.Harmonic, PopSlap = (int)s.BassPicking, Accent = accent, Tremolo = s.Tremolo, Vibrato = s.Vibrato,
                LinkNext = s.LinkNext, SlideTo = s.SlideTo is > 0 ? s.SlideTo : null, Slide = s.UnpitchedSlide, PassOther = passOther, Ignore = ignore,
                Bend = s.BendValues.Any(v => v.Step > 0)
            });
}
