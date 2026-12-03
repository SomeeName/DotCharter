using CommunityToolkit.Mvvm.Input;
using DotCharter.Services.Session.CoverArt;
using DotCharter.Tests.Services.Session;
using SkiaSharp;

namespace DotCharter.Tests.UI.ViewModels.Dialogs;

/// <summary>The cover tile: pick or drop, crop, and the 512 × 512 result reaching Chart.CoverArtPath.</summary>
public sealed partial class NewProjectViewModelTests
{
    [Fact]
    public async Task PickedCover_IsCropped_AndReachesTheChart()
    {
        var h = new Harness();
        await PickAudioAsync(h);
        h.Covers.NextPick = CoverCropTests.WriteHalves(1600, 900, _tempDir);

        await ((IAsyncRelayCommand)h.Vm.Cover.PickCommand).ExecuteAsync(null);
        Assert.True(h.Vm.Cover.IsCropping);
        // The whole short side fills the frame; the wide picture overflows it sideways.
        Assert.Equal(h.Vm.Cover.Crop.FrameSize, h.Vm.Cover.Crop.ImageHeight, 3);
        Assert.Equal(h.Vm.Cover.Crop.FrameSize * 1600 / 900, h.Vm.Cover.Crop.ImageWidth, 3);
        h.Vm.Cover.Crop.Zoom = 2;
        h.Vm.Cover.Crop.PanBy(10_000, 0);
        await ((IAsyncRelayCommand)h.Vm.Cover.Crop.ApplyCommand).ExecuteAsync(null);

        Assert.False(h.Vm.Cover.IsCropping);
        Assert.NotNull(h.Vm.CoverArtPng);
        h.Vm.Artist = "Some Artist";
        h.Vm.Title = "Some Song";
        h.Storage.NextFolder = _tempDir;
        await h.CreateAsync();

        var chart = h.State.ActiveProject!.Chart;
        Assert.Equal("cover.png", chart.CoverArtPath);
        using var written = SKBitmap.Decode(Path.Combine(Path.GetDirectoryName(h.State.CurrentProjectPath)!, chart.CoverArtPath));
        Assert.Equal((CoverCrop.OutputSize, CoverCrop.OutputSize), (written.Width, written.Height));
        Assert.True(written.GetPixel(10, 256).Red > 200, "dragged to the left edge: the red half");
    }

    [Fact]
    public async Task DroppedNonImage_IsIgnored_AndCancelledCrop_KeepsTheCover()
    {
        var h = new Harness();
        await PickAudioAsync(h);
        var text = Path.Combine(_tempDir, "readme.txt");
        File.WriteAllText(text, "hello");

        Assert.False(h.Vm.Cover.CanTake(text));
        await h.Vm.Cover.TakeFileAsync(text);
        Assert.False(h.Vm.Cover.IsCropping);

        await h.Vm.Cover.TakeFileAsync(CoverCropTests.WriteHalves(64, 300, _tempDir));
        Assert.True(h.Vm.Cover.IsCropping);
        Assert.True(h.Vm.Cover.Crop.IsUpscaled);
        h.Vm.Cover.Crop.CancelCommand.Execute(null);

        Assert.False(h.Vm.Cover.IsCropping);
        Assert.False(h.Vm.HasCoverArt);
    }

    [Fact]
    public async Task RemovedCover_CreatesAProjectWithoutOne()
    {
        var h = new Harness(_ => new DotCharter.Services.Import.Audio.AudioMetadataResult(
            "Tag Artist", "Tag Title", "", "", "", "", File.ReadAllBytes(CoverCropTests.WriteHalves(32, 32, _tempDir))));
        await PickAudioAsync(h);
        Assert.True(h.Vm.HasCoverArt);

        h.Vm.Cover.RemoveCommand.Execute(null);
        h.Storage.NextFolder = _tempDir;
        await h.CreateAsync();

        Assert.Equal("", h.State.ActiveProject!.Chart.CoverArtPath);
    }
}
