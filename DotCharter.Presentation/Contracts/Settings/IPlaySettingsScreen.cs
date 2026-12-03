using System.ComponentModel;

namespace DotCharter.Presentation.Contracts.Settings;

/// <summary>
///     Settings ▸ Play: how a Play Mode run sounds, how it is judged, the practice
///     help, and what its highway shows. Play Mode's own settings modal writes
///     the sound values too, so the rows read the saved state each time Settings opens.
/// </summary>
public interface IPlaySettingsScreen : INotifyPropertyChanged
{
    /// <summary>0 off, then 2, 4 and 8 beats.</summary>
    int GameplayCountInIndex { get; set; }

    bool GameplayMetronomeEnabled { get; set; }

    bool GameplayClapsEnabled { get; set; }

    bool GameplayRockMeterEnabled { get; set; }

    bool UseInGameTones { get; set; }

    /// <summary>0 lenient, 1 normal, 2 strict; Live Play's own value, the one Play Mode's window shows.</summary>
    int HitWindowIndex { get; set; }

    /// <summary>0 lenient, 1 standard, 2 strict.</summary>
    int ChordStrictnessIndex { get; set; }

    bool UseCqtVerifier { get; set; }

    bool JudgeBends { get; set; }

    bool JudgeSlides { get; set; }

    bool JudgeVibrato { get; set; }

    bool ShowDetectionMonitor { get; set; }

    /// <summary>0 off, then 1, 1.5 and 2 seconds.</summary>
    int ResumeRewindIndex { get; set; }

    bool IsSpeedLadderEnabled { get; set; }

    bool ShowGameplayToneHud { get; set; }

    /// <summary>String order: 0 Rocksmith (low string on top), 1 Tab (low string at the bottom). The run's own, separate
    /// from the editor's.</summary>
    int StringOrderIndex { get; set; }

    /// <summary>Row and group keys the current search filters OUT. Empty when there is no query.</summary>
    IReadOnlySet<string> HiddenKeys { get; }
}
