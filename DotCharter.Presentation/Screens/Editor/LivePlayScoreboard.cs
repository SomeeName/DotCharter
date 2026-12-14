// LivePlayScoreboard: the Live Play HUD's numbers - score, streak, multiplier, accuracy, the hit tallies, the last verdict and timing cue, and the practice profile's bests.

using CommunityToolkit.Mvvm.ComponentModel;
using DotCharter.Services.Audio.LivePlay;

namespace DotCharter.Presentation.Screens.Editor;

/// <summary>
///     The bound scoreboard of a Live Play run. Written only on the UI thread: from the
///     worker's tick snapshot (<see cref="Apply" />) or straight from the session stats when
///     a UI-side operation changed them (<see cref="ApplyStats" />).
/// </summary>
public sealed partial class LivePlayScoreboard : ObservableObject
{
    [ObservableProperty] private long _score;
    [ObservableProperty] private int _streak;
    [ObservableProperty] private int _bestStreak;
    [ObservableProperty] private int _multiplier = 1;
    /// <summary>Opens at 0, not 100: nothing has been judged yet, and
    /// <c>AccuracyMath</c> decides what 0/0 means for every readout in the app.</summary>
    [ObservableProperty] private double _accuracyPercent;
    [ObservableProperty] private int _hits;
    [ObservableProperty] private int _misses;
    [ObservableProperty] private int _totalSounds;
    // Timing-tier breakdown. May not sum to Hits: CQT pull-verified hits carry no tier.
    [ObservableProperty] private int _perfectCount;
    [ObservableProperty] private int _greatCount;
    [ObservableProperty] private int _goodCount;
    [ObservableProperty] private string _lastFeedback = string.Empty;
    [ObservableProperty] private bool _lastWasHit;
    /// <summary>EARLY/LATE for the last judgment, or empty when the player was inside
    /// the on-time band or the judgment carries no honest attack time.</summary>
    [ObservableProperty] private string _lastTimingLabel = string.Empty;
    [ObservableProperty] private bool _lastTimingIsEarly;
    [ObservableProperty] private bool _lastTimingIsLate;
    [ObservableProperty] private long _bestScore;
    [ObservableProperty] private double _masteryPercent;
    [ObservableProperty] private double _bestAccuracyPercent;
    /// <summary>Bumped when the practice profile changes so the progress sparkline repaints.</summary>
    [ObservableProperty] private int _profileVersion;

    /// <summary>Stored session history of the current song + arrangement, oldest first.</summary>
    public IReadOnlyList<PracticeSessionRecord> ProfileSessions { get; private set; } =
        Array.Empty<PracticeSessionRecord>();

    /// <summary>UI-thread stats publish for the operations that change stats synchronously.</summary>
    public void ApplyStats(LivePlayStats stats)
    {
        Score = stats.Score;
        Streak = stats.Streak;
        BestStreak = stats.BestStreak;
        Multiplier = stats.Multiplier;
        Hits = stats.Hits;
        Misses = stats.Misses;
        TotalSounds = stats.TotalSounds;
        PerfectCount = stats.PerfectCount;
        GreatCount = stats.GreatCount;
        GoodCount = stats.GoodCount;
        AccuracyPercent = Math.Round(stats.Accuracy * 100.0, 1);
    }

    /// <summary>Applies the scoreboard part of a worker tick snapshot.</summary>
    public void Apply(LivePlayTickUiState ui)
    {
        if (ui.HasStats)
        {
            Score = ui.Score;
            Streak = ui.Streak;
            BestStreak = ui.BestStreak;
            Multiplier = ui.Multiplier;
            Hits = ui.Hits;
            Misses = ui.Misses;
            TotalSounds = ui.TotalSounds;
            PerfectCount = ui.PerfectCount;
            GreatCount = ui.GreatCount;
            GoodCount = ui.GoodCount;
            AccuracyPercent = ui.AccuracyPercent;
        }

        if (ui.HasVerdict)
        {
            LastWasHit = ui.LastWasHit;
            LastFeedback = ui.LastFeedback;
        }

        if (ui.HasTiming)
        {
            LastTimingIsEarly = ui.TimingEarly;
            LastTimingIsLate = ui.TimingLate;
            LastTimingLabel = ui.TimingLabel;
        }
    }

    /// <summary>A run started: no verdict shown yet.</summary>
    public void ClearFeedback() => LastFeedback = string.Empty;

    /// <summary>Shows the bests of the practice profile just loaded or recorded.</summary>
    public void ApplyProfile(PracticeArrangementProfile profile)
    {
        BestScore = profile.BestScore;
        MasteryPercent = profile.MasteryPercent;
        BestAccuracyPercent = Math.Round(profile.BestAccuracy * 100.0, 1);
        ProfileSessions = profile.Sessions;
        OnPropertyChanged(nameof(ProfileSessions));
        ProfileVersion++;
    }
}
