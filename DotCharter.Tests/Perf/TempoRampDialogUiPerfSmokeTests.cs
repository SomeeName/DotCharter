using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Threading;
using DotCharter.Presentation.Contracts.Dialogs;
using DotCharter.Presentation.Screens.Dialogs;
using DotCharter.Tests.Presentation.Dialogs;
using DotCharter.UI.Views.Dialogs;

namespace DotCharter.Tests.Perf;

/// <summary>
///     #1476: the Tempo ramp dialog built for real over the chart editor: every input measures and has an accessible
///     name, the summary follows the target tempo, Apply is the default button and writes the ramp. The open time is
///     logged, never asserted.
/// </summary>
[Collection("HeadlessUI")]
public sealed class TempoRampDialogUiPerfSmokeTests
{
    private static readonly string[] Inputs = ["StartMeasureInput", "StartBeatInput", "EndMeasureInput", "EndBeatInput", "StartBpmInput", "TargetBpmInput"];

    [Fact]
    public Task The_dialog_measures_names_its_inputs_and_applies_the_ramp() =>
        HeadlessSessionFixture.Dispatch(() =>
        {
            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            var h = new ChartEditHarness();
            var vm = new TempoRampViewModel(h.Services, h.Tempo);
            vm.Configure(new TempoRampRequest(2, 1, 4, 1));
            var view = new TempoRampDialogView { DataContext = vm };
            var window = new Window { Width = 1280, Height = 720, Content = view };
            window.Show();
            try
            {
                window.UpdateLayout();
                Console.WriteLine($"tempo ramp dialog first open: {System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds:F1} ms");
                foreach (var name in Inputs)
                {
                    var input = view.FindControl<NumericUpDown>(name)!;
                    Assert.True(input.Bounds is { Width: > 1, Height: > 1 }, $"{name} laid out as {input.Bounds}");
                    Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(input)), $"{name} has no accessible name");
                }

                var summary = view.FindControl<TextBlock>("SummaryNote")!;
                var start = view.FindControl<NumericUpDown>("StartBpmInput")!;
                Assert.True(summary.Bounds is { Width: > 1, Height: > 1 });
                Assert.Equal(120m, start.Value);

                vm.TargetBpm = 140;
                Dispatcher.UIThread.RunJobs();
                Assert.StartsWith("accel.", summary.Text, StringComparison.Ordinal);

                var apply = view.FindControl<Button>("ApplyButton")!;
                Assert.True(apply.IsDefault);
                apply.Command!.Execute(null);
                Assert.Equal(140, h.Project.Beats[12].Bpm, 9);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
}
