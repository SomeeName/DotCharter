using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DotCharter.Core.Domain.Guitar;
using DotCharter.Localization;

namespace DotCharter.Presentation.Screens.Editor.InspectorV2;

/// <summary>
///     The Sound view of Inspector v2, shared by every layout: each layout is a view bound to this one
///     instance, so switching layout keeps what is staged. Edits land in <see cref="Edits" /> and are handed to the
///     <see cref="IInspectorSoundSource" />, which writes them through the app's own edit path: at once, each edit its
///     own undo step, or, with the editor setting that stages them, when Apply is pressed.
///     A plain board click selects a string and fret; Shift+click places or changes the fret.
/// </summary>
public sealed partial class InspectorSoundViewModel : ObservableObject, IDisposable, ISoundShapeEdits, ISoundNoteEdits
{
    public const int AllStrings = -1;

    private readonly IInspectorSoundSource _source;
    private readonly ILocalizationService _loc;
    private readonly TimeProvider _clock;
    private readonly InspectorSoundAtOnce _atOnce;
    private SoundSnapshot _sound = SoundSnapshot.Nothing;
    private string _flash = "";

    [ObservableProperty] private InspectorBoardState _board = InspectorBoardState.Empty;
    [ObservableProperty] private IReadOnlyList<SoundStringRow> _strings = [];
    [ObservableProperty] private IReadOnlyList<SoundStringRow> _columns = [];
    [ObservableProperty] private IReadOnlyList<SoundFinding> _findings = [];
    [ObservableProperty] private IReadOnlyList<PendingItemRow> _pendingItems = [];
    [ObservableProperty] private string _pendingSummary = "";
    [ObservableProperty] private string _idleHint = "";
    [ObservableProperty] private string _findingsSummary = "";
    [ObservableProperty] private string _focusLabel = "";
    [ObservableProperty] private bool _showsKeys;

    public InspectorSoundViewModel(IInspectorSoundSource source, ILocalizationService loc, TimeProvider clock)
    {
        _source = source;
        _loc = loc;
        _clock = clock;
        MuteChoices = Choices(SetMuteCommand, (MuteType.None, "InspectorV2_Mute_Off"), (MuteType.Palm, "InspectorV2_Mute_Palm"),
            (MuteType.Full, "InspectorV2_Mute_FretHand"));
        LegatoChoices = Choices(SetLegatoCommand, (HopoType.None, "InspectorV2_Legato_Off"), (HopoType.HammerOn, "InspectorV2_Legato_Hammer"),
            (HopoType.PullOff, "InspectorV2_Legato_Pull"), (HopoType.Tap, "InspectorV2_Legato_Tap"));
        Shortcuts = SoundShortcutRow.All(loc);
        Shape = new InspectorSoundShape(loc, this);
        Note = new InspectorSoundNote(loc, this, Edits);
        Multi = new InspectorSoundMulti(loc, Edits);
        Options = new InspectorSoundOptions(Edits);
        Footer = new InspectorSoundFooter(loc);
        _bends = new SoundBendStaging(source, Edits, loc);
        Edits.Changed += Refresh;
        _atOnce = new InspectorSoundAtOnce(clock, JoinDigits, () => StagesEdits, () => Edits.Count, () => Write(Footer.AllUsesOn), Edits.RevertAll, () => _typed = null);
        Edits.Changed += _atOnce.OnEdited;
        _source.Changed += Reload;
        _source.BendsStaged += OnBendsStaged;
        Reload();
    }

    /// <summary>The v3 sections' table, strings filter and summaries.</summary>
    public InspectorSoundShape Shape { get; }

    public InspectorSoundNote Note { get; }
    public InspectorSoundMulti Multi { get; }

    /// <summary>What the footer bar offers for the sound on screen.</summary>
    public InspectorSoundFooter Footer { get; }

    private readonly SoundBendStaging _bends;

    /// <summary>The pending edits every layout reads and writes.</summary>
    public PendingSoundEdits Edits { get; } = new();

    public SoundKind Kind => _sound.Kind;
    public bool IsNote => Kind == SoundKind.Note;
    public bool IsChord => Kind == SoundKind.Chord;
    public bool IsMulti => Kind == SoundKind.Multi;
    public bool IsNothing => Kind == SoundKind.None;
    public bool HasSound => IsNote || IsChord;
    public string Name => Options.Name(_sound.Name);

    /// <summary>A chord's name, Arpeggio and Double-stop, staged like the rest.</summary>
    public InspectorSoundOptions Options { get; }
    public string Position => _sound.Position;
    public string Subtitle => SoundHeadText.Subtitle(_sound, _loc, PlayedCount());
    public string Title => SoundHeadText.Title(_sound, _loc);

    public int FocusString { get; private set; } = AllStrings;

    /// <summary>A note's own string row, whose technique cells layouts C and D show beside the note's form.</summary>
    public SoundStringRow? NoteRow { get; private set; }
    public int FocusFret { get; private set; } = -1;
    public bool HasFocusString => HasSound && TechniqueString() >= 0;
    public bool HasPending => Edits.Count > 0;

    /// <summary>Edits wait for Apply (the editor setting); off, each edit is written at once as its own undo step.</summary>
    public bool StagesEdits => _source.StagesEdits;

    /// <summary>The amber bar of staged edits with Undo and Apply: only while edits wait for Apply.</summary>
    public bool ShowsStagedBar => StagesEdits && HasPending;
    public bool HasFindings => Findings.Count > 0;
    public IReadOnlyList<SoundChoice> MuteChoices { get; }
    public IReadOnlyList<SoundChoice> LegatoChoices { get; }
    public IReadOnlyList<SoundShortcutRow> Shortcuts { get; }

    public void Dispose()
    {
        Edits.Changed -= Refresh;
        Edits.Changed -= _atOnce.OnEdited;
        _atOnce.Dispose();
        _source.Changed -= Reload;
        _source.BendsStaged -= OnBendsStaged;
    }

    /// <summary>A board click: select the cell, or with Shift place or change the fret there.</summary>
    [RelayCommand]
    public void Pick(InspectorBoardPick pick)
    {
        if (!HasSound || pick.StringIndex < 0 || pick.StringIndex >= _sound.Strings.Count) return;
        Focus(pick.StringIndex, pick.Fret);
        if (!pick.Edit) return;
        if (IsNote) MoveNote(pick.StringIndex, pick.Fret);
        else PlaceFret(pick.StringIndex, FretOf(pick.StringIndex) == pick.Fret ? null : pick.Fret);
    }

    [RelayCommand]
    private void SelectString(int index) => Focus(index, FretOf(index) ?? -1);

    /// <summary>Ghost on / off for a chord string that is fretted; it also picks that string.</summary>
    [RelayCommand]
    private void ToggleGhost(int index)
    {
        if (!IsChord || index < 0 || index >= _sound.Strings.Count || FretOf(index) is not > 0) return;
        Focus(index, FretOf(index) ?? -1);
        Edits.Set(new PendingKey(PendingFields.Ghost, index), Value(PendingFields.Ghost, index) == 1 ? 0 : 1);
    }

    [RelayCommand]
    private void SetMute(int value) => SetOnPicked(PendingFields.Mute, value);

    [RelayCommand]
    private void SetLegato(int value) => SetOnPicked(PendingFields.Legato, value);

    [RelayCommand]
    private void Apply() => ApplyAndStep(true);

    [RelayCommand]
    private void ApplyStay() => ApplyAndStep(false);

    /// <summary>"All N uses": a chord's staged edits on every use of its shape, then the next sound (Shift+Enter).</summary>
    [RelayCommand]
    private void ApplyAllUses() => ApplyAndStep(true, everyUse: true);

    [RelayCommand]
    private void UndoAll() => Edits.RevertAll();

    [RelayCommand]
    private void ToggleKeys() => ShowsKeys = !ShowsKeys;

    [RelayCommand] private void PreviousSound() => _source.Step(-1);
    [RelayCommand] private void NextSound() => _source.Step(1);

    /// <summary>Several sounds' Review: their findings in full, in the Issues area.</summary>
    [RelayCommand] private void ReviewFindings() => _source.ShowDetails();

    /// <summary>Apply, then step on to the next sound; several sounds apply in place. A chord writes this chord
    ///     alone, or with <paramref name="everyUse" /> every use of its shape, whatever the Classic Inspector last chose.</summary>
    private void ApplyAndStep(bool next, bool everyUse = false)
    {
        _atOnce.EndTyping();
        var count = Edits.Count;
        if (Write(everyUse) && StagesEdits) _flash = Footer.Applied(count, everyUse && Footer.ShowsAllUses);
        Refresh();
        if (next && HasSound) _source.Step(1);
    }

    /// <summary>Hands what is staged to the source as one undo step; true when it wrote.</summary>
    private bool Write(bool everyUse)
    {
        var staged = Edits.Staged;
        everyUse &= Footer.ShowsAllUses;
        if (Options.HasName) _source.StageName(Options.NameDraft);
        var wrote = false;
        if (staged.Count > 0) _atOnce.Writing(() => _bends.Quietly(() => wrote = everyUse ? _source.ApplyToEveryUse(staged) : _source.Apply(staged)));
        if (wrote) _atOnce.Writing(Edits.Commit);
        return wrote;
    }

    /// <summary>Runs several edits as one: they are written together once the last is made.</summary>
    public void AsOneEdit(Action edits) => _atOnce.AsOne(edits);

    private void OnBendsStaged() => _bends.Pull(_sound.Strings.Count);

    private void Reload()
    {
        _sound = _source.Current;
        var keys = new List<KeyValuePair<PendingKey, int?>>();
        for (var i = 0; i < _sound.Strings.Count; i++)
        {
            var s = _sound.Strings[i];
            keys.Add(new(new PendingKey(PendingFields.Fret, i), s.Fret));
            keys.Add(new(new PendingKey(PendingFields.Finger, i), s.Finger));
            keys.Add(new(new PendingKey(PendingFields.Mute, i), s.Mute));
            keys.Add(new(new PendingKey(PendingFields.Legato, i), s.Legato));
            keys.AddRange(SoundDenseTable.Keys(i, s));
            if (_sound.Kind == SoundKind.Chord) keys.Add(new(new PendingKey(PendingFields.Ghost, i), s.Ghost ? 1 : 0));
            if (_sound.Kind == SoundKind.Note) keys.Add(new(new PendingKey(PendingFields.Pick, i), s.Techniques.Pick));
        }
        if (_sound.Kind == SoundKind.Note) keys.Add(new(new PendingKey(PendingFields.Length, null), _sound.Length ?? 0));
        var noteString = IsNote ? _sound.Strings.ToList().FindIndex(s => s.Fret is not null) : -1;
        FocusString = noteString >= 0 ? noteString : AllStrings;
        FocusFret = noteString >= 0 ? _sound.Strings[noteString].Fret ?? -1 : -1;
        ResetTyping();
        Strings = Enumerable.Range(0, _sound.Strings.Count).Reverse()
            .Select(i => new SoundStringRow(i, _sound.Strings[i].Label, SelectStringCommand)
            {
                GhostCommand = ToggleGhostCommand, Caption = $"{_sound.Strings.Count - i} {_sound.Strings[i].Label}",
                GhostName = _loc.Format("InspectorV2_GhostName", _sound.Strings[i].Label)
            }).ToList();
        BuildDense();
        Columns = Strings.Reverse().ToList();
        NoteRow = noteString >= 0 ? Strings.First(r => r.Index == noteString) : null;
        Shape.Load(_sound);
        Note.Load(_sound.Strings.Select(s => s.Label).ToList());
        foreach (var name in (string[])[nameof(Kind), nameof(IsNote), nameof(IsChord), nameof(IsMulti), nameof(IsNothing),
                     nameof(HasSound), nameof(Name), nameof(Position), nameof(Title), nameof(NoteRow), nameof(StagesEdits)])
        {
            OnPropertyChanged(name);
        }
        keys.Add(new(AnchorKey, _sound.AnchorFret));
        keys.AddRange(SoundBendStaging.Load(_sound));
        Footer.Load(_sound);
        keys.AddRange(Options.Load(_sound));
        keys.AddRange(Multi.Load(_sound));
        Edits.Load(keys);
    }

    private void Refresh()
    {
        _bends.Push();
        if (Edits.Count > 0) _flash = "";
        var frets = Frets();
        var fingers = Enumerable.Range(0, frets.Length).Select(i => Value(PendingFields.Finger, i)).ToArray();
        Findings = IsChord ? SoundFindings.For(frets, fingers, AnchorNow, _sound.AnchorWidth, _loc) : [];
        var ringed = Findings.SelectMany(f => f.Strings).ToHashSet();
        Board = SoundBoardBuild.For(_sound, frets, fingers, i => Value(PendingFields.Mute, i) ?? 0, StagedString, ringed, i => Value(PendingFields.Ghost, i) == 1,
            Findings.Any(f => f.Codes.Contains("L05")) ? AnchorNow : null, FocusString, FocusFret, IsNote);
        Shape.ShowBoard(Board);
        foreach (var row in Strings) RefreshRow(row, frets[row.Index], fingers[row.Index], ringed.Contains(row.Index));
        RefreshDense();
        if (IsNote) Note.Refresh(Edits, Strings);
        Shape.Refresh(new SoundShapeValues(frets, fingers, Enumerable.Range(0, frets.Length).Select(i => Value(PendingFields.Ghost, i) == 1).ToList(),
            Enumerable.Range(0, frets.Length).Select(StagedString).ToList(),
            Enumerable.Range(0, frets.Length).Select(i => frets[i] is null ? "" : TechniqueOf(i)).ToList(), FocusString), Findings);
        PendingItems = Edits.Staged.Where(e => e.Key.Field != PendingFields.Finger || !Edits.IsStaged(e.Key with { Field = PendingFields.Fret }))
            .Select(e => new PendingItemRow(Describe(e), new RelayCommand(() => Edits.Revert(e.Key)))).ToList();
        PendingSummary = _loc.Format("InspectorV2_Staged", Edits.Count);
        IdleHint = _flash.Length > 0 ? _flash : Footer.Hint(Kind);
        Shape.ShowBends(_bends.Summary(_sound), _bends.IsEmpty(_sound));
        FindingsSummary = Findings.Count == 0 ? _loc["InspectorV2_Findings_None"]
            : _loc.Plural("InspectorV2_Findings_One", "InspectorV2_Findings_Many", Findings.Count);
        Options.Refresh();
        OnPropertyChanged(nameof(Name));
        var picked = TechniqueString();
        FocusLabel = picked < 0 ? _loc["InspectorV2_AllStrings"] : _loc.Format("InspectorV2_StringLabel", _sound.Strings[picked].Label);
        foreach (var c in MuteChoices) c.IsSelected = picked >= 0 && Value(PendingFields.Mute, picked) == c.Value;
        foreach (var c in LegatoChoices) c.IsSelected = picked >= 0 && Value(PendingFields.Legato, picked) == c.Value;
        foreach (var name in (string[])[nameof(HasPending), nameof(ShowsStagedBar), nameof(HasFindings), nameof(Subtitle), nameof(FocusString),
                     nameof(FocusFret), nameof(HasFocusString)])
        {
            OnPropertyChanged(name);
        }
    }

    private void RefreshRow(SoundStringRow row, int? fret, int? finger, bool flagged)
    {
        row.IsFlagged = flagged;
        row.FretText = fret is { } f ? f.ToString(CultureInfo.CurrentCulture) : "×";
        row.FingerText = PendingEditText.Finger(finger);
        row.TechniqueText = TechniqueOf(row.Index);
        row.IsPlayed = fret is not null;
        row.Pitch = fret is { } played && _sound.Pitch is { } pitch ? pitch(row.Index, played) : "–";
        row.MatrixText = fret is null ? _loc["InspectorV2_NotPlayed"] : Dense.Summary(Value, row.Index, IsBass);
        row.IsFocused = row.Index == FocusString;
        row.IsStaged = StagedString(row.Index);
        row.IsGhost = Value(PendingFields.Ghost, row.Index) == 1;
        row.CanGhost = IsChord && fret is > 0;
    }

    private string TechniqueOf(int i) => string.Join(" ", new[]
    {
        Value(PendingFields.Mute, i) is > 0 and var m ? MuteChoices.First(c => c.Value == m).Caption : "",
        Value(PendingFields.Legato, i) is > 0 and var l ? LegatoChoices.First(c => c.Value == l).Caption : ""
    }.Where(t => t.Length > 0));

    void ISoundShapeEdits.StepFret(int stringIndex, int delta) => StepFret(stringIndex, delta);

    void ISoundShapeEdits.SetFinger(int stringIndex, int? finger)
    {
        if (FretOf(stringIndex) is > 0) Edits.Set(new PendingKey(PendingFields.Finger, stringIndex), finger);
    }

    void ISoundShapeEdits.FocusString(int stringIndex) => Focus(stringIndex, stringIndex >= 0 ? FretOf(stringIndex) ?? -1 : -1);

    void ISoundShapeEdits.PlaceFrets(IReadOnlyList<int?> frets) => AsOneEdit(() =>
    {
        for (var i = 0; i < frets.Count && i < _sound.Strings.Count; i++)
        {
            if (frets[i] != FretOf(i)) PlaceFret(i, frets[i]);
        }
    });

    void ISoundShapeEdits.ToggleGhost(int stringIndex) => ToggleGhost(stringIndex);

    private string Describe(PendingEdit e) =>
        new PendingEditText(_loc, _sound, MuteChoices, LegatoChoices, Options.NameDraft, Dense.Caption, (f, v) => Note.Caption(f, v) ?? Multi.Caption(f, v)).Of(e);

    private bool StagedString(int i) =>
        Edits.IsStaged(new PendingKey(PendingFields.Fret, i)) || Edits.IsStaged(new PendingKey(PendingFields.Finger, i)) ||
        Edits.IsStaged(new PendingKey(PendingFields.Mute, i)) || Edits.IsStaged(new PendingKey(PendingFields.Legato, i)) ||
        Edits.IsStaged(new PendingKey(PendingFields.Ghost, i));

    private List<SoundChoice> Choices<T>(IRelayCommand<int> command, params (T Value, string Key)[] items) where T : Enum =>
        items.Select(item => new SoundChoice(Convert.ToInt32(item.Value, System.Globalization.CultureInfo.InvariantCulture),
            _loc[item.Key], command)).ToList();

    private int PlayedCount() => Frets().Count(f => f is not null);

    private int?[] Frets() => Enumerable.Range(0, _sound.Strings.Count).Select(FretOf).ToArray();

    private int? FretOf(int i) => Value(PendingFields.Fret, i);

    private int? Value(string field, int i) => Edits.Value(new PendingKey(field, i));

    private int NoteString() => Enumerable.Range(0, _sound.Strings.Count).FirstOrDefault(i => FretOf(i) is not null, -1);

    private void Focus(int stringIndex, int fret)
    {
        _atOnce.EndTyping();
        FocusString = stringIndex;
        FocusFret = fret;
        ResetTyping();
        if (IsChord && stringIndex >= 0) _source.PickString(stringIndex);
        Refresh();
    }
}
