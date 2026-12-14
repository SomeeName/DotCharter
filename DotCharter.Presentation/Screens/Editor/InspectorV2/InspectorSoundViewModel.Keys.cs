using CommunityToolkit.Mvvm.Input;
using DotCharter.Core.Domain.Guitar;
using DotCharter.Core.Fretboard;

namespace DotCharter.Presentation.Screens.Editor.InspectorV2;

/// <summary>
///     The edits a click, a key or a cell stages, and the keyboard shortcuts of the prototype. The cells are the
///     dense table of layouts C and D: one row per string with every technique as a column of icon buttons, and
///     D's whole-sound panel that sets a technique on the picked string or on every played one.
/// </summary>
public sealed partial class InspectorSoundViewModel
{
    private static readonly TimeSpan JoinDigits = TimeSpan.FromMilliseconds(800);
    private int? _typed;
    private DateTimeOffset _typedAt;
    private int _shapeCursor;
    private bool _fingerNext;
    private SoundDenseTable? _dense;

    /// <summary>Handles one key; false when the Sound view does not use it, so the app can.</summary>
    public bool HandleKey(SoundKey key, int digit = 0, bool ctrl = false, bool shift = false)
    {
        if (!HasSound) return false;
        var count = _sound.Strings.Count;
        if (key != SoundKey.Digit) _atOnce.EndTyping();
        switch (key)
        {
            case SoundKey.Up:
                Focus(Math.Min(count - 1, FocusString + 1), -1);
                return true;
            case SoundKey.Down:
                Focus(Math.Max(AllStrings, FocusString - 1), -1);
                return true;
            case SoundKey.Left or SoundKey.Right:
                return Nudge(key == SoundKey.Right ? 1 : -1);
            case SoundKey.Digit:
                return TypeDigit(digit);
            case SoundKey.X:
                return TypeMuted();
            case SoundKey.F:
                _fingerNext = true;
                return true;
            case SoundKey.T when _fingerNext:
                return SetFinger(0);
            case SoundKey.M:
                return CycleMute();
            case SoundKey.H or SoundKey.P or SoundKey.T:
                return ToggleLegato(key switch { SoundKey.H => HopoType.HammerOn, SoundKey.P => HopoType.PullOff, _ => HopoType.Tap });
            case SoundKey.Enter:
                ApplyAndStep(!ctrl, everyUse: shift);
                return true;
            case SoundKey.Escape when HasPending:
                Edits.RevertAll();
                return true;
            case SoundKey.Help:
                ShowsKeys = !ShowsKeys;
                return true;
            default:
                return false;
        }
    }

    private void ResetTyping()
    {
        _atOnce.Stop();
        _typed = null;
        _shapeCursor = 0;
        _fingerNext = false;
    }

    private int TechniqueString() => FocusString >= 0 ? FocusString : IsNote ? NoteString() : -1;

    private bool TypeDigit(int digit)
    {
        if (_fingerNext) return SetFinger(digit == 0 ? null : Math.Clamp(digit, 1, 4));
        var now = _clock.GetUtcNow();
        if (FocusString == AllStrings) return TypeShape(digit);
        var fret = _typed is { } first && now - _typedAt <= JoinDigits && first * 10 + digit <= FretLimits.MaxFret ? first * 10 + digit : digit;
        _typed = fret < 10 ? fret : null;
        _typedAt = now;
        _atOnce.Digit(fret * 10 <= FretLimits.MaxFret, () => SetFretOn(FocusString, fret));
        return true;
    }

    private bool TypeMuted()
    {
        if (FocusString == AllStrings) return TypeShape(null);
        if (!IsChord) return false;
        PlaceFret(FocusString, null);
        return true;
    }

    private bool TypeShape(int? fret)
    {
        if (!IsChord) return false;
        if (_shapeCursor >= _sound.Strings.Count) _shapeCursor = 0;
        PlaceFret(_shapeCursor++, fret);
        return true;
    }

    private bool Nudge(int delta)
    {
        if (FocusString < 0) return false;
        var from = FretOf(FocusString) ?? Math.Max(0, FocusFret);
        SetFretOn(FocusString, Math.Clamp(from + delta, 0, FretLimits.MaxFret));
        return true;
    }

    private void SetFretOn(int stringIndex, int fret)
    {
        FocusFret = fret;
        if (IsNote) MoveNote(stringIndex, fret);
        else PlaceFret(stringIndex, fret);
    }

    private bool SetFinger(int? finger)
    {
        _fingerNext = false;
        if (FocusString < 0 || FretOf(FocusString) is not > 0) return true;
        Edits.Set(new PendingKey(PendingFields.Finger, FocusString), finger);
        return true;
    }

    private bool CycleMute()
    {
        var picked = TechniqueString();
        if (picked < 0) return false;
        var next = (MuteType)(Value(PendingFields.Mute, picked) ?? 0) switch { MuteType.None => MuteType.Palm, MuteType.Palm => MuteType.Full, _ => MuteType.None };
        SetOnPicked(PendingFields.Mute, (int)next);
        return true;
    }

    private bool ToggleLegato(HopoType type)
    {
        var picked = TechniqueString();
        if (picked < 0) return false;
        SetOnPicked(PendingFields.Legato, Value(PendingFields.Legato, picked) == (int)type ? 0 : (int)type);
        return true;
    }

    private void SetOnPicked(string field, int value)
    {
        var picked = TechniqueString();
        if (picked >= 0) Edits.Set(new PendingKey(field, picked), value);
    }

    private void MoveNote(int stringIndex, int fret)
    {
        var from = NoteString();
        var moves = new List<(PendingKey, int?)> { (new PendingKey(PendingFields.Fret, stringIndex), fret) };
        if (from >= 0 && from != stringIndex)
        {
            moves.Add((new PendingKey(PendingFields.Fret, from), null));
            foreach (var field in (string[])[PendingFields.Finger, PendingFields.Pick, .. SoundDenseTable.Fields])
            {
                moves.Add((new PendingKey(field, stringIndex), Value(field, from)));
                moves.Add((new PendingKey(field, from), Edits.Base(new PendingKey(field, from))));
            }
        }
        Edits.Set(moves.ToArray());
    }

    void ISoundNoteEdits.MoveNote(int stringIndex, int fret)
    {
        FocusString = stringIndex;
        FocusFret = fret;
        MoveNote(stringIndex, fret);
    }

    private void PlaceFret(int stringIndex, int? fret)
    {
        var fingerKey = new PendingKey(PendingFields.Finger, stringIndex);
        var keep = FretOf(stringIndex) == fret && Value(PendingFields.Finger, stringIndex) is not null;
        var frets = Frets();
        frets[stringIndex] = fret;
        var played = frets.Where(f => f is > 0).Select(f => f!.Value).ToList();
        var anchor = _sound.AnchorFret ?? (played.Count > 0 ? played.Min() : 1);
        var fingers = Enumerable.Range(0, frets.Length).Select(i => Value(PendingFields.Finger, i)).ToArray();
        var finger = keep ? Value(PendingFields.Finger, stringIndex) : ChordFingerSuggestion.For(frets, fingers, stringIndex, anchor);
        Edits.Set((new PendingKey(PendingFields.Fret, stringIndex), fret), (fingerKey, finger));
    }

    /// <summary>The dense table of layouts C and D and D's whole-sound panel, built per sound.</summary>
    private SoundDenseTable Dense => _dense ??= new SoundDenseTable(_loc, SetCellCommand);

    public IReadOnlyList<SoundColumn> DenseColumns => Dense.Columns;

    public IReadOnlyList<SoundCellGroup> WholeGroups => Dense.WholeGroups;

    public IReadOnlyList<SoundCellGroup> WholeFlags => Dense.WholeFlags;

    public string TechniqueScope => SoundHeadText.TechniqueScope(_sound, _loc, FocusString, FocusString >= 0 && FretOf(FocusString) is not null);

    public IReadOnlyList<SoundColumn> Legend => Dense.Legend;

    public bool IsBass => _sound.IsBass;

    /// <summary>A cell button: set a value on its string (or the picked / every played string), toggle a flag, or step a fret.</summary>
    [RelayCommand]
    private void SetCell(SoundCellPick pick)
    {
        if (!HasSound) return;
        if (pick.Field == PendingFields.Fret && pick.StringIndex is { } stepped)
        {
            StepFret(stepped, pick.Value);
            return;
        }
        if (pick.Field == PendingFields.SlideTo && pick.StringIndex is { } sliding)
        {
            StepSlide(sliding, pick.Value);
            return;
        }
        // Pass other belongs to the whole chord: one string's cell sets it on every string, so the rows stay equal.
        var targets = pick.Field == PendingFields.PassOther && IsChord ? Enumerable.Range(0, _sound.Strings.Count).ToList()
            : pick.StringIndex is { } one ? [one] : WholeTargets();
        if (targets.Count == 0) return;
        var allOn = targets.All(i => Value(pick.Field, i) == pick.Value);
        int? value = SoundDenseTable.IsFlag(pick.Field) ? allOn ? 0 : 1 : pick.Field == PendingFields.Finger && pick.Value < 0 ? null : pick.Value;
        if (pick.StringIndex is { } picked) Focus(picked, FretOf(picked) ?? -1);
        Edits.Set(targets.Select(i => (new PendingKey(pick.Field, i), value)).ToArray());
    }

    private void StepFret(int stringIndex, int delta)
    {
        var from = FretOf(stringIndex);
        if (IsNote)
        {
            MoveNote(stringIndex, Math.Clamp((from ?? 0) + delta, 0, FretLimits.MaxFret));
            return;
        }
        int? next = from is not { } f ? delta > 0 ? 0 : null : f + delta < 0 ? null : Math.Min(f + delta, FretLimits.MaxFret);
        Focus(stringIndex, next ?? -1);
        PlaceFret(stringIndex, next);
    }

    /// <summary>Steps a string's slide target: from none, + starts one fret above the string's fret; − below fret 1 is none again.</summary>
    private void StepSlide(int stringIndex, int delta)
    {
        var from = Value(PendingFields.SlideTo, stringIndex);
        int? next = from is not > 0 ? delta > 0 ? Math.Min((FretOf(stringIndex) ?? 0) + 1, SoundDenseTable.MaxSlideFret) : null
            : from.Value + delta < 1 ? null : Math.Min(from.Value + delta, SoundDenseTable.MaxSlideFret);
        Focus(stringIndex, FretOf(stringIndex) ?? -1);
        Edits.Set((new PendingKey(PendingFields.SlideTo, stringIndex), next));
    }

    private List<int> WholeTargets()
    {
        var picked = TechniqueString();
        return picked >= 0 ? [picked] : Enumerable.Range(0, _sound.Strings.Count).Where(i => FretOf(i) is not null).ToList();
    }

    private void BuildDense()
    {
        Dense.Build(Strings, _sound.Strings.Select(s => s.Label).ToList(), IsBass, dots: !IsNote);
        foreach (var name in (string[])[nameof(DenseColumns), nameof(WholeGroups), nameof(WholeFlags), nameof(Legend), nameof(IsBass)]) OnPropertyChanged(name);
    }

    private void RefreshDense()
    {
        var noteString = IsNote ? NoteString() : -1;
        foreach (var row in Strings) row.IsShown = !IsNote || row.Index == noteString;
        Dense.Refresh(Strings, Value, WholeTargets());
        OnPropertyChanged(nameof(TechniqueScope));
    }

    private static readonly PendingKey AnchorKey = new(PendingFields.Anchor, null);
    /// <summary>The anchor fret the findings check against: a staged "Move anchor" or the chart's.</summary>
    private int? AnchorNow => Edits.Value(AnchorKey) ?? _sound.AnchorFret;

    /// <summary>Stages a finding's fix like any other edit, so the footer lists it and Undo all takes it back;
    ///     Details shows the finding in the Issues area.</summary>
    void ISoundShapeEdits.ApplyFix(SoundFix fix)
    {
        if (SoundFindings.EditsOf(fix, Frets(), AnchorNow ?? 1) is { } edits) Edits.Set(edits);
        else _source.ShowDetails();
    }
}
