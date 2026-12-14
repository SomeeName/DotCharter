using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DotCharter.Localization;

namespace DotCharter.Presentation.Screens.Editor.InspectorV2;

/// <summary>What the note's Position section stages through the Sound view model.</summary>
public interface ISoundNoteEdits
{
    void MoveNote(int stringIndex, int fret);
}

/// <summary>The staged values one refresh of the Position section reads.</summary>
public sealed record SoundNoteValues(int StringIndex, int Fret, int? Finger, int Pick, int Length);

/// <summary>
///     The v3 design's "Position &amp; fingering" section over one note: which string, the fret and the length as
///     steppers, and the finger and the pick direction as one-row choices. Every change is staged like any other
///     edit, so the footer lists it and Undo all takes it back.
/// </summary>
public sealed partial class InspectorSoundNote : ObservableObject
{
    /// <summary>The highest fret the stepper reaches.</summary>
    public const int MaxFret = DotCharter.Core.Fretboard.FretLimits.MaxFret;

    /// <summary>The longest length the stepper reaches, in grid steps.</summary>
    public const int MaxLength = 64;

    private readonly ILocalizationService _loc;
    private readonly ISoundNoteEdits _moves;
    private readonly PendingSoundEdits _edits;
    private SoundNoteValues _values = new(-1, 0, null, 0, 0);
    private IReadOnlyList<string> _labels = [];

    [ObservableProperty] private IReadOnlyList<SoundChoice> _strings = [];
    [ObservableProperty] private string _summary = "";
    [ObservableProperty] private SoundCellGroup? _slideTo;

    public InspectorSoundNote(ILocalizationService loc, ISoundNoteEdits moves, PendingSoundEdits edits)
    {
        _loc = loc;
        _moves = moves;
        _edits = edits;
        Fingers = [new SoundChoice(-1, "–", ChooseFingerCommand), new SoundChoice(0, "T", ChooseFingerCommand),
            .. Enumerable.Range(1, 4).Select(f => new SoundChoice(f, f.ToString(System.Globalization.CultureInfo.InvariantCulture), ChooseFingerCommand))];
        Picks = [new SoundChoice(0, "–", ChoosePickCommand), new SoundChoice(1, loc["InspectorV2_Pick_Down"], ChoosePickCommand),
            new SoundChoice(2, loc["InspectorV2_Pick_Up"], ChoosePickCommand)];
    }

    public IReadOnlyList<SoundChoice> Fingers { get; }
    public IReadOnlyList<SoundChoice> Picks { get; }

    public int Fret => _values.Fret;
    public int Length => _values.Length;
    public bool CanFretDown => Fret > 0;
    public bool CanFretUp => Fret < MaxFret;
    public bool CanLengthDown => Length > 0;
    public bool CanLengthUp => Length < MaxLength;

    /// <summary>A new note: one choice per string, lowest first, as the design lists them.</summary>
    public void Load(IReadOnlyList<string> labels)
    {
        _labels = labels;
        Strings = labels.Select((label, i) => new SoundChoice(i, label, ChooseStringCommand)).ToList();
    }

    /// <summary>Reads the note's staged values; <paramref name="rows" /> lend the Technique section the note string's
    ///     slide target stepper.</summary>
    public void Refresh(PendingSoundEdits edits, IReadOnlyList<SoundStringRow> rows)
    {
        var at = Enumerable.Range(0, _labels.Count).FirstOrDefault(i => edits.Value(new PendingKey(PendingFields.Fret, i)) is not null, -1);
        int? Of(string field) => at < 0 ? null : edits.Value(new PendingKey(field, at));
        Refresh(new SoundNoteValues(at, Of(PendingFields.Fret) ?? 0, Of(PendingFields.Finger), Of(PendingFields.Pick) ?? 0,
            edits.Value(new PendingKey(PendingFields.Length)) ?? 0));
        SlideTo = rows.FirstOrDefault(r => r.Index == at)?.Cells.FirstOrDefault(g => g.Field == PendingFields.SlideTo);
    }

    /// <summary>The footer's word for a pick direction or a length; null for the fields this section does not own.</summary>
    public string? Caption(string field, int? value) => field switch
    {
        PendingFields.Pick => Picks.FirstOrDefault(p => p.Value == value)?.Caption ?? "–",
        PendingFields.Length => (value ?? 0).ToString(System.Globalization.CultureInfo.CurrentCulture),
        _ => null
    };

    private void Refresh(SoundNoteValues values)
    {
        _values = values;
        foreach (var s in Strings) s.IsSelected = s.Value == values.StringIndex;
        foreach (var f in Fingers) f.IsSelected = f.Value == (values.Finger ?? -1);
        foreach (var p in Picks) p.IsSelected = p.Value == values.Pick;
        var label = values.StringIndex >= 0 && values.StringIndex < _labels.Count ? _labels[values.StringIndex] : "";
        Summary = _loc.Format("InspectorV2_NoteSummary", label, values.Fret);
        foreach (var name in (string[])[nameof(Fret), nameof(Length), nameof(CanFretDown), nameof(CanFretUp), nameof(CanLengthDown),
                     nameof(CanLengthUp)])
        {
            OnPropertyChanged(name);
        }
    }

    [RelayCommand]
    private void ChooseString(int index)
    {
        if (index != _values.StringIndex) _moves.MoveNote(index, _values.Fret);
    }

    [RelayCommand]
    private void FretDown() => StepFret(-1);

    [RelayCommand]
    private void FretUp() => StepFret(1);

    [RelayCommand]
    private void LengthDown() => StepLength(-1);

    [RelayCommand]
    private void LengthUp() => StepLength(1);

    private void StepFret(int delta)
    {
        var fret = Math.Clamp(_values.Fret + delta, 0, MaxFret);
        if (fret != _values.Fret && _values.StringIndex >= 0) _moves.MoveNote(_values.StringIndex, fret);
    }

    private void StepLength(int delta) => _edits.Set(new PendingKey(PendingFields.Length), Math.Clamp(_values.Length + delta, 0, MaxLength));

    [RelayCommand]
    private void ChooseFinger(int finger) => OnString(PendingFields.Finger, finger < 0 ? null : finger);

    [RelayCommand]
    private void ChoosePick(int pick) => OnString(PendingFields.Pick, pick);

    private void OnString(string field, int? value)
    {
        if (_values.StringIndex >= 0) _edits.Set(new PendingKey(field, _values.StringIndex), value);
    }
}
