using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DotCharter.Presentation.Fakes.Dialogs;
using DotCharter.UI.Views.Dialogs;

namespace DotCharter.Tests.Perf;

/// <summary>
///     The cover tile and the square crop step (#1112) in New project and Song metadata, built over the
///     gallery's fakes, attached and laid out in the run's culture: the tile with a cover shows Remove,
///     without one the drop hint, and the crop step replaces the form with a square frame the wide
///     picture overflows, a live preview, the zoom and the soft-result note.
/// </summary>
[Collection("HeadlessUI")]
public sealed class CoverArtDialogsUiPerfSmokeTests
{
    [Fact]
    public Task NewProject_WithAndWithoutACover_AndMidCrop() =>
        HeadlessSessionFixture.Dispatch(() =>
        {
            var withCover = new NewProjectDialogView { DataContext = FakeNewProjectScreen.Full() };
            WithWindow(withCover, "newproject-cover", () =>
            {
                AssertMeasured(withCover, "NewProjectCover", "CoverTileButton", "CoverRemoveButton");
                Assert.False(Named(withCover, "NewProjectCoverCrop").IsEffectivelyVisible, "the crop step shows with no picture picked");
            });

            var noCover = new NewProjectDialogView { DataContext = FakeNewProjectScreen.Default() };
            WithWindow(noCover, "newproject-nocover", () =>
            {
                AssertMeasured(noCover, "CoverTileButton");
                Assert.False(Named(noCover, "CoverRemoveButton").IsEffectivelyVisible, "Remove shows without a cover");
                Assert.Contains(noCover.GetVisualDescendants().OfType<TextBlock>(),
                    t => t.IsEffectivelyVisible && t.Text == LocalizedLabel("Dialog_Cover_DropHint") && t.Bounds.Width > 1);
            });

            var cropping = new NewProjectDialogView { DataContext = FakeNewProjectScreen.CoverCrop() };
            WithWindow(cropping, "newproject-crop", () =>
            {
                AssertMeasured(cropping, "NewProjectCoverCrop", "CropFrame", "CropImage", "PreviewImage", "CropZoom", "SoftNote", "CropApply");
                Assert.DoesNotContain(cropping.GetVisualDescendants().OfType<CoverArtTile>(), t => t.IsEffectivelyVisible);
                // A 48 × 32 picture under a square frame: it overflows the frame sideways, not downwards.
                var frame = Named(cropping, "CropFrame").Bounds;
                var image = Named(cropping, "CropImage").Bounds;
                Assert.True(image.Width > frame.Width, $"the wide picture {image} fits inside the frame {frame}");
                Assert.True(Math.Abs(frame.Width - frame.Height) < 0.5, $"the crop frame {frame} is not square");
                AssertOneCancelAndTheCropFooter(cropping);
            });
        }, CancellationToken.None);

    [Fact]
    public Task SongMetadata_ShowsTheCoverTile() =>
        HeadlessSessionFixture.Dispatch(() =>
        {
            var view = new SongMetadataDialogView { DataContext = FakeSongMetadataScreen.Full() };
            WithWindow(view, "songmetadata-cover", () =>
            {
                AssertMeasured(view, "SongMetadataCover", "CoverTileButton", "CoverRemoveButton");
                Assert.False(Named(view, "SongMetadataCoverCrop").IsEffectivelyVisible, "the crop step shows with no picture picked");
            });

            var cropping = new SongMetadataDialogView { DataContext = FakeSongMetadataScreen.CoverCrop() };
            WithWindow(cropping, "songmetadata-crop", () => AssertOneCancelAndTheCropFooter(cropping));
        }, CancellationToken.None);

    /// <summary>
    ///     During the crop step the dialog's footer stays (every hosted dialog keeps one,
    ///     <c>DialogWindowFitUiPerfSmokeTests</c>) and offers the step's own Cancel and Use this
    ///     crop; the dialog's Cancel and Change audio step aside, so one Cancel shows.
    /// </summary>
    private static void AssertOneCancelAndTheCropFooter(Control view)
    {
        var footer = view.GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("DialogFooter"));
        Assert.True(footer.IsEffectivelyVisible && footer.Bounds is { Width: > 1, Height: > 1 }, $"the footer laid out {footer.Bounds} during the crop step");
        foreach (var name in new[] { "CropCancel", "CropApply" })
        {
            var button = footer.GetVisualDescendants().OfType<Button>().SingleOrDefault(b => b.Name == name);
            Assert.True(button is { IsEffectivelyVisible: true, Bounds: { Width: > 1, Height: > 1 } }, $"{name} is not shown in the footer during the crop step");
        }

        var cancel = LocalizedLabel("Action_Cancel");
        var visibleCancels = view.GetVisualDescendants().OfType<Button>().Count(b => b.IsEffectivelyVisible && Equals(b.Content, cancel));
        Assert.True(visibleCancels == 1, $"{visibleCancels} Cancel buttons show during the crop step");
        Assert.DoesNotContain(view.GetVisualDescendants().OfType<Button>(), b => b.IsEffectivelyVisible && b.Name == "ChangeAudio");
    }

    private static void WithWindow(Control view, string capture, Action check)
    {
        var window = NarrowWidthLayout.NewWindow(760, 1000, view);
        window.Foreground = Avalonia.Media.Brushes.Gainsboro;
        window.Show();
        try
        {
            for (var pass = 0; pass < 3; pass++)
            {
                Dispatcher.UIThread.RunJobs(DispatcherPriority.Background);
                window.UpdateLayout();
            }

            NarrowWidthLayout.Capture(window, capture);
            check();
        }
        finally
        {
            window.Close();
        }
    }

    private static void AssertMeasured(Control view, params string[] names)
    {
        foreach (var name in names)
        {
            var control = Named(view, name);
            Assert.True(control.IsEffectivelyVisible && control.Bounds is { Width: > 1, Height: > 1 }, $"{name} laid out {control.Bounds}");
        }
    }

    private static Control Named(Control view, string name) =>
        view.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c.Name == name)
        ?? throw new InvalidOperationException($"{name} is not in the view");

    private static string LocalizedLabel(string key) => DotCharter.Localization.LocalizationService.Instance[key];
}
