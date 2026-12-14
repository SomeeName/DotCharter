using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace DotCharter.UI.ViewModels.Application;

// Partial: what the status rail shows while the audio device is stuck or lost,
// and its Retry and Restart buttons.
public sealed partial class StatusBarViewModel
{
    /// <summary>The watchdog gave up reconnecting the device: the rail shows a Retry button.</summary>
    [ObservableProperty] private bool _isAudioRetryVisible;

    /// <summary>The reopen did not bring the device back and its USB device is known: offer to restart it.</summary>
    [ObservableProperty] private bool _isDeviceRestartVisible;

    private PnpAudioDevice? _restartTarget;

    private void OnAudioDeviceRecoveryGaveUp(object? sender, EventArgs e)
    {
        _ui.Post(() =>
        {
            RefreshAudioStatus();
            _projectState.SetMessage(_localization["Audio_DeviceRecoveryGaveUp"], StatusSeverity.Error);
        });
        _ = OfferDeviceRestartAsync();
    }

    // Looks up the interface's USB device off the UI thread; offers the restart only when one device matches.
    private async Task OfferDeviceRestartAsync()
    {
        var target = await _audio.FindRestartableDeviceAsync().ConfigureAwait(false);
        _ui.Post(() =>
        {
            var offer = AudioDeviceRestartPlan.ShouldOffer(_audio.IsDeviceLost, _audio.IsDeviceRecoveryGaveUp, target);
            _restartTarget = offer ? target : null;
            IsDeviceRestartVisible = offer;
        });
    }

    /// <summary>
    ///     The software version of replugging: restarts the interface's USB device (one Windows
    ///     admin prompt, only on this click), then asks the watchdog to reopen it.
    /// </summary>
    [RelayCommand]
    private async Task RestartAudioDeviceAsync()
    {
        if (_restartTarget is not { } target) return;
        IsDeviceRestartVisible = false;
        _projectState.SetMessage(_localization["Audio_DeviceRestarting"], StatusSeverity.Warning);
        var restarted = await _audio.RestartDeviceAsync(target);
        if (restarted)
        {
            _restartTarget = null;
            _audio.RetryDeviceRecovery();
            return;
        }
        IsDeviceRestartVisible = true;
        _projectState.SetMessage(_localization["Audio_DeviceRestartFailed"], StatusSeverity.Error);
    }

    /// <summary>Tries the device again, the same way the watchdog does on its own.</summary>
    [RelayCommand]
    private void RetryAudioDevice()
    {
        IsAudioRetryVisible = false;
        _projectState.SetMessage(_localization["Audio_DeviceReconnecting"], StatusSeverity.Warning);
        _audio.RetryDeviceRecovery();
    }
}
