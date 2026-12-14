// The pre-play tones card: the loaded song's Rocksmith tone conversion state, the per-song tone preference and the tone chips that open a tone for editing.

using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DotCharter.Core.Domain.Project;
using DotCharter.Localization;
using DotCharter.Services.Audio.Coordination;
using DotCharter.Services.Infrastructure.Configuration;
using DotCharter.Tone.Audio.Dsp.Presets;
using DotCharter.Tone.Audio.Dsp.RsToneConversion;
using DotCharter.Tone.Infrastructure.Configuration;
using DotCharter.Tone.Logging;

namespace DotCharter.Presentation.Screens.PlayMode;

/// <summary>One tone chip on the Get Ready tones card: a tone that rebuilt on the rig, whether the player has edited it, and the name a screen reader says.</summary>
public sealed record SongToneChip(string Name, bool IsEdited, string AccessibleName)
{
    public override string ToString() => Name;
}

/// <summary>The song the tones card describes: its package path (null for an own chart), the per-song preference key, the selected arrangement, and whether the open project has tones of its own.</summary>
public sealed record PlaySongToneContext(string? PackagePath, string? Identity, Arrangement? Arrangement, bool HasProjectTones);

/// <summary>One saved user tone profile in the "My tone" picker. Id is the persisted preset id.</summary>
public sealed record MyTonePresetOption(string Id, string Name);

/// <summary>The in-game tone state of the song on the pre-play screens: whether its Rocksmith tones rebuilt on the rig (and which effects were approximated), which of the three tone sources this song uses (global setting, in-game tones, or one of the player's own presets), and the tone chips that open a tone on the rig for editing.</summary>
public sealed partial class PlaySongTonesViewModel(
    IConfigurationService configService,
    IDspTonePresetService tonePresets,
    ILocalizationService localization,
    IAppLogger logger,
    RsTonePlaybackCoordinator? coordinator,
    Func<PlaySongToneContext> songSource,
    Func<SongToneChip, bool>? editTone = null) : ObservableObject
{
    [ObservableProperty] private bool _hasInGameTones;

    [ObservableProperty] private bool _inGameTonesDspAvailable = true;

    [ObservableProperty] private string _inGameToneSummary = "";

    [ObservableProperty] private bool _hasToneApproximations;

    [ObservableProperty] private string _inGameToneApproxNote = "";

    [ObservableProperty] private string _inGameToneApproxDetail = "";

    [ObservableProperty] private bool _inGameTonesLoading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMyToneSelected))]
    private int _songTonePreferenceIndex;

    /// <summary>Shows the user-preset picker next to the three-state control.</summary>
    public bool IsMyToneSelected => SongTonePreferenceIndex == 2;

    /// <summary>The player's saved tone profiles (user presets only).</summary>
    public ObservableCollection<MyTonePresetOption> MyTonePresets { get; } = [];

    [ObservableProperty] private MyTonePresetOption? _selectedMyTonePreset;

    /// <summary>The tones that really rebuilt on the rig, by the key the chart names them with.</summary>
    public ObservableCollection<SongToneChip> ToneChips { get; } = [];

    /// <summary>The real per-effect approximation lines from the converter's own reports, which "Review" opens.</summary>
    public ObservableCollection<string> ToneApproximationNotes { get; } = [];

    [ObservableProperty] private bool _areToneApproximationsExpanded;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(EditSongToneCommand))]
    private bool _canEditSongTones;

    [ObservableProperty] private string _songToneEditNote = "";

    private bool _loadingPreference;

    private int _refreshToken;

    partial void OnSongTonePreferenceIndexChanged(int value) => PersistPreference();

    partial void OnSelectedMyTonePresetChanged(MyTonePresetOption? value) => PersistPreference();

    [RelayCommand]
    private void ReviewToneApproximations() => AreToneApproximationsExpanded = !AreToneApproximationsExpanded;

    [RelayCommand(CanExecute = nameof(CanEditSongTones))]
    private void EditSongTone(SongToneChip? chip)
    {
        if (chip is null || editTone is null) return;
        editTone(chip);
    }

    /// <summary>Loads the song's saved tone preference into the controls and refreshes the user-preset list.</summary>
    public void LoadSongPreference()
    {
        _loadingPreference = true;
        try
        {
            MyTonePresets.Clear();
            foreach (var preset in tonePresets.UserPresets)
                MyTonePresets.Add(new MyTonePresetOption(preset.Id, preset.Name));

            SongTonePreference? pref = null;
            var key = songSource().Identity;
            if (!string.IsNullOrEmpty(key))
                configService.LoadAppConfig().SongTonePreferences.TryGetValue(key, out pref);

            SongTonePreferenceIndex = pref?.Mode switch
            {
                SongTonePreference.InGameMode => 1,
                SongTonePreference.MyToneMode => 2,
                _ => 0
            };
            SelectedMyTonePreset =
                MyTonePresets.FirstOrDefault(p => string.Equals(p.Id, pref?.PresetId, StringComparison.OrdinalIgnoreCase))
                ?? MyTonePresets.FirstOrDefault();
        }
        finally
        {
            _loadingPreference = false;
        }
    }

    private void PersistPreference()
    {
        if (_loadingPreference) return;
        var key = songSource().Identity;
        if (string.IsNullOrEmpty(key)) return;

        var config = configService.LoadAppConfig();
        if (SongTonePreferenceIndex == 0)
        {
            if (!config.SongTonePreferences.Remove(key)) return;
        }
        else
        {
            config.SongTonePreferences[key] = new SongTonePreference
            {
                Mode = SongTonePreferenceIndex == 1 ? SongTonePreference.InGameMode : SongTonePreference.MyToneMode,
                PresetId = SongTonePreferenceIndex == 2 ? SelectedMyTonePreset?.Id ?? "" : ""
            };
        }

        configService.SaveAppConfig(config);
    }

    /// <summary>Recomputes the badge for the loaded song and arrangement (tones are per arrangement).</summary>
    public void Refresh() => _ = RefreshAsync();

    /// <summary>Like <see cref="Refresh" />; completes when the summary has landed or was superseded (the song-tone edit waits for it).</summary>
    public Task RefreshAsync()
    {
        if (coordinator is null)
        {
            ApplyToneSummary(RsToneConversionSummary.None);
            return Task.CompletedTask;
        }

        var (packagePath, identity, arrangement, hasProjectTones) = songSource();
        var token = ++_refreshToken;
        var hasSomethingToConvert = !string.IsNullOrWhiteSpace(packagePath) || hasProjectTones;
        InGameTonesLoading = hasSomethingToConvert && arrangement is not null;
        return PrepareAsync(coordinator, packagePath, arrangement, identity, token);
    }

    private async Task PrepareAsync(RsTonePlaybackCoordinator tones, string? packagePath, Arrangement? arrangement,
        string? identity, int token)
    {
        RsToneConversionSummary summary;
        try
        {
            summary = await tones.PrepareForSongAsync(packagePath, arrangement, identity);
        }
        catch (Exception ex)
        {
            logger.Warning(AppLogCategory.Audio, "In-game tone prepare failed; treating as no tones.", ex);
            summary = RsToneConversionSummary.None;
        }

        if (token != _refreshToken) return;
        InGameTonesLoading = false;
        ApplyToneSummary(summary);
    }

    /// <summary>Fills the card from one conversion summary.</summary>
    public void ApplyToneSummary(RsToneConversionSummary summary)
    {
        HasInGameTones = summary.HasTones;
        InGameTonesDspAvailable = summary.DspAvailable;

        var loc = localization;
        InGameToneSummary = summary.HasTones
            ? loc.Plural("PlayMode_InGameTones_SummaryOne", "PlayMode_InGameTones_Summary", summary.ToneCount)
            : "";
        HasToneApproximations = summary.HasApproximations;
        InGameToneApproxNote = summary.HasApproximations
            ? loc.Plural("PlayMode_InGameTones_ApproximatedOne", "PlayMode_InGameTones_Approximated",
                summary.ApproximatedEffectCount + summary.SkippedEffectCount)
            : "";
        InGameToneApproxDetail = string.Join("\n", summary.Notes);

        ToneChips.Clear();
        foreach (var name in summary.ToneNames)
        {
            ToneChips.Add(new SongToneChip(name, summary.EditedToneNames.Contains(name, StringComparer.OrdinalIgnoreCase),
                loc.Format("PlayMode_SongToneEdit_ChipName", name)));
        }

        CanEditSongTones = summary.CanSaveToneEdits && summary.DspAvailable && editTone is not null;
        SongToneEditNote = CanEditSongTones ? loc["PlayMode_GetReady_Tones_EditHint"] : "";
        ToneApproximationNotes.Clear();
        foreach (var note in summary.Notes) ToneApproximationNotes.Add(note);
        if (!summary.HasApproximations) AreToneApproximationsExpanded = false;
    }

    /// <summary>A run started and the coordinator skipped driving because a conversion is still in flight: show the badge for when the player returns.</summary>
    public void MarkLoadingIfPrepareInFlight()
    {
        if (coordinator?.IsPrepareInFlight == true) InGameTonesLoading = true;
    }
}
