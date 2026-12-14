using DotCharter.Presentation.Screens.Settings;
using DotCharter.UI.ViewModels.Editor;

namespace DotCharter.UI.ViewModels.PlayMode;

/// <summary>
///     Settings ▸ Play's way into the view models Play Mode's settings window
///     binds: Live Play for judging and practice, Play Mode for the tone
///     switches. Each setter goes through the view model's own property, so it
///     saves and live-applies exactly as a flip in Play Mode does. Both are
///     resolved on first use, so opening Settings does not build Play Mode.
/// </summary>
public sealed class PlayModeLiveSettings(Func<LivePlayViewModel> livePlay, Func<IPlayModeSettingsHost> playMode)
    : IPlayModeLiveSettings
{
    private LivePlayViewModel Live => livePlay();

    private IPlayModeSettingsHost Play => playMode();

    public int HitWindowIndex
    {
        get => Live.Judging.HitWindowIndex;
        set => Live.Judging.HitWindowIndex = value;
    }

    public int ChordStrictnessIndex
    {
        get => Live.Judging.ChordStrictnessIndex;
        set => Live.Judging.ChordStrictnessIndex = value;
    }

    public bool UseCqtVerifier
    {
        get => Live.Judging.UseCqtVerifier;
        set => Live.Judging.UseCqtVerifier = value;
    }

    public bool JudgeBends
    {
        get => Live.Judging.JudgeBends;
        set => Live.Judging.JudgeBends = value;
    }

    public bool JudgeSlides
    {
        get => Live.Judging.JudgeSlides;
        set => Live.Judging.JudgeSlides = value;
    }

    public bool JudgeVibrato
    {
        get => Live.Judging.JudgeVibrato;
        set => Live.Judging.JudgeVibrato = value;
    }

    public bool ShowDetectionMonitor
    {
        get => Live.ShowDetectionMonitor;
        set => Live.ShowDetectionMonitor = value;
    }

    public bool IsSpeedLadderEnabled
    {
        get => Live.Judging.IsSpeedLadderEnabled;
        set => Live.Judging.IsSpeedLadderEnabled = value;
    }

    public bool UseInGameTones
    {
        get => Play.UseInGameTones;
        set => Play.UseInGameTones = value;
    }

    public bool ShowGameplayToneHud
    {
        get => Play.ShowGameplayToneHud;
        set => Play.ShowGameplayToneHud = value;
    }
}
