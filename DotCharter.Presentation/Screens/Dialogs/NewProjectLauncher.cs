using DotCharter.Localization;
using DotCharter.Presentation.Contracts.Dialogs;
using DotCharter.Presentation.Dialogs;
using DotCharter.Services.Import.Audio;
using DotCharter.Services.Infrastructure.Configuration;
using DotCharter.Services.Session;
using DotCharter.Services.State;
using DotCharter.Tone.Infrastructure.Storage;

namespace DotCharter.Presentation.Screens.Dialogs;

/// <summary>File ▸ New project: the audio picker first, then the dialog on that audio, then — once the
///     dialog has closed, so the native folder picker is never under the overlay —
///     <see cref="NewProjectCreator" /> on its answer. A chart is timed to its song, so cancelling the
///     audio picker opens nothing.</summary>
public sealed class NewProjectLauncher(
    IDialogs dialogs,
    NewProjectCreator creator,
    IFileStorageService storage,
    IConfigurationService config,
    ILocalizationService localization,
    ProjectState? state = null,
    ReferencePitchOffer? referencePitchOffer = null)
{
    public async Task OpenAsync()
    {
        var audioFilePath = await PickAudioAsync(storage, config, localization);
        if (string.IsNullOrEmpty(audioFilePath)) return;

        var details = await dialogs.ShowAsync<INewProjectScreen, NewProjectDetails?>(screen => _ = screen.UseAudioAsync(audioFilePath));
        if (details == null) return;
        var before = state?.ActiveProject;
        await creator.CreateAsync(details);
        // The audio arrived with the project: the same A440 offer as File > Attach audio.
        var created = state != null && !string.IsNullOrEmpty(details.AudioFilePath) && !ReferenceEquals(before, state.ActiveProject);
        if (created && referencePitchOffer != null) await referencePitchOffer.OfferAsync();
    }

    /// <summary>The song's audio file, from the last audio folder; null when the picker is cancelled.</summary>
    internal static async Task<string?> PickAudioAsync(IFileStorageService storage, IConfigurationService config,
        ILocalizationService localization)
    {
        var path = await storage.OpenFilePickerAsync(localization["Picker_SelectAudioFile"],
            [new FilePickerFilter(localization["Picker_AudioFiles"], AudioFileTypes.PickerPatterns), FilePickerFilters.AllFiles],
            config.LoadAppConfig().LastAudioDir);
        if (!string.IsNullOrEmpty(path)) config.RememberDirectory(path, (c, d) => c.LastAudioDir = d);
        return path;
    }
}
