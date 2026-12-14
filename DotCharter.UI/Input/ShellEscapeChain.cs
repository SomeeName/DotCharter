using DotCharter.Presentation.Navigation;
using DotCharter.Presentation.Shared;
using DotCharter.UI.ViewModels.Editor;
using DotCharter.UI.ViewModels.PlayMode;
using DotCharter.UI.ViewModels.Shell;

namespace DotCharter.UI.Input;

/// <summary>The surfaces the Esc chain walks, top to bottom.</summary>
public sealed record ShellEscapeLayers(
    IAppDialogService Dialogs,
    SettingsSession Settings,
    ToneRigViewModel ToneRig,
    PlayModeViewModel PlayMode,
    ShellDialogsViewModel ShellDialogs,
    IChartPenService Pen,
    ChartEditorViewModel ChartEditor);

/// <summary>
///     The app's one Esc chain: the top dialog, then the rig's layers, Play Mode's overlays and run, the
///     top-level surface's own step back, the editor's inline edits, and last the chart selection.
/// </summary>
public sealed class ShellEscapeChain(
    ShellEscapeLayers layers,
    ShellNavigator navigator,
    IGameplayPresentationSwitch presentation,
    IAppLogger logger)
{
    public void HandleEscapeKey()
    {
        var (dialogs, settings, toneRig, playMode, shellDialogs, pen, chartEditor) = layers;
        // Settings is hosted as an embedded "tab" rather than a true modal
        // dialog, so we deliberately skip it here — Esc inside Settings would
        // otherwise close the whole panel and surprise the user (it's also
        // very easy to fat-finger Esc while editing keybinds). Users can
        // leave Settings via the side-rail or the Close button.
        if (dialogs.CloseTopDialog() is { } closed)
        {
            logger.Info(AppLogCategory.Input, $"Escape pressed; closing dialog {closed}.");
        }
        else if (settings.IsOpen)
        {
            logger.Trace(AppLogCategory.Input, "Escape pressed inside Settings; ignored.");
        }
        else if (toneRig.IsPedalboardOpen && toneRig.Pedalboard?.Browser.IsDeleteConfirmOpen == true)
        {
            // The tone-delete confirmation is the other modal on the rig: Esc
            // keeps the tone and closes it, like its Cancel.
            logger.Info(AppLogCategory.Input, "Escape pressed; cancelling the tone delete confirmation.");
            toneRig.Pedalboard.Browser.CancelDelete();
        }
        else if (toneRig.IsPedalboardOpen && toneRig.Pedalboard?.Browser.IsSaveDialogOpen == true)
        {
            // The "save as new" modal sits ON TOP of the pedalboard — Esc closes
            // that first; only a second Esc dismisses the whole overlay.
            logger.Info(AppLogCategory.Input, "Escape pressed; cancelling the pedalboard save dialog.");
            toneRig.Pedalboard.Browser.IsSaveDialogOpen = false;
        }
        else if (toneRig.IsPedalboardOpen && toneRig.Pedalboard?.IsBrowserOpen == true)
        {
            // …and the TONE BROWSER drawer is the layer between them: it opens
            // over the board, and the save modal opens over IT. This rung was
            // missing HERE and present in `RunController.TryCloseOverlay`,
            // over the SAME `PedalboardViewModel` singleton — so browsing tones
            // in the chart editor and pressing Esc threw away the whole rig
            // overlay, while the identical gesture in Play Mode closed only the
            // drawer. Esc walks the three down in the order they were stacked,
            // in both hosts.
            logger.Info(AppLogCategory.Input, "Escape pressed; closing the editor tone browser drawer.");
            toneRig.Pedalboard.IsBrowserOpen = false;
        }
        else if (toneRig.IsPedalboardOpen)
        {
            // The editor's tone-rig pedalboard overlay is the topmost editor
            // surface — Esc dismisses it before falling through to clearing the
            // chart selection.
            logger.Info(AppLogCategory.Input, "Escape pressed; closing the editor pedalboard overlay.");
            toneRig.IsPedalboardOpen = false;
        }
        else if (playMode.Run.TryCloseOverlay())
        {
            // A Play Mode overlay (Amp/FX, gameplay settings, planner)
            // was open — Esc dismisses it before falling through to pause or
            // back-navigation (matters most for Amp/FX opened over the pause
            // menu, where Esc would otherwise resume the run underneath it).
            logger.Info(AppLogCategory.Input, "Escape pressed; closing Play Mode overlay.");
        }
        else if (presentation.IsGameplayPresentation || playMode.IsPausedScreen || playMode.IsFailedScreen)
        {
            // Esc during a game run = Rocksmith-style pause menu; Esc on the
            // pause menu = resume; Esc on the fail-out overlay = quit (the run
            // is already over — NavigateBack owns that route).
            logger.Info(AppLogCategory.Input, "Escape pressed during gameplay; toggling pause.");
            if (playMode.IsFailedScreen) playMode.Run.NavigateBack();
            else if (playMode.IsPausedScreen) playMode.Run.ResumeGameplayCommand.Execute(null);
            else playMode.Run.PauseGameplay();
        }
        // Esc on the LAUNCH screen does not quit the application: Esc
        // is the key you press to back out of things, and having the one screen
        // where nothing is open answer it by closing the program turns a reflex
        // into a way to lose your place. Quitting stays on the window's own
        // close button and File → Exit, both of which run the
        // unsaved-changes prompt. The footer prints no hint for it — a printed
        // shortcut that does nothing is worse than no shortcut.
        else if (navigator.IsHomeVisible)
        {
            // Home sits one step past Play Mode's Start screen; Esc goes back to it.
            logger.Info(AppLogCategory.Input, "Escape pressed on Home; back to the Start screen.");
            playMode.CurrentScreen = PlayModeScreen.Start;
            navigator.Show(DotCharter.Presentation.Contracts.Shell.ShellDestination.Play);
        }
        else if (navigator.IsPlayModeVisible)
        {
            // Inside Play Mode, Esc walks one screen back.
            logger.Info(AppLogCategory.Input, "Escape pressed in Play Mode; navigating back.");
            playMode.Run.NavigateBack();
        }
        else if (shellDialogs.InlineEdit.Lyric.IsOpen)
        {
            shellDialogs.InlineEdit.Lyric.Cancel();
        }
        else if (pen.RevertPendingEntry())
        {
            // The keyboard pen has an in-progress fret entry — Esc reverts it
            // (audit 03 §6.3 step 3: the commit is implicit, Esc is the undo of
            // the digits you just typed). Sits directly ahead of "clear the
            // selection" because reverting must not also drop the target you
            // were typing onto. RevertPendingEntry claims the key ONLY when it
            // actually reverted, so with no entry pending this branch is
            // invisible and Esc behaves exactly as it always has.
            logger.Info(AppLogCategory.Input, "Escape pressed; reverted the pen's in-progress fret entry.");
        }
        else
        {
            logger.Info(AppLogCategory.Input, "Escape pressed; clearing chart selections.");
            chartEditor.Selection.ClearSelections();
        }
    }
}
