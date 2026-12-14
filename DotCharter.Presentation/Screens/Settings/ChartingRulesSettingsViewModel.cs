using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DotCharter.Localization;
using DotCharter.Presentation.Contracts.Settings;
using DotCharter.Services.Infrastructure.Configuration;
using DotCharter.Services.State;

namespace DotCharter.Presentation.Screens.Settings;

/// <summary>
///     Settings ▸ Charting rules: the charter's own rules in <see cref="AppConfig.ChartingRules" />, the same for every
///     project and never stored in one. Saving moves <see cref="ProjectState.ChartingRulesRevision" />, so the Issues
///     tab checks the open chart against the new rules at once. The page also draws the Editor tab's convention
///     groups (<see cref="SettingsRail.MovedGroups" />); the import options stay on Import &amp; Export, and a row here
///     opens that page.
/// </summary>
public sealed partial class ChartingRulesSettingsViewModel : ObservableObject,
    IChartingRulesSettingsScreen, IChartingRulesNotesScreen, ISettingsTab, ISettingsChangeSource, ISettingsPageLinks
{
    private static readonly SettingsTabRows Rows = new("chartingRules.",
    [
        new("Settings_ChartingRules_Checked_Title", "Settings_ChartingRules_Checked_Subtitle",
            new("phraseHasSection", "Settings_Rule_PhraseHasSection", "Settings_Tip_Rule_PhraseHasSection"),
            new("emptySectionIsNoguitar", "Settings_Rule_EmptySectionIsNoguitar", "Settings_Tip_Rule_EmptySectionIsNoguitar"),
            new("fhpShiftOnNote", "Settings_Rule_FhpShiftOnNote", "Settings_Tip_Rule_FhpShiftOnNote"),
            new("noOneFretFhpShift", "Settings_Rule_NoOneFretFhpShift", "Settings_Tip_Rule_NoOneFretFhpShift"),
            new("noteOutsideKey", "Settings_Rule_NoteOutsideKey", "Settings_Tip_Rule_NoteOutsideKey"),
            new("nearRepeatBar", "Settings_Rule_NearRepeatBar", "Settings_Tip_Rule_NearRepeatBar"),
            new("fhpOneNoteMicroshift", "Settings_Rule_FhpOneNoteMicroshift", "Settings_Tip_Rule_FhpOneNoteMicroshift"),
            new("limitToneEffects", "Settings_Rule_LimitToneEffects", "Settings_Tip_Rule_LimitToneEffects"),
            new("maxToneEffects", "Settings_Rule_MaxToneEffects", "Settings_Tip_Rule_MaxToneEffects")),
        new("Settings_ChartingRules_Notes_Title", "Settings_ChartingRules_Notes_Subtitle",
            new("notes", "Settings_Rule_Notes", "Settings_Tip_Rule_Notes"),
            new("importOptions", "Settings_ChartingRules_ImportOptions", "Settings_ChartingRules_ImportOptions_Desc"))
    ]);

    /// <summary>The persisted values the footer counts: every settable contract property.</summary>
    private static readonly string[] Tracked =
    [
        nameof(PhraseHasSection), nameof(EmptySectionIsNoguitar), nameof(FhpShiftOnNote), nameof(NoOneFretFhpShift),
        nameof(NoteOutsideKey), nameof(NearRepeatBar), nameof(FhpOneNoteMicroshift), nameof(LimitToneEffects), nameof(MaxToneEffects), nameof(Notes)
    ];

    private readonly IConfigurationService _config;
    private readonly ILocalizationService _localization;
    private readonly ProjectState _state;
    private readonly SettingsChangeSet _changes = new();

    [ObservableProperty] private bool _phraseHasSection;
    [ObservableProperty] private bool _emptySectionIsNoguitar;
    [ObservableProperty] private bool _fhpShiftOnNote;
    [ObservableProperty] private bool _noOneFretFhpShift;
    [ObservableProperty] private bool _noteOutsideKey;
    [ObservableProperty] private bool _nearRepeatBar;
    [ObservableProperty] private bool _fhpOneNoteMicroshift;
    [ObservableProperty] private bool _limitToneEffects;
    [ObservableProperty] private int _maxToneEffects = ChartingRulesConfig.DefaultMaxToneEffects;
    [ObservableProperty] private string _notes = "";

    public ChartingRulesSettingsViewModel(IConfigurationService config, ILocalizationService localization, ProjectState state)
    {
        _config = config;
        _localization = localization;
        _state = state;
        _changes.TrackProperties(this, Rows.Prefix, Tracked, () => OnPropertyChanged(nameof(UnsavedSettings)));
        _changes.Rebaseline();
        OpenImportOptionsCommand = new RelayCommand(() => PageRequested?.Invoke(SettingsPageKeys.ImportExport));
    }

    public event Action<string>? PageRequested;

    /// <summary>Opens Import &amp; Export, where the options that act once, when a file is converted, stay.</summary>
    public ICommand OpenImportOptionsCommand { get; }

    public IReadOnlySet<string> HiddenKeys { get; private set; } = new HashSet<string>();

    public string Key => SettingsTabKeys.ChartingRules;

    public Type? Screen => typeof(IChartingRulesSettingsScreen);

    public Type? TrailingScreen => typeof(IChartingRulesNotesScreen);

    public IReadOnlyList<string> UnsavedSettings => _changes.Differences();

    public IReadOnlyList<SettingsSearchGroup> SearchGroups => Rows.Localize(_localization);

    public void Load()
    {
        var rules = _config.LoadAppConfig().ChartingRules ?? new ChartingRulesConfig();
        PhraseHasSection = rules.PhraseHasSection;
        EmptySectionIsNoguitar = rules.EmptySectionIsNoguitar;
        FhpShiftOnNote = rules.FhpShiftOnNote;
        NoOneFretFhpShift = rules.NoOneFretFhpShift;
        NoteOutsideKey = rules.NoteOutsideKey;
        NearRepeatBar = rules.NearRepeatBar;
        FhpOneNoteMicroshift = rules.FhpOneNoteMicroshift;
        LimitToneEffects = rules.LimitToneEffects;
        MaxToneEffects = rules.EffectLimit;
        Notes = rules.Notes ?? "";
        Rebaseline();
    }

    public void Save()
    {
        var config = _config.LoadAppConfig();
        config.ChartingRules = new ChartingRulesConfig
        {
            PhraseHasSection = PhraseHasSection,
            EmptySectionIsNoguitar = EmptySectionIsNoguitar,
            FhpShiftOnNote = FhpShiftOnNote,
            NoOneFretFhpShift = NoOneFretFhpShift,
            NoteOutsideKey = NoteOutsideKey,
            NearRepeatBar = NearRepeatBar,
            FhpOneNoteMicroshift = FhpOneNoteMicroshift,
            LimitToneEffects = LimitToneEffects,
            MaxToneEffects = Math.Clamp(MaxToneEffects, ChartingRulesConfig.MinToneEffects, ChartingRulesConfig.MaxToneEffectSlots),
            Notes = Notes ?? ""
        };
        _config.SaveAppConfig(config);
        _state.ChartingRulesRevision++;
        Rebaseline();
    }

    public void Revert() => Load();

    /// <summary>Back to a new install's rules: every check off, the default limit, no notes.</summary>
    public void Reset()
    {
        PhraseHasSection = false;
        EmptySectionIsNoguitar = false;
        FhpShiftOnNote = false;
        NoOneFretFhpShift = false;
        NoteOutsideKey = false;
        NearRepeatBar = false;
        FhpOneNoteMicroshift = false;
        LimitToneEffects = false;
        MaxToneEffects = ChartingRulesConfig.DefaultMaxToneEffects;
        Notes = "";
    }

    public void Rebaseline()
    {
        _changes.Rebaseline();
        OnPropertyChanged(nameof(UnsavedSettings));
    }

    public void ApplySearch(string query)
    {
        HiddenKeys = Rows.Hidden(_localization, query, out _);
        OnPropertyChanged(nameof(HiddenKeys));
    }
}
