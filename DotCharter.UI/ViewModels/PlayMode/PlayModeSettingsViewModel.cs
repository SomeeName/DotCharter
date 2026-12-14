using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DotCharter.Presentation.Screens.Settings;
using DotCharter.UI.ViewModels.Editor;
using DotCharter.Presentation.Shared;

namespace DotCharter.UI.ViewModels.PlayMode;

/// <summary>
///     The Play Mode settings window: opens from the launch screen and the pause
///     menu, so settings can be changed mid-song without leaving the paused run.
///     Exposed as <c>PlayModeViewModel.Settings</c>.
///     <para>
///         Its settings are <see cref="Sections" />: Settings pages narrowed to what
///         a run needs, drawn by the pages' own views over the pages' own tabs, and
///         saved the way Settings saves them (Save, or Cancel to put them back).
///         What this type adds is the window itself, the live mix levels, the
///         input meter and the latency chip, and re-arming the metronome and the
///         claps on a run that is already going once a Save lands.
///     </para>
/// </summary>
public sealed partial class PlayModeSettingsViewModel : ObservableObject, IDisposable, DotCharter.Presentation.Screens.PlayMode.IPlayModeOverlay
{
    private readonly ProjectState _projectState;
    private readonly ILocalizationService _localization;
    private readonly IConfigurationService? _configService;
    private readonly TransportViewModel? _transport;
    private readonly IAudioPlaybackService? _audio;

    private IPlayModeSettingsHost? _host;

    [ObservableProperty] private bool _isGameplaySettingsOpen;

    /// <summary>Shell collaborators are optional so the modal stays unit-testable
    /// without the editor; DI supplies all of them in the app.</summary>
    public PlayModeSettingsViewModel(
        ProjectState projectState,
        ILocalizationService localization,
        CuratedSettingsViewModel sections,
        IConfigurationService? configService = null,
        TransportViewModel? transport = null,
        IAudioPlaybackService? audio = null)
    {
        _projectState = projectState;
        _localization = localization;
        Sections = sections;
        Sections.Closed += OnSectionsClosed;
        _configService = configService;
        _transport = transport;
        _audio = audio;
    }

    /// <summary>The window's sections: Settings pages narrowed to what a run needs, saved as Settings saves.</summary>
    public CuratedSettingsViewModel Sections { get; }

    /// <summary>Ties the modal to the Play Mode that hosts it. Called once, by
    /// <c>PlayModeViewModel</c>'s constructor.</summary>
    internal void AttachHost(IPlayModeSettingsHost host) => _host = host;

    bool DotCharter.Presentation.Screens.PlayMode.IPlayModeOverlay.IsOpen => IsGameplaySettingsOpen;

    /// <summary>Esc closes the modal like its Cancel.</summary>
    public bool TryClose()
    {
        if (!IsGameplaySettingsOpen) return false;
        IsGameplaySettingsOpen = false;
        return true;
    }

    [RelayCommand]
    private void OpenGameplaySettings()
    {
        // Loads every section's tab from disk and takes the baseline Save and
        // Cancel measure against, as Settings does when it opens.
        Sections.Open();
        IsGameplaySettingsOpen = true;

        // One synchronous tick so the meter and the latency chip are populated
        // in the FIRST frame; the view's timer takes over from there.
        PollGameplaySettingsMeters();
    }

    /// <summary>The deep escape hatch: leave the curated overlay for the full
    /// editor Settings surface (for anything this menu doesn't expose). The shell
    /// owns the tab swap, so the host forwards it.</summary>
    [RelayCommand]
    private void OpenFullSettings()
    {
        IsGameplaySettingsOpen = false;
        _host?.OpenFullSettings();
    }

    private bool _closedBySections;

    private void OnSectionsClosed(object? sender, EventArgs e)
    {
        _closedBySections = true;
        IsGameplaySettingsOpen = false;
        _closedBySections = false;
        ApplyGameplaySettingsToLiveRun();
    }

    partial void OnIsGameplaySettingsOpenChanged(bool value)
    {
        // Closing any other way (the close button, Esc, Full settings) leaves
        // the edits unsaved, so it puts them back, as leaving Settings does.
        if (value || _closedBySections) return;
        Sections.CancelCommand.Execute(null);
    }

    /// <summary>
    ///     Re-arms the two per-RUN audio toggles this overlay owns onto the run
    ///     that is already going.
    ///     <para>
    ///         The overlay opens from the PAUSE menu precisely so settings can be
    ///         changed mid-song without leaving the run — but the metronome and
    ///         the claps are armed once, in <c>BeginGameplay</c>, from AppConfig.
    ///         Persisting alone therefore left a mid-run flip doing nothing at all
    ///         until the NEXT run: the player turns the metronome on where they
    ///         need it, resumes, and hears silence.
    ///     </para>
    ///     <para>
    ///         Gated on <see cref="IPlayModeSettingsHost.RunSideEffectsApplied" /> —
    ///         the run chain's flag that says a run's side effects are live.
    ///         Writing these outside a run would arm the EDITOR's metronome
    ///         (<c>AudioPlaybackCoordinator</c> ORs the two toggles), which is not
    ///         this overlay's to touch, and <c>EndRunSideEffects</c> clears both on
    ///         the way out either way.
    ///     </para>
    /// </summary>
    private void ApplyGameplaySettingsToLiveRun()
    {
        if (_host is not { RunSideEffectsApplied: true } host || _transport == null || _configService == null) return;
        var config = _configService.LoadAppConfig();
        _transport.GameplayMetronomeActive = config.GameplayMetronomeEnabled;
        _transport.GameplayClapsActive = config.GameplayClapsEnabled;
        // …and the PRACTICE SPEED row, which is the same shape: the overlay's
        // Speed picker binds PracticeSpeedPercent, and the only place that
        // reaches the transport is BeginGameplay. Slowing the song down from the
        // pause menu — the reason a player opens this overlay mid-run at all —
        // therefore did nothing until the NEXT run. Clamped exactly as
        // BeginGameplay clamps it, and the run's own RunSideEffects speed baseline is
        // untouched, so the unwind still restores the editor's speed.
        _transport.PlaybackSpeed = Math.Clamp(host.PracticeSpeedPercent, 25, 100) / 100.0;
    }

    public void Dispose()
    {
        Sections.Closed -= OnSectionsClosed;
        _host = null;
    }

    // ── The live input meter ─────────────────────────────────────────────────

    /// <summary>Capture peak of the guitar input, in dBFS.
    /// <see cref="double.NegativeInfinity" /> is silence. Fed by
    /// <see cref="SampleInputLevel" /> from <c>PlayModeView</c>'s own timer while
    /// the modal or the Get Ready screen is up — the SAME capture tap the menu
    /// backdrop's EQ bars read, so there is no second audio pump. Get Ready's
    /// input row binds this same value.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GameplayInputLevelText))]
    private double _gameplayInputLevelDb = double.NegativeInfinity;

    /// <summary>The mono readout beside the meter. Silence prints an em dash
    /// rather than "-∞ dB", which is machine noise, not information.</summary>
    public string GameplayInputLevelText =>
        double.IsNegativeInfinity(GameplayInputLevelDb) || GameplayInputLevelDb <= InputMeterFloorDb
            ? _localization["PlayMode_GS_NoSignal"]
            : _localization.Format("PlayMode_GS_InputLevelValue", GameplayInputLevelDb);

    /// <summary>Below this the meter reads "no signal". −60 dBFS is far under
    /// any real noise floor a DI or an interface produces, so it separates
    /// "quiet" from "nothing is arriving".</summary>
    internal const double InputMeterFloorDb = -60.0;

    /// <summary>Linear capture peak (0..1) → dBFS. Pure, so the mapping is
    /// pinned without an audio device: a zero peak is silence, not 0 dB, and
    /// getting that backwards lights every bar red on a dead input.</summary>
    internal static double PeakToDb(float peak) =>
        LevelScale.GainToDb(peak, double.NegativeInfinity);

    /// <summary>One read of the input tap into <see cref="GameplayInputLevelDb" />.
    /// The modal's poll and Get Ready's poll both call it.</summary>
    internal void SampleInputLevel() => GameplayInputLevelDb = PeakToDb(_host?.ReadBackdropInputPeak() ?? 0f);

    // ── The latency chip (nav footer) ────────────────────────────────────────

    /// <summary>The engine's real output latency, in ms. Zero means no engine /
    /// no device — never a fabricated "12 ms".</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GameplayLatencyText))]
    [NotifyPropertyChangedFor(nameof(IsGameplayLatencyGood))]
    [NotifyPropertyChangedFor(nameof(IsGameplayLatencyHigh))]
    [NotifyPropertyChangedFor(nameof(IsGameplayLatencyUnknown))]
    private double _gameplayLatencyMs;

    /// <summary>Over this the chip turns amber: it is not a failure, it is a
    /// number that costs you something and you should know about it. Under it,
    /// green.</summary>
    internal const double LatencyWarnMs = 15.0;

    public bool IsGameplayLatencyUnknown => GameplayLatencyMs <= 0;
    public bool IsGameplayLatencyGood => GameplayLatencyMs is > 0 and <= LatencyWarnMs;
    public bool IsGameplayLatencyHigh => GameplayLatencyMs > LatencyWarnMs;

    public string GameplayLatencyText =>
        IsGameplayLatencyUnknown
            ? _localization["PlayMode_GS_NoDevice"]
            : _localization.Format("PlayMode_GS_LatencyChip", GameplayLatencyMs);

    /// <summary>What the audio engine is actually running right now — negotiated
    /// rate, negotiated buffer and the latency that follows from them. Read back
    /// from the engine, never from the config, because the two disagree exactly
    /// when the user needs to know.</summary>
    public string GameplayEngineSummary
    {
        get
        {
            if (_audio == null) return _localization["PlayMode_GS_NoDevice"];
            var rate = _audio.ActiveSampleRate;
            var frames = _audio.ActualBufferFrames;
            if (rate <= 0 || frames <= 0) return _localization["PlayMode_GS_NoDevice"];
            return _localization.Format(
                "PlayMode_GS_EngineSummary", rate / 1000.0, frames, _audio.MeasuredOutputLatencyMs);
        }
    }

    /// <summary>Counts how many times the view has driven the meters. The poll
    /// is the one thing here with a clock in it, so this is the seam that lets a
    /// test assert it runs while the modal is open and NOT while it is
    /// closed.</summary>
    internal int GameplaySettingsMeterPolls { get; private set; }

    /// <summary>
    /// One tick of the modal's meters, driven by <c>PlayModeView</c>'s own
    /// timer. It is a no-op while the modal is closed, which is what makes the
    /// timer's own gating a belt-and-braces rather than the only guard.
    /// </summary>
    public void PollGameplaySettingsMeters()
    {
        if (!IsGameplaySettingsOpen) return;
        GameplaySettingsMeterPolls++;

        SampleInputLevel();
        GameplayLatencyMs = _audio?.MeasuredOutputLatencyMs ?? 0;
    }
}
