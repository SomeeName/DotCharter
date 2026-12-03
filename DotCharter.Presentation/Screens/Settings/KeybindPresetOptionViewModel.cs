using CommunityToolkit.Mvvm.ComponentModel;
using DotCharter.Localization;
using DotCharter.Presentation.Contracts.Settings;
using DotCharter.Services.Infrastructure.Configuration;

namespace DotCharter.Presentation.Screens.Settings;

/// <summary>One preset in the Keybinds picker; checked while it is the table's preset.</summary>
public sealed class KeybindPresetOptionViewModel(
    KeybindPreset preset,
    ILocalizationService localization,
    Func<KeybindPreset> current,
    Action<KeybindPreset> apply) : ObservableObject, IKeybindPresetOption
{
    public KeybindPreset Preset => preset;

    public string Label => localization[LabelKey(preset)];

    public bool IsSelected
    {
        get => current() == preset;
        set
        {
            if (value && current() != preset) apply(preset);
        }
    }

    public static string LabelKey(KeybindPreset preset) => "Keybind_Preset_" + preset;

    public void Announce() => OnPropertyChanged(nameof(IsSelected));

    public void AnnounceText() => OnPropertyChanged(nameof(Label));
}
