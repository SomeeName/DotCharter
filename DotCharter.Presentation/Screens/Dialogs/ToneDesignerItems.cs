using CommunityToolkit.Mvvm.ComponentModel;
using DotCharter.Presentation.Contracts.Dialogs;
using DotCharter.Core.Domain.Project;
using DotCharter.Core.Charts;
using DotCharter.Localization;
using DotCharter.Services.Editing.Tones;
using DotCharter.Tone.Audio.Dsp.Tones;

namespace DotCharter.Presentation.Screens.Dialogs;

/// <summary>What a tone mark asks the Tone designer to do: each answer is one undo step, or a refusal the row shows.</summary>
internal interface IToneMarkEditor
{
    void SetTicked(ToneDesignerArrangementItem row, string key, bool ticked);

    void SetDefault(ToneDesignerArrangementItem row, string key);
}

/// <summary>
///     One instrumental arrangement's tone marks over the real arrangement. <see cref="Refresh" /> reads the arrangement
///     again after every change (a tick, an undo, a rename); a tick or a star goes through <see cref="IToneMarkEditor" />.
/// </summary>
public sealed partial class ToneDesignerArrangementItem : ObservableObject, IToneArrangementRow
{
    [ObservableProperty] private string _toneCountText = "";
    [ObservableProperty][NotifyPropertyChangedFor(nameof(HasExtendedRangeNote))] private string _extendedRangeNote = "";
    [ObservableProperty][NotifyPropertyChangedFor(nameof(HasRefusalNote))] private string _refusalNote = "";
    private IReadOnlyList<ToneDesignerToneMark> _tones = [];

    internal ToneDesignerArrangementItem(IToneMarkEditor editor) => Editor = editor;

    public required string Name { get; init; }

    public required string TypeLabel { get; init; }

    public required Arrangement Arrangement { get; init; }

    internal IToneMarkEditor Editor { get; }

    public bool HasExtendedRangeNote => ExtendedRangeNote.Length > 0;

    public bool HasRefusalNote => RefusalNote.Length > 0;

    public IReadOnlyList<ToneDesignerToneMark> Tones => _tones;

    IReadOnlyList<IToneArrangementMark> IToneArrangementRow.Tones => _tones;

    /// <summary>
    ///     A mark per project tone, then one per tone the arrangement uses that the project has no body for. The same keys
    ///     in the same order update in place, so a tick does not rebuild the row's controls.
    /// </summary>
    internal void Refresh(IReadOnlyList<ProjectToneItem> tones, ILocalizationService localization)
    {
        var ticked = ArrangementToneTicks.Ticked(Arrangement);
        var rows = tones.Select(t => (t.Key, t.Name, Undefined: false)).ToList();
        rows.AddRange(ticked.Where(n => !tones.Any(t => ToneKeyEdits.Same(t.Key, n))).Select(n => (Key: n, Name: n, Undefined: true)));
        var sameKeys = rows.Count == _tones.Count && rows.Select((r, i) => r.Key == _tones[i].Key && r.Name == _tones[i].Name).All(x => x);
        if (!sameKeys)
        {
            _tones = [.. rows.Select(r => new ToneDesignerToneMark(this, r.Key, r.Name, r.Undefined))];
            OnPropertyChanged(nameof(Tones));
        }

        var plan = ToneSlotPlanner.Plan(Arrangement);
        foreach (var mark in _tones)
        {
            mark.Show(ticked.Any(n => ToneKeyEdits.Same(n, mark.Key)), ArrangementToneTicks.IsDefault(Arrangement, mark.Key),
                SlotText(plan, mark.Key, localization));
        }

        ToneCountText = ticked.Count == 1
            ? localization.Format("Dialog_Tones_ToneCountOne", Name)
            : localization.Format("Dialog_Tones_ToneCount", Name, ticked.Count);
        var switched = plan.SwitchedToneCount;
        ExtendedRangeNote = switched > ToneSlotPlan.TonesWithoutMod
            ? localization.Format("Dialog_Tones_ExtendedRangeNote", switched, ToneSlotPlan.TonesWithoutMod)
            : "";
    }

    /// <summary>
    ///     The slots export gives the tone: "Base" for the default, "Slot A" to "Slot Z" for a tone the planner puts in a
    ///     slot (an imported default often sits in A as well: "Base, Slot A"), "No slot" past Z, and nothing for a tone the
    ///     arrangement never switches to.
    /// </summary>
    internal static string SlotText(ToneSlotPlan plan, string key, ILocalizationService localization)
    {
        var parts = new List<string>();
        if (ToneKeyEdits.Same(plan.Base, key)) parts.Add(localization["Dialog_Tones_SlotBase"]);
        var slot = plan.Slots.ToList().FindIndex(n => ToneKeyEdits.Same(n, key));
        if (slot >= 0) parts.Add(localization.Format("Dialog_Tones_SlotLetter", ToneSlotPlan.SlotLetter(slot)));
        else if (parts.Count == 0 && plan.Unslotted.Any(n => ToneKeyEdits.Same(n, key))) parts.Add(localization["Dialog_Tones_SlotNone"]);
        return string.Join(", ", parts);
    }
}

/// <summary>One tone in one arrangement: the tick and the star. Setting either asks the designer; the row's
/// <see cref="ToneDesignerArrangementItem.Refresh" /> then shows what the arrangement holds, a refused untick included.</summary>
public sealed class ToneDesignerToneMark(ToneDesignerArrangementItem row, string key, string name, bool undefined)
    : ObservableObject, IToneArrangementMark
{
    private bool _isTicked;
    private bool _isDefault;
    private string _slotText = "";

    public string Key { get; } = key;

    public string Name { get; } = name;

    public bool IsUndefined { get; } = undefined;

    public bool IsTicked
    {
        get => _isTicked;
        set
        {
            if (value == _isTicked) return;
            row.Editor.SetTicked(row, Key, value);
            // A refused untick: the box the user cleared shows the tick again.
            if (_isTicked != value) Reannounce(nameof(IsTicked));
        }
    }

    public bool IsDefault
    {
        get => _isDefault;
        set
        {
            if (value && !_isDefault) row.Editor.SetDefault(row, Key);
            if (_isDefault != value) Reannounce(nameof(IsDefault));
        }
    }

    public string SlotText => _slotText;

    public bool HasSlot => _slotText.Length > 0;

    /// <summary>Says the value again. A binding drops a change raised while its control is writing, so the Tone designer
    /// view also puts a refused box back once the click is done (<c>ToneDesignerDialogView.OnToneMarkChanged</c>).</summary>
    private void Reannounce(string property) => OnPropertyChanged(property);

    internal void Show(bool ticked, bool isDefault, string slotText)
    {
        SetProperty(ref _isTicked, ticked, nameof(IsTicked));
        SetProperty(ref _isDefault, isDefault, nameof(IsDefault));
        if (SetProperty(ref _slotText, slotText, nameof(SlotText))) OnPropertyChanged(nameof(HasSlot));
    }
}

public sealed class ImportedToneItem : IImportedTone
{
    public required string Key { get; init; }

    public required string Name { get; init; }

    public string Detail { get; init; } = "";
}

/// <summary>One project-owned tone: a list row, and the editor's identity while it is selected.</summary>
public sealed partial class ProjectToneItem(string key, string name, string json) : ObservableObject, IProjectTone
{
    [ObservableProperty] private string _key = key;
    [ObservableProperty] private string _name = name;

    /// <summary>The manifest tone JSON currently committed to the project.</summary>
    public string Json { get; set; } = json;
}

/// <summary>A gear picker entry; a null <see cref="Gear" /> is the "(empty)" sentinel.</summary>
public sealed record ToneGearOption(RsGearData? Gear, string DisplayName) : ISearchableChoice, IGroupedChoice
{
    public string SearchKey => Gear?.Key ?? "";

    public string GroupName => Gear?.Category.Replace('_', ' ') ?? "";

    public override string ToString() => DisplayName;
}

public sealed record ToneDescriptorChoice(ToneDescriptorOption Option) : IToneChoice
{
    public string DisplayName => Option.Name;
}

/// <summary>One knob of the selected gear, with the catalogue's range and step.</summary>
public sealed partial class ToneKnobItem : ObservableObject, IToneKnob
{
    private readonly Action _onChanged;
    private readonly bool _initialized;

    [ObservableProperty] private double _value;

    public ToneKnobItem(RsGearKnob knob, float value, Action onChanged)
    {
        Knob = knob;
        _onChanged = onChanged;
        Minimum = Math.Min(knob.MinValue, knob.MaxValue);
        Maximum = Math.Max(knob.MinValue, knob.MaxValue);
        Step = knob.ValueStep > 0 ? knob.ValueStep : 0.1;
        _value = RsToneAuthoring.ClampKnobValue(knob, value);
        _initialized = true;
    }

    public RsGearKnob Knob { get; }
    public string DisplayName => Knob.Name;
    public double Minimum { get; }
    public double Maximum { get; }
    public double Step { get; }
    public bool IsEnum => Knob.UnitType == RsKnobUnit.Enum && Knob.EnumValues is { Count: > 0 };
    public IReadOnlyList<string> EnumOptions => Knob.EnumValues ?? [];

    /// <summary>The picker index for an enum knob: value = MinValue + index.</summary>
    public int EnumIndex
    {
        get => IsEnum ? Math.Clamp((int)Math.Round(Value - Knob.MinValue), 0, EnumOptions.Count - 1) : -1;
        set
        {
            if (IsEnum && value >= 0 && value != EnumIndex) Value = Knob.MinValue + value;
        }
    }

    public string ValueText => Knob.UnitType switch
    {
        RsKnobUnit.Percent => $"{Value:0.#}%",
        RsKnobUnit.Db => $"{Value:0.#} dB",
        RsKnobUnit.Hz => $"{Value:0.#} Hz",
        RsKnobUnit.Khz => $"{Value:0.##} kHz",
        RsKnobUnit.Ms => $"{Value:0.#} ms",
        RsKnobUnit.Enum => EnumIndex >= 0 && EnumIndex < EnumOptions.Count ? EnumOptions[EnumIndex] : $"{Value:0}",
        _ => $"{Value:0.##}"
    };

    public float ClampedValue => RsToneAuthoring.ClampKnobValue(Knob, (float)Value);

    partial void OnValueChanged(double value)
    {
        OnPropertyChanged(nameof(ValueText));
        OnPropertyChanged(nameof(EnumIndex));
        if (_initialized) _onChanged();
    }
}
