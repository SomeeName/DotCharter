// Play Mode's own centred Amp & FX overlay (a toolbar flyout would be clipped by the window edge here).

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace DotCharter.Presentation.Screens.PlayMode;

public sealed partial class AmpFxOverlay : ObservableObject, IPlayModeOverlay
{
    [ObservableProperty] private bool _isOpen;

    public bool TryClose()
    {
        if (!IsOpen) return false;
        IsOpen = false;
        return true;
    }

    [RelayCommand]
    private void Open() => IsOpen = true;

    [RelayCommand]
    private void Close() => IsOpen = false;
}
