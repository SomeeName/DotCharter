using DotCharter.Presentation.Screens.Dialogs;
using DotCharter.Services.Audio.StemSeparation.Cache;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Library;
using DotCharter.Services.Session;

namespace DotCharter.UI.ViewModels.Shell;

/// <summary>
///     The app's own audio commands for an accepted MCP proposal (<see cref="IProjectMediaCommands" />): File ▸ Attach audio
///     (<see cref="IProjectSessionService.AttachAudioAsync" />), File ▸ Audio from YouTube (<see cref="YoutubeAudioLauncher" />,
///     the dialog with the URL filled in; null when the build leaves it out) and Tools ▸ Separate Stems
///     (<see cref="StemSeparationViewModel" />). Stems are never made when any stem archive exists for the song, over stems the
///     song already has, or into a stems folder that already holds files, so nothing is ever regenerated or overwritten.
/// </summary>
internal sealed class ProjectMediaCommands(
    IProjectSessionService session,
    ProjectState state,
    Func<StemSeparationViewModel> stems,
    StemCacheCoordinator? stemCache = null,
    YoutubeAudioLauncher? youtube = null) : IProjectMediaCommands
{
    public string? YoutubeRefusal(string url) => youtube is null ? "audio from YouTube is not available in this build" : youtube.Refusal(url);

    /// <summary>The song's archive file in the stem cache, stale or not, readable or not; null when there is none.</summary>
    private string? StemArchiveFile()
    {
        if (stemCache is null || SongAudio() is not { } audio) return null;
        var songId = state.CurrentSongIdentity;
        var identity = LibrarySongIdentity.IsLibrary(songId)
            ? StemCacheIdentity.ForLibrary(songId, audio)
            : StemCacheIdentity.ForAudioFile(audio);
        return stemCache.ArchiveFileFor(identity, audio);
    }

    public string? StemsRefusal()
    {
        if (state.ActiveProject is not { } project) return "no chart is open";
        if (SongAudio() is null) return "the song has no audio file to separate";
        if (StemArchiveFile() is not null)
            return "a stem archive already exists for this song; the charter can redo stems from Tools > Separate Stems in the app";
        if (project.Stems.Count > 0) return "the song already has stems; stems are never made again or overwritten";
        if (ProjectAudioLocator.StemFolderHoldsFiles(state.CurrentProjectPath, state.CurrentAudioFileName))
            return "the song's stems folder already holds files; nothing there is overwritten";
        return stems().Running is not null ? "a stem separation is already running" : null;
    }

    public Task<bool> AttachAudioAsync(string filePath) => session.AttachAudioAsync(filePath);

    public Task<bool> AttachYoutubeAudioAsync(string url) => youtube is null ? Task.FromResult(false) : youtube.OpenAsync(url);

    public async Task<bool> SeparateStemsAsync()
    {
        if (StemsRefusal() is not null) return false;
        var separation = stems();
        var outcome = await separation.SeparateAsync(null, CancellationToken.None);
        separation.ReportRefusal(outcome);
        return outcome.ProducedStems;
    }

    private string? SongAudio() => ProjectAudioLocator.TryResolve(state.CurrentProjectPath, state.CurrentAudioFileName);
}
