using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;
using DotCharter.Localization;
using DotCharter.UI;
using DotCharter.UI.Controls;
using DotCharter.UI.ViewModels.Shell;
using DotCharter.UI.Views.Shell;
using DotCharter.UI.Views.Shell.Popovers;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.Tests.Perf;

/// <summary>
///     The charting toolbar's Rocksmith mix switch, built against the app's own
///     shell view model: it lays out, lights with the switch, runs its clip clock only
///     while on, and the Mix popover then shows its reason and the game's two sliders
///     with the editor's level rows disabled.
/// </summary>
[Collection("HeadlessUI")]
public sealed class RocksmithMixToolbarUiPerfSmokeTests
{
    private static readonly Size Slot = new(1600, 80);
    private static readonly Size PopoverSlot = new(400, 900);

    [Fact]
    public Task TheSwitch_LaysOut_LightsWhenOn_AndTheMixerShowsItsReason() =>
        HeadlessSessionFixture.Dispatch(() =>
        {
            var shell = (App.Services ?? throw new InvalidOperationException("the headless app session did not boot"))
                .GetRequiredService<MainWindowViewModel>();
            var mix = shell.Transport.RocksmithMix;
            var wasOn = mix.IsOn;
            mix.IsOn = false;

            var view = new ToolbarView { DataContext = shell };
            var popover = new MixPopoverView { DataContext = shell };
            var window = new Window { Width = Slot.Width, Height = PopoverSlot.Height, Content = new StackPanel { Children = { view, popover } } };
            window.Show();
            try
            {
                Layout(window);
                var name = LocalizationService.Instance["Toolbar_RocksmithMix"];
                var toggle = view.GetVisualDescendants().OfType<ToggleButton>()
                    .Single(b => AutomationProperties.GetName(b) == name);
                Assert.True(toggle.Bounds is { Width: > 1, Height: > 1 }, $"the switch laid out as {toggle.Bounds}");
                Assert.False(toggle.IsChecked);
                Assert.False(view.IsMixClipClockRunning, "the clip clock runs while the switch is off");
                var songRow = popover.FindControl<MixLevelRow>("SongRow")!;
                Assert.True(songRow.IsEffectivelyEnabled);

                mix.IsOn = true;
                Layout(window);

                Assert.True(toggle.IsChecked, "the toolbar did not light when the switch went on");
                Assert.True(view.IsMixClipClockRunning, "the clip clock is not reading the limiter");
                Assert.False(songRow.IsEffectivelyEnabled, "the editor's song row is live while the game's mix plays");
                var reason = popover.FindControl<TextBlock>("RocksmithMixReason")!;
                Assert.Equal(LocalizationService.Instance["Mix_RocksmithMixOn"], reason.Text);
                Assert.True(reason.Bounds is { Width: > 1, Height: > 1 }, $"the reason laid out as {reason.Bounds}");
                var music = popover.FindControl<MixLevelRow>("RocksmithMusicRow")!;
                Assert.True(music.Bounds is { Width: > 1, Height: > 1 }, $"the Music row laid out as {music.Bounds}");
                Assert.True(music.IsEffectivelyEnabled);

                toggle.IsChecked = false;
                Layout(window);
                Assert.False(mix.IsOn, "the toolbar did not switch the mix off");
                Assert.False(view.IsMixClipClockRunning);
                Assert.True(songRow.IsEffectivelyEnabled);
            }
            finally
            {
                mix.IsOn = wasOn;
                window.Close();
            }
        }, CancellationToken.None);

    private static void Layout(Window window)
    {
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        window.Measure(new Size(Slot.Width, PopoverSlot.Height));
        window.Arrange(new Rect(0, 0, Slot.Width, PopoverSlot.Height));
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    }
}
