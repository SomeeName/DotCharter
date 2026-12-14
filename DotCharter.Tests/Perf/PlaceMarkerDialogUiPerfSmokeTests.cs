using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using DotCharter.Presentation.Contracts.Dialogs;
using DotCharter.Presentation.Screens.Dialogs;
using DotCharter.Tests.Presentation.Dialogs;
using DotCharter.UI.Views.Dialogs;

namespace DotCharter.Tests.Perf;

/// <summary>
///     The Place section / Place phrase dialog built for real over the chart editor: it measures, every input
///     has an accessible name, typing filters the section list, Up/Down in the name box walk it, the default button
///     places the marker at the playhead, and the phrase variant hides the list. The catalog's sweeps cover the fakes;
///     this one drives the real view model. The open time is logged, never asserted.
/// </summary>
[Collection("HeadlessUI")]
public sealed class PlaceMarkerDialogUiPerfSmokeTests
{
    private static (Window Window, PlaceMarkerDialogView View, PlaceMarkerViewModel Vm, InlineEditRig Rig) Build(PlaceMarkerKind kind, double playheadMs)
    {
        var rig = new InlineEditRig();
        var vm = new PlaceMarkerViewModel(rig.Chart.Services, rig.Events);
        vm.Configure(new PlaceMarkerRequest(kind, playheadMs));
        var view = new PlaceMarkerDialogView { DataContext = vm };
        var window = new Window { Width = 1280, Height = 720, Content = view };
        return (window, view, vm, rig);
    }

    private static void AssertMeasured(Control control) =>
        Assert.True(control.Bounds.Width > 1 && control.Bounds.Height > 1,
            $"{control.Name ?? control.GetType().Name} laid out as {control.Bounds} - it rendered nothing.");

    [Fact]
    public Task PlaceSection_FiltersAsYouType_WalksTheListWithArrows_AndPlacesAtThePlayhead() =>
        HeadlessSessionFixture.Dispatch(() =>
        {
            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            var (window, view, vm, rig) = Build(PlaceMarkerKind.Section, 4000);
            window.Show();
            try
            {
                window.UpdateLayout();
                Console.WriteLine($"place section dialog first open: {System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds:F1} ms");
                var box = view.FindControl<TextBox>("NameBox")!;
                var list = view.FindControl<ListBox>("ChoiceList")!;
                var place = view.FindControl<Button>("PlaceButton")!;
                foreach (var control in new Control[] { box, list, place }) AssertMeasured(control);
                foreach (var control in new Control[] { box, list })
                    Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(control)), $"{control.Name} has no accessible name");
                Assert.True(place.IsDefault);
                Assert.True(list.ItemCount > 20, "the Rocksmith section names are not offered");

                box.Text = "v";
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Assert.True(list.ItemCount < 20, $"typing did not filter the list ({list.ItemCount} rows)");
                var first = vm.SelectedChoice;
                box.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Down });
                Assert.NotSame(first, vm.SelectedChoice);
                box.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Up });
                Assert.Same(first, vm.SelectedChoice);

                place.Command!.Execute(null);
                Assert.Equal(((SectionSuggestion)first!).Key, Assert.Single(rig.Lead.EventPoints, p => p.Position == new FractionalPosition(8)).Section);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);

    [Fact]
    public Task PlacePhrase_ShowsOnlyTheNameField_PrefilledWithTheNextName() =>
        HeadlessSessionFixture.Dispatch(() =>
        {
            var (window, view, vm, rig) = Build(PlaceMarkerKind.Phrase, 0);
            window.Show();
            try
            {
                window.UpdateLayout();
                var box = view.FindControl<TextBox>("NameBox")!;
                AssertMeasured(box);
                Assert.Equal("p1", box.Text);
                Assert.False(view.FindControl<ListBox>("ChoiceList")!.IsVisible);

                box.Text = "";
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var problem = view.FindControl<TextBlock>("ProblemText")!;
                Assert.True(problem.IsVisible);
                AssertMeasured(problem);
                Assert.False(view.FindControl<Button>("PlaceButton")!.IsEffectivelyEnabled);

                box.Text = "riff";
                vm.PlaceCommand.Execute(null);
                Assert.Equal("riff", Assert.Single(rig.Lead.EventPoints).Phrase);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
}
