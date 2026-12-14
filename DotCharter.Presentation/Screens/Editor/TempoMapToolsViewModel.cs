using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DotCharter.Localization;
using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Maintenance;
using DotCharter.Services.State;

namespace DotCharter.Presentation.Screens.Editor;

/// <summary>
///     The Tempo map menu's beat verbs that need no dialog: insert and remove a beat at the playhead, anchor every
///     measure, remove all anchors, and the Lock beat map toggle with its checkmark.
/// </summary>
public sealed partial class TempoMapToolsViewModel : ObservableObject
{
    private readonly ITempoMapMaintenance _tempo;
    private readonly ProjectState _state;
    private readonly ILocalizationService _localization;

    public TempoMapToolsViewModel(ITempoMapMaintenance tempo, ProjectState state, ILocalizationService localization)
    {
        (_tempo, _state, _localization) = (tempo, state, localization);
        _state.PropertyChanged += OnStateChanged;
    }

    /// <summary>The Lock beat map checkmark: the open project's persisted flag.</summary>
    public bool IsBeatMapLocked => _state.ActiveProject?.IsBeatMapLocked == true;

    /// <summary>Re-reads the checkmark after something changed the flag behind the menu's back, such as an undo.</summary>
    public void RefreshBeatMapLock() => OnPropertyChanged(nameof(IsBeatMapLocked));

    [RelayCommand]
    private void InsertBeatAtPlayhead() => Show(_tempo.InsertBeatAtPlayhead());

    [RelayCommand]
    private void RemoveBeatAtPlayhead() => Show(_tempo.RemoveBeatAtPlayhead());

    [RelayCommand]
    private void AnchorEveryMeasure() => Show(_tempo.AnchorEveryMeasure());

    [RelayCommand]
    private void RemoveAllAnchors() => Show(_tempo.RemoveAllAnchors());

    /// <summary>The flag is persisted, so the flip marks the project dirty (the tempo map service owns that).</summary>
    [RelayCommand]
    private void ToggleBeatMapLock()
    {
        Show(_tempo.ToggleBeatMapLock());
        RefreshBeatMapLock();
    }

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ProjectState.ActiveProject) or nameof(ProjectState.ActiveArrangement))
            RefreshBeatMapLock();
    }

    private void Show(CommandResult result) => _state.Show(result, _localization);
}
