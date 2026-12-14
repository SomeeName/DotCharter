// What a run asks of the shell around it: which surface to show, where to go, the pause backdrop; implemented by PlayModeViewModel.

namespace DotCharter.Presentation.Screens.PlayMode;

public interface IRunShell
{
    void ShowEditorSurface();

    void ShowPlayModeSurface();

    /// <summary>Switches surfaces but keeps the gameplay chrome hidden behind the pause or fail overlay.</summary>
    void ShowPauseSurface();

    void GoHome();

    void ExitToEditor();

    void OpenRiffRepeater();

    /// <summary>Captures the window as the frozen backdrop of a pause or a fail.</summary>
    void FreezeBackdrop();

    void ClearBackdrop();
}
