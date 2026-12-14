using DotCharter.Presentation.Screens.Dialogs;
using DotCharter.Services.Import.Audio;
using DotCharter.Services.Session;

namespace DotCharter.UI.ViewModels.Shell;

/// <summary>
///     "Attach audio…": picks a song file and attaches it to the open project, then offers a tuning correction when the
///     song is off A440 (nothing changes without the click). File ▸ Attach audio and the Mixer's song strip both run it.
/// </summary>
public sealed class AudioAttachFlow(
    IProjectSessionService session,
    ILocalizationService localization,
    IAppLogger logger,
    IFileStorageService fileStorage,
    ReferencePitchOffer? referencePitchOffer)
{
    public async Task RunAsync()
    {
        var path = await fileStorage.OpenFilePickerAsync(
            localization["Picker_SelectAudioFile"],
            [new FilePickerFilter(localization["Picker_AudioFiles"], AudioFileTypes.PickerPatterns), FilePickerFilters.AllFiles],
            session.AppConfig.LastAudioDir);

        if (string.IsNullOrEmpty(path))
        {
            logger.Info(AppLogCategory.Audio, "Attach audio canceled at the file picker.");
            return;
        }

        if (await session.AttachAudioAsync(path) && referencePitchOffer != null) await referencePitchOffer.OfferAsync();
    }
}
