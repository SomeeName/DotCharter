namespace DotCharter.Presentation.Screens.Settings;

/// <summary>The values Play Mode's own settings window edits, as its live view models hold them. Settings ▸ Play
/// reads and writes through this, so both surfaces show and change the same value.</summary>
public interface IPlayModeLiveSettings
{
    int HitWindowIndex { get; set; }

    int ChordStrictnessIndex { get; set; }

    bool UseCqtVerifier { get; set; }

    bool JudgeBends { get; set; }

    bool JudgeSlides { get; set; }

    bool JudgeVibrato { get; set; }

    bool ShowDetectionMonitor { get; set; }

    bool IsSpeedLadderEnabled { get; set; }

    bool UseInGameTones { get; set; }

    bool ShowGameplayToneHud { get; set; }
}

/// <summary>The resume-rewind picker rows: off, 1 s, 1.5 s and 2 s. Settings ▸ Play and Play Mode's own window share this one map.</summary>
public static class GameplayResumeRewindRows
{
    public static int IndexToMs(int index) => index switch
    {
        1 => 1000,
        2 => 1500,
        3 => 2000,
        _ => 0
    };

    // An unknown positive value rounds to the nearest step, so a hand-edited config value still shows.
    public static int MsToIndex(int ms) => ms switch
    {
        <= 0 => 0,
        < 1250 => 1,
        < 1750 => 2,
        _ => 3
    };
}
