using Avalonia.Controls;
using DotCharter.UI;
using DotCharter.UI.ViewModels.Application;
using DotCharter.UI.Views.Shell;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.Tests.Perf;

/// <summary>
///     The status rail's Retry and "Restart audio device" buttons (the watchdog gave up
///     reconnecting a stuck audio device) buttons both construct, attach and lay
///     out with a real size when the view model shows them.
/// </summary>
[Collection("HeadlessUI")]
public sealed class StatusRailAudioRecoveryUiPerfSmokeTests
{
    [Fact]
    public async Task TheRetryAndRestartButtons_LayOutWithASize() =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var services = App.Services ?? throw new InvalidOperationException("the headless app session did not boot.");
            var vm = services.GetRequiredService<StatusBarViewModel>();
            Window? window = null;
            try
            {
                vm.IsAudioRetryVisible = true;
                vm.IsDeviceRestartVisible = true;

                var view = new StatusBar { DataContext = vm };
                window = NarrowWidthLayout.NewWindow(1920, 120, view);
                window.Show();
                HeadlessSettle.Settle(window);

                var retry = NarrowWidthLayout.Named<Button>(view, "StatusAudioRetry");
                var restart = NarrowWidthLayout.Named<Button>(view, "StatusAudioRestartDevice");
                Assert.True(retry.IsEffectivelyVisible && retry.Bounds.Width > 1 && retry.Bounds.Height > 1,
                    $"the Retry button laid out as {retry.Bounds}");
                Assert.True(restart.IsEffectivelyVisible && restart.Bounds.Width > 1 && restart.Bounds.Height > 1,
                    $"the 'Restart audio device' button laid out as {restart.Bounds}");
                Assert.Same(vm.RestartAudioDeviceCommand, restart.Command);
                Assert.Same(vm.RetryAudioDeviceCommand, retry.Command);

                // Hidden again, they take no room.
                vm.IsAudioRetryVisible = false;
                vm.IsDeviceRestartVisible = false;
                HeadlessSettle.Settle(window);
                Assert.False(retry.IsEffectivelyVisible);
            }
            finally
            {
                vm.IsAudioRetryVisible = false;
                vm.IsDeviceRestartVisible = false;
                window?.Close();
            }
        }, CancellationToken.None);
}
