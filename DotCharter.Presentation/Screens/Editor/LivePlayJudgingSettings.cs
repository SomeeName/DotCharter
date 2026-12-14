// LivePlayJudgingSettings: the Live Play judging switches the player sets (speed ladder, dynamic difficulty, hit window, chord strictness, CQT verifier, technique judges), loaded from and saved to the app config.

using CommunityToolkit.Mvvm.ComponentModel;
using DotCharter.Services.Audio.LivePlay;
using DotCharter.Services.Infrastructure.Configuration;
using DotCharter.Services.State;

namespace DotCharter.Presentation.Screens.Editor;

/// <summary>
///     The nine judging settings as bound observables. Each one is read from the app config
///     once, here, and written back on every change. A run reads them when it starts, on the
///     UI thread; the worker never reads them.
/// </summary>
public sealed partial class LivePlayJudgingSettings : ObservableObject
{
    private readonly IConfigurationService _configService;
    private readonly ProjectState _projectState;

    [ObservableProperty] private bool _isSpeedLadderEnabled;
    [ObservableProperty] private bool _isDynamicDifficultyEnabled;
    [ObservableProperty] private int _hitWindowIndex = 1; // 0 lenient, 1 normal, 2 strict
    [ObservableProperty] private int _chordStrictnessIndex = 1; // 0 lenient, 1 standard, 2 strict
    // Judge with the CQT chart verifier (opt-in). The three contour judges below need it; bends are on by
    // default, slides (not measured on real DI) and vibrato (misses subtle vibrato) off. All apply at the next start.
    [ObservableProperty] private bool _useCqtVerifier;
    [ObservableProperty] private bool _judgeBends;
    [ObservableProperty] private bool _judgeSlides;
    [ObservableProperty] private bool _judgeVibrato;

    public LivePlayJudgingSettings(IConfigurationService configService, ProjectState projectState)
    {
        _configService = configService;
        _projectState = projectState;

        var config = _configService.LoadAppConfig();
        _isSpeedLadderEnabled = config.LivePlaySpeedLadderEnabled;
        _isDynamicDifficultyEnabled = config.LivePlayDynamicDifficulty;
        _hitWindowIndex = (int)LiveHitWindows.Parse(config.LivePlayHitWindow);
        _chordStrictnessIndex = (int)LivePlaySessionOptions.ParseChordStrictness(config.LivePlayChordStrictness);
        _useCqtVerifier = config.LivePlayUseCqtVerifier;
        _judgeBends = config.LivePlayJudgeBends;
        _judgeSlides = config.LivePlayJudgeSlides;
        _judgeVibrato = config.LivePlayJudgeVibrato;
        _projectState.PropertyChanged += OnProjectStateChanged;
    }

    /// <summary>The hit window a run judges with.</summary>
    public LiveHitWindowPreset HitWindow => (LiveHitWindowPreset)Math.Clamp(HitWindowIndex, 0, 2);

    /// <summary>False only when the active arrangement has nothing to level; the toggle then says why and the
    /// preference is kept. A one-level chart judges a generated ladder (<see cref="DynamicDifficultyLadder" />).</summary>
    public bool CanUseDynamicDifficulty => DynamicDifficultyLadder.CanLadder(_projectState.ActiveArrangement);

    /// <summary>Dynamic difficulty is on and will judge a generated ladder: the HUD says so.</summary>
    public bool IsDynamicDifficultyGenerated =>
        IsDynamicDifficultyOn && DynamicDifficultyLadder.IsGenerated(_projectState.ActiveArrangement);

    /// <summary>What the toggle shows and what a session starts with: the
    /// preference, but never "on" for a chart it cannot level.</summary>
    public bool IsDynamicDifficultyOn
    {
        get => IsDynamicDifficultyEnabled && CanUseDynamicDifficulty;
        set
        {
            if (CanUseDynamicDifficulty) IsDynamicDifficultyEnabled = value;
            else OnPropertyChanged();
        }
    }

    private void OnProjectStateChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        // Levels change with the arrangement or the active level, so these two cover every way the count moves.
        if (e.PropertyName is not (nameof(ProjectState.ActiveArrangement) or nameof(ProjectState.ActiveLevel))) return;
        OnPropertyChanged(nameof(CanUseDynamicDifficulty));
        OnPropertyChanged(nameof(IsDynamicDifficultyOn));
        OnPropertyChanged(nameof(IsDynamicDifficultyGenerated));
    }

    partial void OnIsSpeedLadderEnabledChanged(bool value) => SaveConfig(c => c.LivePlaySpeedLadderEnabled = value);

    partial void OnIsDynamicDifficultyEnabledChanged(bool value)
    {
        SaveConfig(c => c.LivePlayDynamicDifficulty = value);
        OnPropertyChanged(nameof(IsDynamicDifficultyOn));
        OnPropertyChanged(nameof(IsDynamicDifficultyGenerated));
    }

    partial void OnHitWindowIndexChanged(int value)
        => SaveConfig(c => c.LivePlayHitWindow = ((LiveHitWindowPreset)Math.Clamp(value, 0, 2)).ToString());

    partial void OnChordStrictnessIndexChanged(int value)
        => SaveConfig(c => c.LivePlayChordStrictness =
            ((LiveChordVoicingStrictness)Math.Clamp(value, 0, 2)).ToString());

    partial void OnUseCqtVerifierChanged(bool value) => SaveConfig(c => c.LivePlayUseCqtVerifier = value);

    partial void OnJudgeBendsChanged(bool value) => SaveConfig(c => c.LivePlayJudgeBends = value);

    partial void OnJudgeSlidesChanged(bool value) => SaveConfig(c => c.LivePlayJudgeSlides = value);

    partial void OnJudgeVibratoChanged(bool value) => SaveConfig(c => c.LivePlayJudgeVibrato = value);

    private void SaveConfig(Action<AppConfig> mutate)
    {
        var config = _configService.LoadAppConfig();
        mutate(config);
        _configService.SaveAppConfig(config);
    }
}
