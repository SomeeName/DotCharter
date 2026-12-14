using System.Collections.ObjectModel;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DotCharter.Core.Domain.Project;
using DotCharter.Core.Charts;
using DotCharter.Core.Fretboard;
using DotCharter.Core.Labels;
using DotCharter.Presentation.Contracts.Dialogs;
using DotCharter.Presentation.Dialogs;
using DotCharter.Services.Audio.Tuning;
using DotCharter.Services.Editing.Arrangements;
using DotCharter.Tone.Infrastructure.Configuration;

namespace DotCharter.Presentation.Screens.Dialogs;

/// <summary>
///     Arrangement ▸ Settings, on the active arrangement or a new one. One instance per
///     open; the vocabulary and the write are <see cref="ArrangementSettingsEdit" />, and a
///     Save is ONE undo node (a new arrangement's add-and-switch, or a recorded in-place edit).
/// </summary>
public sealed class ArrangementSettingsViewModel : DialogViewModel<bool>, IArrangementSettingsScreen,
    IDialogSetup<ArrangementSettingsRequest>, ICancelableDialog
{
    private readonly ChartEditDialogServices _edit;
    private readonly ObservableCollection<TuningStep> _tuningOffsets = [];
    private readonly TuningPresetOption[] _tuningPresets;
    private Arrangement? _target;
    private bool _isNew;
    private string _openedTuningType = "";
    private bool _tuningPresetTouched;
    private bool _seedingTuningPreset;

    private string _name = "";
    private ArrangementType _type = ArrangementType.Lead;
    private ArrangementSubtype _subtype = ArrangementSubtype.Main;
    private int _capo;
    private double _centOffset;
    private int _strings = 6;
    private string _tuningPreset = "E Standard";
    private IArrangementPathOption? _selectedPath;
    private bool _hasScrollSpeed;
    private double _scrollSpeed = ArrangementSettingsEdit.DefaultScrollSpeed;
    private bool _pickedBass;
    private bool _overrideDerivedFlags;

    public ArrangementSettingsViewModel(ChartEditDialogServices edit, IReferencePitchService referencePitch)
    {
        _edit = edit;
        ReferencePitch = new ReferencePitchPanelViewModel(referencePitch, edit.Localization, edit.Logger,
            () => IsBass, () => CentOffset, value => CentOffset = value);
        PathOptions = [.. ArrangementSettingsEdit.Paths.Select(p => new PathOption(edit.Localization[p.LabelKey], p.RouteMask))];
        AuthoredFlags = [.. ArrangementSettingsEdit.AuthoredFlags.Select(f => new FlagItem(edit.Localization[f.LabelKey]))];
        DerivedFlags = [.. ArrangementSettingsEdit.DerivedFlags.Select(f => new FlagItem(edit.Localization[f.LabelKey]))];
        _tuningPresets = [.. ArrangementSettingsEdit.TuningPresets.Select(key => new TuningPresetOption(key))];
        LabelTuningPresets();
        SaveCommand = new RelayCommand(Save);
        CancelCommand = new RelayCommand(() => TryCancel());
    }

    public string Name
    {
        get => _name;
        set => SetProperty(ref _name, value);
    }

    public ArrangementType Type
    {
        get => _type;
        set
        {
            // A 6-string bass is B E A D G C, so the type moves a preset row and its names.
            var followsPreset = !_seedingTuningPreset && OffsetsFollowPreset();
            if (!SetProperty(ref _type, value)) return;
            OnPropertyChanged(nameof(IsBass));
            if (followsPreset) ApplyPresetOffsets();
            LabelTuningPresets();
            RefreshTuningNotes();
        }
    }

    public IReadOnlyList<ArrangementType> ArrangementTypes { get; } =
        [.. Enum.GetValues<ArrangementType>().Where(t => t != ArrangementType.Vocal)];

    public ArrangementSubtype Subtype
    {
        get => _subtype;
        set => SetProperty(ref _subtype, value);
    }

    public IReadOnlyList<ArrangementSubtype> ArrangementSubtypes { get; } = Enum.GetValues<ArrangementSubtype>();

    public int Capo
    {
        get => _capo;
        set => SetProperty(ref _capo, value);
    }

    public double CentOffset
    {
        get => _centOffset;
        set
        {
            if (SetProperty(ref _centOffset, value)) RefreshTuningNotes();
        }
    }

    public int Strings
    {
        get => _strings;
        set
        {
            var followsPreset = !_seedingTuningPreset && OffsetsFollowPreset();
            if (!SetProperty(ref _strings, value)) return;
            while (_tuningOffsets.Count < value) _tuningOffsets.Add(new TuningStep(0, RefreshTuningNotes));
            while (_tuningOffsets.Count > value) _tuningOffsets.RemoveAt(_tuningOffsets.Count - 1);
            // A row that was the preset stays the preset at the new count: an added string
            // otherwise arrives at 0 and turns Eb Standard into a mixed tuning.
            if (followsPreset) ApplyPresetOffsets();
            LabelTuningRow();
        }
    }

    public string TuningPreset
    {
        get => _tuningPreset;
        set
        {
            // A picker re-bound to a new dialog (the host reuses an idle view) clears its
            // selection and writes null back before it re-reads the key: that is not a pick.
            // Taken as one, it ran the E Standard rule over a Custom row and zeroed it.
            if (!ArrangementSettingsEdit.TuningPresets.Contains(value)) return;
            if (!SetProperty(ref _tuningPreset, value) || _seedingTuningPreset) return;
            _tuningPresetTouched = true;
            ApplyPresetOffsets();
        }
    }

    private bool OffsetsFollowPreset() =>
        ArrangementSettingsEdit.PresetOffsets(_tuningPreset, _tuningOffsets.Count, IsBass) is { } offsets
        && offsets.SequenceEqual(_tuningOffsets.Select(t => t.Step));

    private void ApplyPresetOffsets()
    {
        if (ArrangementSettingsEdit.PresetOffsets(_tuningPreset, _tuningOffsets.Count, IsBass) is not { } offsets) return;
        for (var i = 0; i < _tuningOffsets.Count; i++) _tuningOffsets[i].Step = offsets[i];
    }

    public IReadOnlyList<ITuningPresetOption> TuningPresets => _tuningPresets;

    public IReadOnlyList<ITuningStep> TuningOffsets => _tuningOffsets;

    public IReadOnlyList<IArrangementPathOption> PathOptions { get; }

    public IArrangementPathOption? SelectedPath
    {
        get => _selectedPath;
        set => SetProperty(ref _selectedPath, value);
    }

    public bool HasScrollSpeed
    {
        get => _hasScrollSpeed;
        set => SetProperty(ref _hasScrollSpeed, value);
    }

    public double ScrollSpeed
    {
        get => _scrollSpeed;
        set => SetProperty(ref _scrollSpeed, value);
    }

    public bool IsBass => Type == ArrangementType.Bass;

    public bool PickedBass
    {
        get => _pickedBass;
        set => SetProperty(ref _pickedBass, value);
    }

    public IReadOnlyList<IArrangementFlag> AuthoredFlags { get; }

    public bool OverrideDerivedFlags
    {
        get => _overrideDerivedFlags;
        set => SetProperty(ref _overrideDerivedFlags, value);
    }

    public IReadOnlyList<IArrangementFlag> DerivedFlags { get; }

    public IReferencePitchPanel ReferencePitch { get; }

    public ICommand SaveCommand { get; }

    public ICommand CancelCommand { get; }

    public void Configure(ArrangementSettingsRequest request)
    {
        _isNew = request.CreateNew;
        _target = _isNew
            ? ArrangementSettingsEdit.NewArrangement(_edit.State.ActiveProject?.Arrangements.Count ?? 0)
            : _edit.Editor.ActiveArrangement;
        if (_target == null) return;

        // Seeding the type, the row and the picker must not rewrite the arrangement's offsets.
        _seedingTuningPreset = true;

        Name = _target.Name;
        Type = _isNew ? ArrangementType.Lead : _target.ArrangementType;
        Subtype = _isNew ? ArrangementSubtype.Main : _target.Subtype;
        Capo = _target.Capo;
        CentOffset = _target.CentOffset;
        _tuningOffsets.Clear();
        foreach (var t in _target.TuningPitches) _tuningOffsets.Add(new TuningStep(t.Step, RefreshTuningNotes));
        Strings = _isNew ? 6 : _target.StringCount;
        while (_tuningOffsets.Count < Strings) _tuningOffsets.Add(new TuningStep(0, RefreshTuningNotes));
        LabelTuningRow();

        // The type it ARRIVED with is remembered so an untouched picker writes it back (see Apply).
        _openedTuningType = _target.TuningType ?? "";
        _tuningPresetTouched = false;
        TuningPreset = ArrangementSettingsEdit.PresetFromOffsets(_tuningOffsets.Select(t => t.Step).ToArray(), IsBass);
        _seedingTuningPreset = false;
        LoadRocksmithProperties(_target);
    }

    public bool TryCancel()
    {
        Close(false);
        return true;
    }

    /// <summary>The flags show what the deriver would ship NOW, so pinning starts from the
    ///     derived answer (DLC Builder's non-destructive "Edit" seed).</summary>
    private void LoadRocksmithProperties(Arrangement arrangement)
    {
        HasScrollSpeed = arrangement.ScrollSpeed.HasValue;
        ScrollSpeed = Math.Clamp(arrangement.ScrollSpeed ?? ArrangementSettingsEdit.DefaultScrollSpeed,
            ArrangementSettingsEdit.MinScrollSpeed, ArrangementSettingsEdit.MaxScrollSpeed);
        PickedBass = arrangement.PickedBass;
        var route = ArrangementSettingsEdit.AuthoredRoute(arrangement);
        SelectedPath = PathOptions.Cast<PathOption>().FirstOrDefault(o => o.RouteMask == route) ?? PathOptions[0];
        OverrideDerivedFlags = arrangement.Properties.ManualOverride;

        var derived = ArrangementPropertiesDeriver.Derive(arrangement);
        for (var i = 0; i < DerivedFlags.Count; i++)
            DerivedFlags[i].IsSet = ArrangementSettingsEdit.DerivedFlags[i].Get(derived) != 0;
        for (var i = 0; i < AuthoredFlags.Count; i++)
            AuthoredFlags[i].IsSet = ArrangementSettingsEdit.AuthoredFlags[i].Get(arrangement.Properties) != 0;
    }

    private void Save()
    {
        if (_target == null)
        {
            Close(false);
            return;
        }

        var fields = new ArrangementSettingsFields(Name, Type, Subtype, Capo, CentOffset, Strings, TuningPreset,
            _tuningPresetTouched, _openedTuningType, [.. _tuningOffsets.Select(t => t.Step)], HasScrollSpeed,
            ScrollSpeed, PickedBass, (SelectedPath as PathOption)?.RouteMask ?? 0,
            [.. AuthoredFlags.Select(f => f.IsSet)], OverrideDerivedFlags, [.. DerivedFlags.Select(f => f.IsSet)]);

        var editor = _edit.Editor;
        if (_isNew)
        {
            ArrangementSettingsEdit.Apply(_target, fields);
            if (_edit.State.ActiveProject is { } project)
                _edit.History.Do(new AddArrangementAction(editor, project.Arrangements, _target));
            _edit.Logger.Info(AppLogCategory.Project, $"Arrangement '{_target.Name}' added.");
        }
        else
        {
            // Snapshot BEFORE the write; the cloner is the one sanctioned snapshot path. The
            // write has already happened when the node is recorded, so it is pushed, not done.
            var before = ChartProjectCloner.CloneArrangement(_target, retainIdentities: true);
            ArrangementSettingsEdit.Apply(_target, fields);
            var after = ChartProjectCloner.CloneArrangement(_target, retainIdentities: true);
            _edit.History.PushAction(
                new MutateArrangementSettingsAction(_target, before, after, editor.RepublishActiveArrangement));
            editor.RepublishActiveArrangement();
        }

        Close(true);
    }

    /// <summary>Names every box after its string, lowest first; the count decides the reference.</summary>
    private void LabelTuningRow()
    {
        var labels = TuningUtilities.GetStringLabels(_tuningOffsets.Count);
        for (var i = 0; i < _tuningOffsets.Count; i++)
        {
            var number = _tuningOffsets.Count - i;
            _tuningOffsets[i].Place(labels[i],
                _edit.Localization.Format("Dialog_TuningStringName", number, labels[i]));
        }

        RefreshTuningNotes();
        LabelTuningPresets();
    }

    private void RefreshTuningNotes()
    {
        var bassSpelling = IsBass || (ArrangementInstrument.IsGuitarPath(Type) && ArrangementInstrument.IsOctaveDownReference(CentOffset));
        var notes = TuningDisplayNames.For(_tuningOffsets.Count, _tuningOffsets.Select(t => t.Step).ToArray(), bassSpelling);
        for (var i = 0; i < notes.Length; i++) _tuningOffsets[i].ResultingNote = notes[i];
    }

    /// <summary>Names every preset for this instrument ("7-String Drop A", "5-String Bass Standard")
    ///     with the notes it tunes to beside it; a count nothing names shows the notes alone.</summary>
    private void LabelTuningPresets()
    {
        var count = _strings;
        foreach (var option in _tuningPresets)
        {
            var offsets = ArrangementSettingsEdit.PresetOffsets(option.Key, count, IsBass);
            var notes = offsets == null ? "" : string.Join(" ", TuningDisplayNames.For(count, offsets, IsBass));
            option.Label = ArrangementSettingsEdit.PresetName(option.Key, count, IsBass) is { } name
                ? _edit.Localization.Format("Dialog_TuningPreset_WithNotes", name, notes)
                : notes.Length > 0 ? notes : _edit.Localization["Dialog_TuningPreset_Custom"];
        }
    }

    private sealed class TuningPresetOption(string key) : ObservableObject, ITuningPresetOption
    {
        private string _label = key;

        public string Key { get; } = key;

        public string Label
        {
            get => _label;
            set => SetProperty(ref _label, value);
        }
    }

    private sealed class TuningStep(int step, Action changed) : ObservableObject, ITuningStep
    {
        private int _step = step;
        private string _resultingNote = "";

        public int Step
        {
            get => _step;
            set
            {
                if (SetProperty(ref _step, value)) changed();
            }
        }

        public string StringLabel { get; private set; } = "";

        public string ResultingNote
        {
            get => _resultingNote;
            set => SetProperty(ref _resultingNote, value);
        }

        public string AccessibleName { get; private set; } = "";

        public void Place(string label, string accessibleName)
        {
            StringLabel = label;
            AccessibleName = accessibleName;
            OnPropertyChanged(nameof(StringLabel));
            OnPropertyChanged(nameof(ResultingNote));
            OnPropertyChanged(nameof(AccessibleName));
        }
    }

    private sealed record PathOption(string Label, int RouteMask) : IArrangementPathOption;

    private sealed class FlagItem(string label) : ObservableObject, IArrangementFlag
    {
        private bool _isSet;

        public string Label { get; } = label;

        public bool IsSet
        {
            get => _isSet;
            set => SetProperty(ref _isSet, value);
        }
    }
}
