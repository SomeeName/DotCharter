using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DotCharter.Localization;

namespace DotCharter.Presentation.Screens.Editor.InspectorV2;

/// <summary>What a selection of several sounds holds, for the Selection section.</summary>
public sealed record SoundSelection(int Notes, int Chords, int FirstString, int FirstFret, string FirstTime, int WithBends)
{
    /// <summary>How many findings the selected sounds carry.</summary>
    public int Findings { get; init; }
}

/// <summary>One labelled row of choices ("Mute: Keep Off Palm Fret-hand").</summary>
public sealed record SoundChoiceRow(string Field, string Caption, IReadOnlyList<SoundChoice> Choices);

/// <summary>
///     The v3 design's sections over several sounds: Move (fret, string and length steps), Set on all (a value per
///     technique, or Keep) and Selection (what is picked). Every step and value is staged like any other edit, so
///     the footer lists it and Undo all takes it back; "Keep" is no edit at all.
/// </summary>
public sealed partial class InspectorSoundMulti : ObservableObject
{
    private const int Keep = -1;

    private static readonly (string Field, string Key)[] FlagFields =
    [
        (PendingFields.AllAccent, "InspectorV2_Field_Accent"), (PendingFields.AllTremolo, "InspectorV2_Field_Tremolo"),
        (PendingFields.AllVibrato, "InspectorV2_Field_Vibrato"), (PendingFields.AllLinkNext, "InspectorV2_Field_LinkNext"),
        (PendingFields.AllPassOther, "InspectorV2_Field_PassOther"), (PendingFields.AllIgnore, "InspectorV2_Field_Ignore")
    ];

    private readonly ILocalizationService _loc;
    private readonly PendingSoundEdits _edits;
    private SoundSelection _selection = new(0, 0, 0, 0, "", 0);

    [ObservableProperty] private string _moveSummary = "";
    [ObservableProperty] private string _setAllSummary = "";

    public InspectorSoundMulti(ILocalizationService loc, PendingSoundEdits edits)
    {
        _loc = loc;
        _edits = edits;
        Target = Row(PendingFields.AllTarget, "InspectorV2_All_Target", false, ("InspectorV2_All_NotesAndChords", 0), ("InspectorV2_All_Notes", 1),
            ("InspectorV2_All_Chords", 2));
        Techniques =
        [
            Row(PendingFields.AllMute, "InspectorV2_Field_Mute", true, ("InspectorV2_Mute_Off", 0), ("InspectorV2_Mute_Palm", 2), ("InspectorV2_Mute_FretHand", 1)),
            Row(PendingFields.AllStrum, "InspectorV2_All_Strum", true, ("InspectorV2_All_None", 0), ("InspectorV2_Pick_Down", 1), ("InspectorV2_Pick_Up", 2)),
            Row(PendingFields.AllLegato, "InspectorV2_All_Legato", true, ("InspectorV2_Legato_Off", 0), ("InspectorV2_Legato_Hammer", 1),
                ("InspectorV2_Legato_Pull", 2), ("InspectorV2_Legato_Tap", 3)),
            Row(PendingFields.AllHarmonic, "InspectorV2_Field_Harmonic", true, ("InspectorV2_Mute_Off", 0), ("InspectorV2_Harmonic_Natural", 1),
                ("InspectorV2_Harmonic_Pinch", 2)),
            // Off removes every slide; Pitched and Unpitched set the kind of the slides already there.
            Row(PendingFields.AllSlide, "InspectorV2_Field_Slide", true, ("InspectorV2_Mute_Off", 0), ("InspectorV3_Slide_Pitched", 1),
                ("InspectorV3_Slide_Unpitched", 2))
        ];
        Flags = FlagFields.Select(f => Row(f.Field, f.Key, true, ("+", 1), ("−", 0))).ToList();
        edits.Changed += Refresh;
    }

    public SoundChoiceRow Target { get; }
    public IReadOnlyList<SoundChoiceRow> Techniques { get; }
    public IReadOnlyList<SoundChoiceRow> Flags { get; }

    public string SetAllTitle => _loc.Format("InspectorV2_All_Title", _selection.Notes + _selection.Chords);
    public string SoundsText => _loc.Format("InspectorV2_Sel_Counts", _selection.Notes, _selection.Chords);
    public string FirstText => _loc.Format("InspectorV2_Sel_First", _selection.FirstString, _selection.FirstFret, _selection.FirstTime);

    public bool HasFindings => _selection.Findings > 0;

    /// <summary>The head's pill ("2 findings").</summary>
    public string FindingsPill => _loc.Plural("InspectorV2_Findings_One", "InspectorV2_Findings_Many", _selection.Findings);

    /// <summary>The Selection section's Findings row ("2 warnings").</summary>
    public string FindingsText => _loc.Plural("InspectorV3_Sel_WarningsOne", "InspectorV3_Sel_Warnings", _selection.Findings);

    public string BendsText => _selection.WithBends == 0
        ? _loc.Format("InspectorV2_Sel_NoBends", _selection.Notes + _selection.Chords)
        : _loc.Format("InspectorV2_Sel_Bends", _selection.WithBends, _selection.Notes + _selection.Chords);

    /// <summary>A new selection: what it holds, and the base of every staged key (no step, nothing set, both targets).</summary>
    public IEnumerable<KeyValuePair<PendingKey, int?>> Load(SoundSnapshot sound)
    {
        _selection = sound.Selection ?? new SoundSelection(0, 0, 0, 0, "", 0);
        foreach (var name in (string[])[nameof(SetAllTitle), nameof(SoundsText), nameof(FirstText), nameof(BendsText), nameof(HasFindings), nameof(FindingsPill), nameof(FindingsText)])
        {
            OnPropertyChanged(name);
        }
        if (sound.Kind != SoundKind.Multi) return [];
        return [new(new PendingKey(PendingFields.MoveFret), 0), new(new PendingKey(PendingFields.MoveString), 0), new(new PendingKey(PendingFields.MoveLength), 0),
            new(new PendingKey(PendingFields.AllTarget), 0), .. Techniques.Concat(Flags).Select(r => new KeyValuePair<PendingKey, int?>(new PendingKey(r.Field), null))];
    }

    /// <summary>The footer's words for this section's fields; null for the fields it does not own.</summary>
    public string? Caption(string field, int? value) => field switch
    {
        PendingFields.MoveFret or PendingFields.MoveString or PendingFields.MoveLength => (value ?? 0).ToString("+0;−0;0", CultureInfo.CurrentCulture),
        _ when Target.Field == field || Techniques.Concat(Flags).Any(r => r.Field == field) =>
            Techniques.Concat(Flags).Append(Target).First(r => r.Field == field).Choices.FirstOrDefault(c => c.Value == (value ?? Keep))?.Caption ?? "–",
        _ => null
    };

    [RelayCommand] private void FretDown12() => Step(PendingFields.MoveFret, -12);
    [RelayCommand] private void FretDown() => Step(PendingFields.MoveFret, -1);
    [RelayCommand] private void FretUp() => Step(PendingFields.MoveFret, 1);
    [RelayCommand] private void FretUp12() => Step(PendingFields.MoveFret, 12);
    [RelayCommand] private void StringUp() => Step(PendingFields.MoveString, 1);
    [RelayCommand] private void StringDown() => Step(PendingFields.MoveString, -1);
    [RelayCommand] private void LengthDown() => Step(PendingFields.MoveLength, -1);
    [RelayCommand] private void LengthUp() => Step(PendingFields.MoveLength, 1);

    private void Step(string field, int delta) => _edits.Set(new PendingKey(field), (_edits.Value(new PendingKey(field)) ?? 0) + delta);

    private SoundChoiceRow Row(string field, string key, bool keep, params (string Key, int Value)[] items)
    {
        var choose = new RelayCommand<int>(v => _edits.Set(new PendingKey(field), v == Keep ? null : v));
        var choices = items.Select(i => new SoundChoice(i.Value, i.Key.Length <= 1 ? i.Key : _loc[i.Key], choose));
        return new SoundChoiceRow(field, _loc[key], keep ? [new SoundChoice(Keep, _loc["InspectorV2_All_Keep"], choose), .. choices] : [.. choices]);
    }

    private void Refresh()
    {
        foreach (var row in Techniques.Concat(Flags).Append(Target))
        {
            var value = _edits.Value(new PendingKey(row.Field)) ?? Keep;
            foreach (var choice in row.Choices) choice.IsSelected = choice.Value == value;
        }
        var moves = (string[])[PendingFields.MoveFret, PendingFields.MoveString, PendingFields.MoveLength];
        var staged = moves.Where(f => _edits.IsStaged(new PendingKey(f))).Select(f => _loc["InspectorV2_Field_" + char.ToUpperInvariant(f[0]) + f[1..]] + " " +
            Caption(f, _edits.Value(new PendingKey(f)))).ToList();
        MoveSummary = staged.Count == 0 ? _loc["InspectorV2_NoneSet"] : string.Join(" · ", staged);
        var set = Techniques.Concat(Flags).Count(r => _edits.IsStaged(new PendingKey(r.Field)));
        SetAllSummary = set == 0 ? _loc["InspectorV2_NoneSet"] : _loc.Format("InspectorV2_All_Set", set);
    }
}
