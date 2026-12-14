using CommunityToolkit.Mvvm.Input;
using DotCharter.Presentation.Contracts.Shell;
using DotCharter.Presentation.Navigation;
using DotCharter.Tone.Infrastructure.Configuration;
using DotCharter.Tone.Logging;

namespace DotCharter.Presentation.Screens.PlayMode;

/// <summary>The app-side steps Play Mode's launch needs, as the shell supplies them.</summary>
/// <param name="OpenSong">Loads a song by its statistics key and opens Get ready on the recorded arrangement.</param>
/// <param name="SeparateStems">Tools ▸ Separate Stems, the same run with the same prompts.</param>
/// <param name="RefreshStemAvailability">Tells Get ready that stems may now be muted.</param>
/// <param name="EndRun">Stops the live run and the transport, which leads on to the results.</param>
public sealed record PlayModeLaunchSteps(
    Func<string, string, Task> OpenSong,
    Func<Task> SeparateStems,
    Action RefreshStemAvailability,
    Action EndRun);

/// <summary>
///     Playing a song from the shell: opening it on Play Mode, the backing-track stems, the HUD's pause and end
///     buttons, and the surface each step of a run lands on.
/// </summary>
public sealed partial class PlayModeLaunch
{
    private readonly ShellNavigator _navigator;
    private readonly RunController _run;
    private readonly PlayModeLaunchSteps _steps;
    private readonly IGameplayPresentationSwitch _presentation;
    private readonly IAppLogger _logger;

    public PlayModeLaunch(ShellNavigator navigator, RunController run, PlayModeLaunchSteps steps,
        IGameplayPresentationSwitch presentation, IAppLogger logger)
    {
        _navigator = navigator;
        _run = run;
        _steps = steps;
        _presentation = presentation;
        _logger = logger;
    }

    public async Task PlaySongAsync(string songKey, string arrangementName)
    {
        await _steps.OpenSong(songKey, arrangementName);
        _navigator.Show(ShellDestination.Play);
    }

    /// <summary>Pre-play "backing track" setup: the normal stem separation, then Get ready learns stems exist.</summary>
    public async Task SeparateStemsForPlayAsync()
    {
        await _steps.SeparateStems();
        _steps.RefreshStemAvailability();
    }

    /// <summary>
    ///     Get ready's request. Observed, not fire-and-forget: a faulted separation surfaced only through
    ///     UnobservedTaskException made the Play Mode button look dead.
    /// </summary>
    public async void OnStemSeparationRequested()
    {
        try
        {
            await SeparateStemsForPlayAsync();
        }
        catch (Exception ex)
        {
            _logger.Error(AppLogCategory.Audio, "Play Mode stem separation failed", ex);
        }
    }

    public void ShowEditor()
    {
        _presentation.IsGameplayPresentation = false;
        _navigator.Show(ShellDestination.Chart);
    }

    /// <summary>A project opened from anywhere ends the run and shows it in the editor.</summary>
    public void ShowEditorForProjectOpen()
    {
        _run.EndForProjectOpen();
        ShowEditor();
    }

    /// <summary>Start's button, Esc on Song Select and the pause menu's Home all land on Home.</summary>
    public void GoHome()
    {
        _presentation.IsGameplayPresentation = false;
        _navigator.Show(ShellDestination.Home);
    }

    /// <summary>A run plays in the editor surface, presented with the highway and HUD only; the results end it.</summary>
    public void ShowEditorSurface()
    {
        _navigator.Show(ShellDestination.Chart);
        _presentation.IsGameplayPresentation = true;
    }

    public void ShowPlayModeSurface()
    {
        _presentation.IsGameplayPresentation = false;
        _navigator.Show(ShellDestination.Play);
    }

    /// <summary>The pause swaps to the Play Mode surface WITHOUT restoring the chrome: its menu floats over the backdrop.</summary>
    public void ShowPauseSurface() => _navigator.Show(ShellDestination.Play);

    /// <summary>HUD pause button: same as Esc during gameplay.</summary>
    [RelayCommand]
    private void PauseGameplayRun()
    {
        if (!_presentation.IsGameplayPresentation) return;
        _run.PauseGameplay();
    }

    /// <summary>HUD "end run" button: straight to the results.</summary>
    [RelayCommand]
    private void EndGameplayRun()
    {
        if (!_presentation.IsGameplayPresentation) return;
        _steps.EndRun();
    }
}

/// <summary>Whether a run is presented in the editor surface (highway and HUD only, the charting chrome collapsed).</summary>
public interface IGameplayPresentationSwitch
{
    bool IsGameplayPresentation { get; set; }
}
