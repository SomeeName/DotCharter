using DotCharter.Localization;
using DotCharter.Services.Infrastructure.Configuration;
using DotCharter.Tone.Infrastructure.Storage;

namespace DotCharter.Presentation.Screens.Dialogs;

/// <summary>Picks a Guitar Pro file, starting in the folder of the last one, and remembers the folder of the new pick.</summary>
public sealed class GpFilePicker(IFileStorageService storage, IConfigurationService config, ILocalizationService localization)
{
    /// <summary>The picked path, or null when the picker was canceled.</summary>
    public async Task<string?> PickAsync()
    {
        var file = await storage.OpenFilePickerAsync(localization["Picker_SelectGpFile"],
            [FilePickerFilters.GuitarPro, FilePickerFilters.AllFiles], config.LoadAppConfig().LastGpDir);
        if (string.IsNullOrEmpty(file)) return null;
        config.RememberDirectory(file, (c, d) => c.LastGpDir = d);
        return file;
    }
}
