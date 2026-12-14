using CommunityToolkit.Mvvm.Input;
using DotCharter.Services.Editing.Maintenance;

namespace DotCharter.UI.ViewModels.Shell;

/// <summary>
///     Generating fret hand positions: the whole arrangement, the selected notes and chords, and the one Tools ▸ Generate row that picks between them.
///     The command palette keeps a row per scope; the menu row runs whichever its text names (<see cref="EditingAvailability.GenerateFhpLabel" />).
/// </summary>
public sealed partial class FhpGenerationViewModel(IChartGenerationMaintenance maintenance, EditingAvailability availability, ProjectState state, ILocalizationService localization)
{
    [RelayCommand]
    private void GenerateFhp() => state.Show(maintenance.GenerateFhp(), localization);

    [RelayCommand]
    private void GenerateFhpForSelection() => state.Show(maintenance.GenerateFhpForSelection(), localization);

    /// <summary>The selection when it holds a note or chord, else the arrangement.</summary>
    [RelayCommand]
    private void GenerateFhpForScope() => availability.GenerateFhp(GenerateFhpForSelection, GenerateFhp);
}
