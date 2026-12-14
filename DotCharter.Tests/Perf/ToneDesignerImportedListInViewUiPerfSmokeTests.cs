using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using DotCharter.Presentation.Contracts.Dialogs;
using DotCharter.Presentation.Dialogs;
using DotCharter.Presentation.Screens.Dialogs;
using DotCharter.Services.Parsing.Rscp;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.Tests.Perf;

/// <summary>
///     #1225: an import in the Tone designer that lists several tones scrolls the dialog so the imported
///     list is in view; at the normal size it sits below the fold of the right-hand column.
/// </summary>
[Collection("HeadlessUI")]
public sealed class ToneDesignerImportedListInViewUiPerfSmokeTests
{
    [Fact]
    public async Task AnImportThatListsTones_ScrollsTheImportedCardIntoView()
    {
        var dir = Path.Combine(Path.GetTempPath(), "dc-1225-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "tones.dcproj");
            new RscpChartSerializer().Save(path, SurfaceShowRewarmUiPerfSmokeTests.ToneProject(0, 4));
            await HeadlessSessionFixture.Dispatch(() => Run(path), CancellationToken.None);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    private static void Run(string path)
    {
        var project = SurfaceShowRewarmUiPerfSmokeTests.ToneProject(1, 0);
        var storage = new DotCharter.Tests.Infrastructure.FakeFileStorageService { NextOpenFile = path };
        var services = new ServiceCollection();
        services.AddSingleton<DialogsSlot>();
        services.AddScoped<IToneDesignerScreen>(_ => SurfaceShowRewarmUiPerfSmokeTests.ToneDesigner(project, storage));
        using var provider = services.BuildServiceProvider();
        SurfaceShowRewarmUiPerfSmokeTests.WithDialogHost(provider, (host, window) =>
        {
            _ = host.ShowAsync<IToneDesignerScreen, bool>();
            HeadlessSettle.Settle(window);
            var view = host.OpenViews[^1];
            var vm = Assert.IsType<ToneDesignerViewModel>(view.DataContext);
            vm.ImportCommand.Execute(null);
            for (var i = 0; i < 200 && !vm.HasImportedTones; i++)
            {
                Thread.Sleep(25);
                HeadlessSettle.Settle(window);
            }

            Assert.True(vm.HasImportedTones, "the import listed no tones: " + vm.ImportStatus);
            HeadlessSettle.Settle(window);
            HeadlessSettle.Settle(window);

            var card = view.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "ImportedTonesCard");
            var scroller = card.GetVisualAncestors().OfType<ScrollViewer>().First();
            var top = card.TranslatePoint(new Point(0, 0), scroller)!.Value;
            var bottom = card.TranslatePoint(new Point(0, card.Bounds.Height), scroller)!.Value;
            Assert.True(top.Y >= -1 && bottom.Y <= scroller.Bounds.Height + 1,
                $"the imported card spans {top.Y}..{bottom.Y} in a viewer {scroller.Bounds.Height} high");
            Assert.True(top.X >= -1 && top.X < scroller.Bounds.Width, $"the imported card starts at x {top.X} in a viewer {scroller.Bounds.Width} wide");
            host.CloseTop();
            HeadlessSettle.Settle(window);
        });
    }
}
