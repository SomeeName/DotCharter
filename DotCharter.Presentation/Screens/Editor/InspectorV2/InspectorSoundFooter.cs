using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DotCharter.Localization;

namespace DotCharter.Presentation.Screens.Editor.InspectorV2;

/// <summary>
///     What the footer bar offers for the sound on screen, as the design's bar does: nothing selected has no bar; several
///     sounds say "No changes" and apply in place; a note or a chord also shows the key hint, ? and Next, applies and
///     steps on, and a chord whose shape has other uses offers "All N uses" (Shift+Enter) beside Apply.
/// </summary>
public sealed partial class InspectorSoundFooter(ILocalizationService loc) : ObservableObject
{
    [ObservableProperty] private bool _isShown;
    [ObservableProperty] private bool _isStepping;
    [ObservableProperty] private string _applyText = loc["InspectorV2_ApplyNext"];
    [ObservableProperty] private string? _applyTip;
    [ObservableProperty] private bool _showsAllUses;
    [ObservableProperty] private string _allUsesText = loc.Format("InspectorV3_AllUses", "");
    [ObservableProperty] private string _allUsesTip = "";

    /// <summary>When edits are written at once: "All N uses" is a switch, and while it is on a chord's next edits land on
    ///     every use of its shape. It stays on from chord to chord while it is switched on.</summary>
    [ObservableProperty] private bool _allUsesOn;

    /// <summary>How many sounds use the chord's shape: the "All N uses" count, 0 when there is no such choice.</summary>
    public int Uses { get; private set; }

    public void Load(SoundSnapshot sound)
    {
        IsShown = sound.Kind != SoundKind.None;
        IsStepping = sound.Kind is SoundKind.Note or SoundKind.Chord;
        ApplyText = loc[IsStepping ? "InspectorV2_ApplyNext" : "InspectorV3_Apply"];
        ApplyTip = IsStepping ? loc["InspectorV2_ApplyNextTip"] : null;
        Uses = sound.Kind == SoundKind.Chord && sound.Uses > 1 ? sound.Uses : 0;
        ShowsAllUses = Uses > 0;
        var uses = Uses.ToString(CultureInfo.CurrentCulture);
        AllUsesText = loc.Format("InspectorV3_AllUses", uses);
        AllUsesTip = loc.Format("InspectorV3_AllUsesTip", uses);
    }

    [RelayCommand]
    private void ToggleAllUses() => AllUsesOn = !AllUsesOn;

    /// <summary>The idle bar's text: the key hint for a note or a chord, "No changes" for several sounds.</summary>
    public string Hint(SoundKind kind) => loc[kind switch
    {
        SoundKind.Chord => "InspectorV2_NoChanges_Chord",
        SoundKind.Note => "InspectorV3_NoChanges_Note",
        _ => "InspectorV3_NoChanges"
    }];

    /// <summary>The flash after an Apply: "Applied to all N uses", or how many changes were written.</summary>
    public string Applied(int changes, bool everyUse) => everyUse && Uses > 0
        ? loc.Format("InspectorV3_AppliedAllUses", Uses.ToString(CultureInfo.CurrentCulture))
        : loc.Plural("InspectorV2_Applied_One", "InspectorV2_Applied_Many", changes);
}
