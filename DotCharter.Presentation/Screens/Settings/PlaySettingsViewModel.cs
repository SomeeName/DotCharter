using CommunityToolkit.Mvvm.ComponentModel;
using DotCharter.Localization;
using DotCharter.Presentation.Contracts.Settings;
using DotCharter.Services.Infrastructure.Configuration;
using DotCharter.Services.State;

namespace DotCharter.Presentation.Screens.Settings;

/// <summary>
///     Settings ▸ Play: every setting of a Play Mode run. The sound, rewind, rock
///     meter and string order rows are config values; judging, practice and the
///     tone rows go through <see cref="IPlayModeLiveSettings" />, the same view
///     models Play Mode's own settings window binds.
/// </summary>
public sealed partial class PlaySettingsViewModel : ObservableObject,
    IPlaySettingsScreen, ISettingsTab, ISettingsChangeSource, ISettingsCuratedTab
{
    private static readonly SettingsTabRows Rows = new("play.",
    [
        new("Settings_PlaySound_Title", "Settings_PlaySound_Subtitle",
            new("countIn", "Settings_GameplayCountIn_RowLabel", "Settings_Tip_GameplayCountIn"),
            new("metronome", "Settings_GameplayMetronome", "Settings_Tip_GameplayMetronome"),
            new("claps", "Settings_GameplayClaps", "Settings_Tip_GameplayClaps"),
            new("inGameTones", "PlayMode_InGameTones_Use", "PlayMode_InGameTones_Tip")),
        new("Settings_PlayJudging_Title", "Settings_PlayJudging_Subtitle",
            new("hitWindow", "PlayMode_HitWindow", "PlayMode_GS_HitWindow_Desc"),
            new("chordStrictness", "PlayMode_ChordStrictness", "PlayMode_GS_ChordStrictness_Desc"),
            new("cqtVerifier", "PlayMode_GameSettings_CqtVerifier", "PlayMode_GameSettings_CqtVerifier_Desc"),
            new("judgeBends", "PlayMode_GameSettings_JudgeBends", "PlayMode_GameSettings_JudgeBends_Desc"),
            new("judgeSlides", "PlayMode_GameSettings_JudgeSlides", "PlayMode_GameSettings_JudgeSlides_Desc"),
            new("judgeVibrato", "PlayMode_GameSettings_JudgeVibrato", "PlayMode_GameSettings_JudgeVibrato_Desc"),
            new("detectionMonitor", "PlayMode_GameSettings_DetectionMonitor", "PlayMode_GameSettings_DetectionMonitor_Desc")),
        new("Settings_PlayPractice_Title", "Settings_PlayPractice_Subtitle",
            new("resumeRewind", "PlayMode_GameSettings_ResumeRewind", "PlayMode_GameSettings_ResumeRewind_Desc"),
            new("speedLadder", "LivePlay_SpeedLadder", "LivePlay_SpeedLadder_Tip")),
        new("Settings_PlayHud_Title", "Settings_PlayHud_Subtitle",
            new("rockMeter", "PlayMode_RockMeter_SettingLabel", "PlayMode_RockMeter_SettingDesc"),
            new("toneHud", "PlayMode_ToneHud_Show", "PlayMode_ToneHud_Tip"),
            new("stringOrder", "Settings_StringOrder_Play", "Settings_Tip_PlayStringOrder"))
    ]);

    private static readonly string[] Tracked =
    [
        nameof(GameplayCountInIndex), nameof(GameplayMetronomeEnabled), nameof(GameplayClapsEnabled),
        nameof(UseInGameTones), nameof(HitWindowIndex), nameof(ChordStrictnessIndex), nameof(UseCqtVerifier),
        nameof(JudgeBends), nameof(JudgeSlides), nameof(JudgeVibrato), nameof(ShowDetectionMonitor),
        nameof(ResumeRewindIndex), nameof(IsSpeedLadderEnabled), nameof(GameplayRockMeterEnabled),
        nameof(ShowGameplayToneHud), nameof(StringOrderIndex)
    ];

    private readonly IConfigurationService _config;
    private readonly ILocalizationService _localization;
    private readonly ProjectState _state;
    private readonly IPlayModeLiveSettings _live;
    private readonly SettingsChangeSet _changes = new();
    private readonly SettingsPageGroups _page = new(Rows.GroupKey, Rows.Prefix + "group.none");
    private string _lastQuery = "";

    [ObservableProperty] private int _gameplayCountInIndex;
    [ObservableProperty] private bool _gameplayMetronomeEnabled;
    [ObservableProperty] private bool _gameplayClapsEnabled;
    [ObservableProperty] private bool _useInGameTones;
    [ObservableProperty] private int _hitWindowIndex;
    [ObservableProperty] private int _chordStrictnessIndex;
    [ObservableProperty] private bool _useCqtVerifier;
    [ObservableProperty] private bool _judgeBends;
    [ObservableProperty] private bool _judgeSlides;
    [ObservableProperty] private bool _judgeVibrato;
    [ObservableProperty] private bool _showDetectionMonitor;
    [ObservableProperty] private int _resumeRewindIndex;
    [ObservableProperty] private bool _isSpeedLadderEnabled;
    [ObservableProperty] private bool _gameplayRockMeterEnabled;
    [ObservableProperty] private bool _showGameplayToneHud;
    [ObservableProperty] private int _stringOrderIndex;

    public PlaySettingsViewModel(IConfigurationService config, ILocalizationService localization, ProjectState state,
        IPlayModeLiveSettings live)
    {
        _config = config;
        _localization = localization;
        _state = state;
        _live = live;
        _changes.TrackProperties(this, Rows.Prefix, Tracked, () => OnPropertyChanged(nameof(UnsavedSettings)));
        _changes.Rebaseline();
    }

    public IReadOnlySet<string> HiddenKeys { get; private set; } = new HashSet<string>();

    public string Key => SettingsTabKeys.Play;

    public Type? Screen => typeof(IPlaySettingsScreen);

    public IReadOnlyList<string> UnsavedSettings => _changes.Differences();

    public IReadOnlyList<SettingsSearchGroup> SearchGroups => Rows.Localize(_localization);

    /// <summary>The key a view binds a whole group's visibility to.</summary>
    public static string GroupKey(int index) => Rows.GroupKey(index);

    public void Load()
    {
        var config = _config.LoadAppConfig();
        GameplayCountInIndex = GameplayCountInRows.BeatsToIndex(config.GameplayCountInBeats);
        GameplayMetronomeEnabled = config.GameplayMetronomeEnabled;
        GameplayClapsEnabled = config.GameplayClapsEnabled;
        GameplayRockMeterEnabled = config.GameplayRockMeterEnabled;
        ResumeRewindIndex = GameplayResumeRewindRows.MsToIndex(config.GameplayResumeRewindMs);
        StringOrderIndex = config.PlayModeInvertStrings ? 1 : 0;
        HitWindowIndex = _live.HitWindowIndex;
        ChordStrictnessIndex = _live.ChordStrictnessIndex;
        UseCqtVerifier = _live.UseCqtVerifier;
        JudgeBends = _live.JudgeBends;
        JudgeSlides = _live.JudgeSlides;
        JudgeVibrato = _live.JudgeVibrato;
        ShowDetectionMonitor = _live.ShowDetectionMonitor;
        IsSpeedLadderEnabled = _live.IsSpeedLadderEnabled;
        UseInGameTones = _live.UseInGameTones;
        ShowGameplayToneHud = _live.ShowGameplayToneHud;
        Rebaseline();
    }

    public void Save()
    {
        var config = _config.LoadAppConfig();
        config.GameplayCountInBeats = GameplayCountInRows.IndexToBeats(GameplayCountInIndex);
        config.GameplayMetronomeEnabled = GameplayMetronomeEnabled;
        config.GameplayClapsEnabled = GameplayClapsEnabled;
        config.GameplayRockMeterEnabled = GameplayRockMeterEnabled;
        config.GameplayResumeRewindMs = GameplayResumeRewindRows.IndexToMs(ResumeRewindIndex);
        config.PlayModeInvertStrings = StringOrderIndex == 1;
        _config.SaveAppConfig(config);
        _state.PlayModeInvertStrings = config.PlayModeInvertStrings;

        // After the config save: each live setter saves its own field, which the save above must not overwrite.
        _live.HitWindowIndex = HitWindowIndex;
        _live.ChordStrictnessIndex = ChordStrictnessIndex;
        _live.UseCqtVerifier = UseCqtVerifier;
        _live.JudgeBends = JudgeBends;
        _live.JudgeSlides = JudgeSlides;
        _live.JudgeVibrato = JudgeVibrato;
        _live.ShowDetectionMonitor = ShowDetectionMonitor;
        _live.IsSpeedLadderEnabled = IsSpeedLadderEnabled;
        _live.UseInGameTones = UseInGameTones;
        _live.ShowGameplayToneHud = ShowGameplayToneHud;
        Rebaseline();
    }

    public void Revert() => Load();

    public void Reset() => Load();

    public void Rebaseline()
    {
        _changes.Rebaseline();
        OnPropertyChanged(nameof(UnsavedSettings));
    }

    public void ShowOnly(IReadOnlySet<string>? rows)
    {
        _page.ShowOnly(rows, SearchGroups);
        ApplySearch(_lastQuery);
    }

    public void ApplySearch(string query)
    {
        _lastQuery = query;
        HiddenKeys = _page.Merge(Rows.Hidden(_localization, query, out _));
        OnPropertyChanged(nameof(HiddenKeys));
    }
}
