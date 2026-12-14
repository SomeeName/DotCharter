namespace DotCharter.Presentation.Screens.PlayMode;

/// <summary>Screens inside the Play Mode surface.</summary>
public enum PlayModeScreen
{
    Start,
    SongSelect,

    TuningCheck,
    Countdown,
    Playing,
    Paused,

    /// <summary>The rock meter ran out and the run is over; shown over a frozen highway frame like <see cref="Paused"/>.</summary>
    Failed,
    Results
}
