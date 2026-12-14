using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using DotCharter.Mcp;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Tests.Rendering.Headless;
using DotCharter.UI;
using DotCharter.UI.ViewModels.Editor.Inspector;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;

namespace DotCharter.Tests.Perf;

/// <summary>
///     The proposal card's "Show pictures" in the real Issues tab. Closed, the strip is one button and nothing is drawn; opened
///     it draws the touched measure before and after, and the two pictures measure non-zero. With the GPU on
///     (<c>DOTCHARTER_GPU_TESTS=1</c>) the pictures are real: they differ inside the measure the proposal changes and are identical in
///     a measure it leaves alone. Captures go to <c>%TEMP%\dc-1590\</c> when <c>DOTCHARTER_UI_SWEEP_DUMP=1</c>.
/// </summary>
[Collection("HeadlessUI")]
public sealed class ProposalPicturesCardUiPerfSmokeTests
{
    private static readonly int[] PowerCBarre = [-1, 1, 3, 3, -1, -1];

    [Theory]
    [InlineData(480)]
    [InlineData(1100)]
    public async Task The_pictures_button_is_on_a_held_card_and_opening_it_lays_out_a_before_and_after_pair(int width) =>
        await HeadlessSessionFixture.Dispatch(() =>
            ChartProposalsBlockUiPerfSmokeTests.WithProposals(width, 900, (window, vm, f, host, issues) =>
            {
                var verdict = host.Propose(f.Project, f.Request(ChartProposalKind.Fingering) with { Chords = [f.Chord(8, PowerCBarre)] });
                var proposal = ChartProposalsBlockUiPerfSmokeTests.Held(verdict);
                HeadlessSettle.Settle(window);
                var row = vm.Proposals.Rows.Single(r => r.Proposal.Id == proposal.Id);
                Assert.NotNull(row.Pictures);
                var button = ChartProposalsBlockUiPerfSmokeTests.Inside<Button>(issues, "ProposalShowPictures");
                ChartProposalsBlockUiPerfSmokeTests.AssertLaidOut(button, "Show pictures");
                Assert.DoesNotContain(issues.GetVisualDescendants().OfType<Image>(), i => i.Name == "ProposalPictureBefore");
                // The "Accept N of M" button belongs to an open step chooser; closed, it is not an empty button under Apply.
                Assert.DoesNotContain(issues.GetVisualDescendants().OfType<Button>(), b => b.Name == "ProposalApplySelected" && b.IsVisible);

                vm.Proposals.TogglePicturesCommand.Execute(row);
                for (var i = 0; i < 400 && (row.Pictures!.IsBusy || !row.Pictures.IsOpen || row.Pictures.Items.Count == 0 && !row.Pictures.HasNote); i++)
                {
                    HeadlessSettle.Settle(window);
                    Thread.Sleep(25);
                }

                HeadlessSettle.Settle(window);
                // Without an offscreen device the card says so instead of leaving an empty strip.
                if (row.Pictures!.Items.Count == 0)
                {
                    Assert.True(row.Pictures.HasNote, "no pictures and no note");
                    return;
                }

                var item = Assert.Single(row.Pictures!.Items);
                var before = ChartProposalsBlockUiPerfSmokeTests.Inside<Image>(issues, "ProposalPictureBefore");
                var after = ChartProposalsBlockUiPerfSmokeTests.Inside<Image>(issues, "ProposalPictureAfter");
                // The headless platform decodes a picture as a 1 x 1 stand-in unless the session draws for real, so the picture
                // sizes are checked only then (DOTCHARTER_UI_SWEEP_DUMP=1); the strip itself is laid out either way.
                var pair = ChartProposalsBlockUiPerfSmokeTests.Inside<Button>(issues, "ProposalPicturePair");
                ChartProposalsBlockUiPerfSmokeTests.AssertLaidOut(pair, "the picture pair");
                Assert.True(pair.Bounds.Right <= issues.Bounds.Width, "the pair sits inside the tab");
                if (!UiSweepRunner.CaptureEnabled) return;
                ChartProposalsBlockUiPerfSmokeTests.AssertLaidOut(before, "the before picture");
                ChartProposalsBlockUiPerfSmokeTests.AssertLaidOut(after, "the after picture");
                Assert.True(before.Bounds.Height <= ProposalPictureItem.SmallHeight + 0.5, $"small picture is {before.Bounds.Height} high");
                Assert.True(before.Bounds.Right <= issues.Bounds.Width, "the picture sits inside the tab");
                // Wide cards put the pair side by side, narrow ones stack it.
                var beside = after.Bounds.X + ((Control)after.Parent!).Bounds.X > before.Bounds.X + ((Control)before.Parent!).Bounds.X + 1;
                Assert.Equal(issues.Bounds.Width >= 700, beside);
                Assert.True(before.Bounds.Width > issues.Bounds.Width * (beside ? 0.3 : 0.6) || before.Bounds.Height >= ProposalPictureItem.SmallHeight - 0.5,
                    $"the picture is only {before.Bounds.Width} wide in a {issues.Bounds.Width} card");
                Capture(window, $"card-small-{width}");
                item.ToggleCommand.Execute(null);
                HeadlessSettle.Settle(window);
                Assert.True(before.Bounds.Height >= Math.Min(ProposalPictureItem.SmallHeight, before.Bounds.Width) - 0.5, $"enlarged picture is {before.Bounds.Height} high");
                Capture(window, $"card-enlarged-{width}");
                Capture(item.Before, "before");
                Capture(item.After, "after");
            }), CancellationToken.None);

    [Fact]
    public async Task The_before_and_after_pictures_differ_only_where_the_proposal_changes_something()
    {
        Assert.SkipWhen(!GoldenFrame.GpuTestsEnabled, "GPU headless test - set DOTCHARTER_GPU_TESTS=1 to run.");
        await HeadlessSessionFixture.Dispatch(() =>
            ChartProposalsBlockUiPerfSmokeTests.WithProposals(420, 900, (_, _, f, host, _) =>
            {
                var proposal = ChartProposalsBlockUiPerfSmokeTests.Held(host.Propose(f.Project,
                    f.Request(ChartProposalKind.Fingering) with { Chords = [f.Chord(8, PowerCBarre)] }));
                var pictures = App.Services!.GetRequiredService<ProposalPictures>();
                var images = App.Services!.GetRequiredService<IMcpChartImages>();

                var set = pictures.Of(f.Project, proposal.Id);

                var picture = Assert.Single(set!.Pictures);
                Assert.Equal((3, 3), (picture.Region.FirstMeasure, picture.Region.LastMeasure));
                Assert.Equal((picture.Before.Width, picture.Before.Height), (picture.After.Width, picture.After.Height));
                Assert.NotEqual(Pixels(picture.Before.Bytes), Pixels(picture.After.Bytes));
                // The measure the proposal leaves alone reads the same from both copies.
                var pair = host.BuildAfter(f.Project, proposal.Id)!;
                var untouchedBefore = images.Timeline(pair.Before.Arrangements[0], pair.Before.Arrangements[0].Levels[0], 0, 2000, 480, ProposalPictures.Height, pair.Before);
                var untouchedAfter = images.Timeline(pair.After.Arrangements[0], pair.After.Arrangements[0].Levels[0], 0, 2000, 480, ProposalPictures.Height, pair.After);
                Assert.Equal(Pixels(untouchedBefore.Bytes), Pixels(untouchedAfter.Bytes));
                // Asked again, the same set comes back without a second drawing.
                var drawn = pictures.Drawn;
                Assert.Same(set, pictures.Of(f.Project, proposal.Id));
                Assert.Equal(drawn, pictures.Drawn);
                Dump("before-direct", picture.Before.Bytes);
                Dump("after-direct", picture.After.Bytes);
            }), CancellationToken.None);
    }

    private static byte[] Pixels(byte[] png)
    {
        using var bitmap = SKBitmap.Decode(png);
        return bitmap.Bytes;
    }

    private static string Folder => Path.Combine(Path.GetTempPath(), "dc-1590");

    private static void Dump(string name, byte[] png)
    {
        if (!UiSweepRunner.CaptureEnabled) return;
        Directory.CreateDirectory(Folder);
        File.WriteAllBytes(Path.Combine(Folder, name + ".png"), png);
    }

    private static void Capture(Bitmap bitmap, string name)
    {
        if (!UiSweepRunner.CaptureEnabled) return;
        Directory.CreateDirectory(Folder);
        bitmap.Save(Path.Combine(Folder, name + ".png"), new PngBitmapEncoderOptions());
    }

    private static void Capture(Window window, string name)
    {
        if (!UiSweepRunner.CaptureEnabled) return;
        Directory.CreateDirectory(Folder);
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        frame.Save(Path.Combine(Folder, name + ".png"), new PngBitmapEncoderOptions());
    }
}
