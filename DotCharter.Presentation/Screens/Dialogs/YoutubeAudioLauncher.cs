using DotCharter.Localization;
using DotCharter.Presentation.Contracts.Dialogs;
using DotCharter.Presentation.Dialogs;
using DotCharter.Services.Import.Youtube;
using DotCharter.Tone.Infrastructure.Configuration;
using DotCharter.Tone.Logging;
using DotCharter.Services.Session;
using DotCharter.Services.State;

namespace DotCharter.Presentation.Screens.Dialogs;

/// <summary>
/// File ▸ Audio from YouTube: the no-project guard, the dialog, then — once it has
///     closed — the same attach as File ▸ Attach audio on the downloaded audio. A download the
///     attach does not keep (the user declines to replace the song audio) is deleted again.
/// </summary>
public sealed class YoutubeAudioLauncher(
    IDialogs dialogs,
    ProjectState state,
    IProjectSessionService session,
    ILocalizationService localization,
    IAppLogger logger,
    ReferencePitchOffer? referencePitchOffer = null,
    YoutubeAudioDownload? download = null)
{
    /// <summary>True when the download was attached; <paramref name="url" /> (an MCP proposal) only fills the dialog's address.</summary>
    public async Task<bool> OpenAsync(string? url = null)
    {
        if (state.ActiveProject == null)
        {
            logger.Info(AppLogCategory.Import, "Audio from YouTube refused: no project is open.");
            state.SetMessage(localization["Status_YoutubeAudioNoProject"]);
            return false;
        }

        if (await dialogs.ShowAsync<IYoutubeAudioScreen, string?>(url is null ? null : screen => screen.Url = url) is not { } path)
        {
            state.SetMessage(localization["Dialog_YoutubeAudio_Canceled"], StatusSeverity.Warning);
            return false;
        }

        if (await session.AttachAudioAsync(path))
        {
            // The same A440 offer as File > Attach audio; nothing changes without the click.
            if (referencePitchOffer != null) await referencePitchOffer.OfferAsync();
            return true;
        }


        logger.Info(AppLogCategory.Import, $"The YouTube download was not attached; deleting '{path}'.");
        YoutubeAudioDownload.Discard(path);
        return false;
    }

    /// <summary>Why an MCP proposal cannot open the dialog on <paramref name="url" />, in plain English, or null.</summary>
    public string? Refusal(string url) =>
        download is null ? "audio from YouTube is not available in this build"
        : !download.IsAvailable ? "yt-dlp or ffmpeg is not installed; the charter sets them up in Settings"
        : YoutubeUrl.TryNormalize(url) is null ? "that is not a YouTube video URL"
        : null;
}
