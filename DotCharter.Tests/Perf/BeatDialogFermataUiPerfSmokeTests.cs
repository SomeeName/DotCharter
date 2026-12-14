using Avalonia.Automation;
using Avalonia.Controls;
using DotCharter.Presentation.Contracts.Dialogs;
using DotCharter.Presentation.Screens.Dialogs;
using DotCharter.Tests.Presentation.Dialogs;
using DotCharter.UI.Views.Dialogs;

namespace DotCharter.Tests.Perf;

/// <summary>
///     The Beat dialog's fermata rows built for real over the chart editor: each input measures and has an accessible
///     name, the hold rows follow the fermata box, and Save holds the beat. The open time is logged, never asserted.
/// </summary>
[Collection("HeadlessUI")]
public sealed class BeatDialogFermataUiPerfSmokeTests
{
    private static readonly string[] Inputs = ["FermataInput", "FermataAmountInput", "FermataInMsInput", "FermataKeepLaterInput"];

    [Fact]
    public Task The_fermata_rows_measure_are_named_and_hold_the_beat() =>
        HeadlessSessionFixture.Dispatch(() =>
        {
            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            var h = new ChartEditHarness();
            var vm = new BeatViewModel(h.Services, h.Tempo);
            vm.Configure(new BeatRequest(h.Project.Beats[4], 4));
            var view = new BeatDialogView { DataContext = vm };
            var window = new Window { Width = 1280, Height = 720, Content = view };
            window.Show();
            try
            {
                window.UpdateLayout();
                Console.WriteLine($"beat dialog first open: {System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds:F1} ms");
                foreach (var name in Inputs)
                {
                    var input = view.FindControl<Control>(name)!;
                    Assert.True(input.Bounds is { Width: > 1, Height: > 1 }, $"{name} laid out as {input.Bounds}");
                    Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(input)), $"{name} has no accessible name");
                }

                var amount = view.FindControl<NumericUpDown>("FermataAmountInput")!;
                Assert.False(amount.IsEffectivelyEnabled);
                view.FindControl<CheckBox>("FermataInput")!.IsChecked = true;
                window.UpdateLayout();
                Assert.True(amount.IsEffectivelyEnabled);

                vm.SaveCommand.Execute(null);
                Assert.True(h.Project.Beats[4].HasFermata);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);

    [Fact]
    public Task The_tempo_point_rows_measure_are_named_and_name_the_holding_anchor() =>
        HeadlessSessionFixture.Dispatch(() =>
        {
            var h = new ChartEditHarness();
            h.Project.Beats[12].IsAnchor = true;
            var vm = new BeatViewModel(h.Services, h.Tempo);
            vm.Configure(new BeatRequest(h.Project.Beats[0], 0));
            var view = new BeatDialogView { DataContext = vm };
            var window = new Window { Width = 1280, Height = 720, Content = view };
            window.Show();
            try
            {
                window.UpdateLayout();
                Assert.True(view.FindControl<Control>("TransitionRow")!.Bounds is { Width: > 1, Height: > 1 });
                var keep = view.FindControl<CheckBox>("KeepLaterBeatsInput")!;
                Assert.True(keep.Bounds is { Width: > 1, Height: > 1 });
                Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(keep)));
                Assert.False(keep.IsChecked);
                var held = view.FindControl<TextBlock>("HeldByAnchorText")!;
                Assert.True(held.IsEffectivelyVisible && held.Bounds is { Width: > 1, Height: > 1 }, $"held-by note laid out as {held.Bounds}");
                Assert.False(view.FindControl<Button>("DeletePointButton")!.IsVisible);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
}
