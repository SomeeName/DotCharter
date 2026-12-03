using CommunityToolkit.Mvvm.Input;
using DotCharter.Presentation.Screens.Dialogs;
using DotCharter.Services.Session.CoverArt;
using DotCharter.Tests.Services.Session;
using DotCharter.Tone.Infrastructure.Storage;
using SkiaSharp;

namespace DotCharter.Tests.UI.ViewModels.Dialogs;

/// <summary>File ▸ Song metadata changes the cover after the project exists: crop, Save writes a new
///     512 × 512 file beside the project and points Chart.CoverArtPath at it, as one undo step.</summary>
public sealed class SongMetadataCoverTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("dotcharter-songmeta-cover-").FullName;

    public void Dispose() => BestEffortDelete.Directory(_dir);

    private (SongMetadataViewModel Vm, ChartData Chart, HistoryService History) Rig()
    {
        File.WriteAllBytes(Path.Combine(_dir, "cover.png"), File.ReadAllBytes(CoverCropTests.WriteHalves(32, 32, _dir)));
        var chart = new ChartData { Artist = "Some Artist", SongName = "Some Song", CoverArtPath = "cover.png" };
        var logger = new FakeAppLogger();
        var history = new HistoryService(logger);
        var state = new ProjectState
        {
            ActiveProject = new ChartProject { Chart = chart },
            CurrentProjectPath = Path.Combine(_dir, "song.dcproj")
        };
        var vm = new SongMetadataViewModel(state, history, FakeLocalization.English(), logger, new InertNewProjectSources(),
            new FakeSongKeyAudioEstimator());
        return (vm, chart, history);
    }

    [Fact]
    public async Task ANewCover_IsWrittenBesideTheProject_AndUndoRestoresTheOldPath()
    {
        var (vm, chart, history) = Rig();
        Assert.True(vm.Cover.HasCover);

        await vm.Cover.TakeFileAsync(CoverCropTests.WriteHalves(1200, 700, _dir));
        await ((IAsyncRelayCommand)vm.Cover.Crop.ApplyCommand).ExecuteAsync(null);
        vm.SaveCommand.Execute(null);

        Assert.Equal("cover-2.png", chart.CoverArtPath);
        using (var written = SKBitmap.Decode(Path.Combine(_dir, chart.CoverArtPath)))
            Assert.Equal((CoverCrop.OutputSize, CoverCrop.OutputSize), (written.Width, written.Height));
        Assert.True(File.Exists(Path.Combine(_dir, "cover.png")), "the old cover file is kept for undo");

        history.Undo();
        Assert.Equal("cover.png", chart.CoverArtPath);
    }

    [Fact]
    public void Remove_ClearsThePath_AndAnUntouchedCoverIsKept()
    {
        var (vm, chart, _) = Rig();
        vm.SaveCommand.Execute(null);
        Assert.Equal("cover.png", chart.CoverArtPath);

        var (second, secondChart, _) = Rig();
        second.Cover.RemoveCommand.Execute(null);
        second.SaveCommand.Execute(null);
        Assert.Equal("", secondChart.CoverArtPath);
    }
}
