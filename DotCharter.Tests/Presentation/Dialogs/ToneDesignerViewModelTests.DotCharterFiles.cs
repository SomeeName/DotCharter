// The Tone designer's import from DotCharter's own files: a .dcsong song package and a project (#1187).
using DotCharter.Services.Parsing.Rscp;
using DotCharter.Services.Plugins;
using static DotCharter.Tests.Services.Package.DcSong.DcSongTestKit;

namespace DotCharter.Tests.Presentation.Dialogs;

public sealed partial class ToneDesignerViewModelTests
{
    private static ChartProject ProjectWithTones(params string[] keys)
    {
        var project = CreateProject();
        foreach (var key in keys) project.ToneDefinitions.Add(AuthoredTone(key, key + " tone"));
        return project;
    }

    /// <summary>A real <c>.dcsong</c> (no ffmpeg needed): the chart of <paramref name="chart" /> beside a stand-in Opus song.</summary>
    private string WriteSongPackage(string name, ChartProject chart)
    {
        var path = Path.Combine(_tempDir, name);
        BuildPackage(path, [new Member("chart.rscp", ChartBytes(_tempDir, chart), Deflate: true), new Member("audio/song.opus", RandomBytes(4096, 1))]);
        return path;
    }

    private string WriteProject(string name, ChartProject project)
    {
        var path = Path.Combine(_tempDir, name);
        new RscpChartSerializer().Save(path, project);
        return path;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ASongPackageWithSeveralTones_IsListed_AndAddAllSkipsTheKeyTheProjectHas_WithOrWithoutTheAddOn(bool addOn)
    {
        var project = ProjectWithTones("clean");
        var harness = new Harness(project) { Features = addOn ? PackageFeatures.All : PackageFeatures.None };
        var vm = harness.Open();
        harness.Storage.NextOpenFile = WriteSongPackage("song.dcsong", ProjectWithTones("CLEAN", "lead", "crunch"));

        await ImportFile(vm);

        Assert.Contains("*.dcsong", harness.Storage.RequestedFilters[^1]![0].Patterns);
        Assert.Contains("*.dcproj", harness.Storage.RequestedFilters[^1]![0].Patterns);
        Assert.Equal(["CLEAN", "lead", "crunch"], vm.ImportedTones.Select(t => t.Key));
        Assert.Equal(["clean"], project.ToneDefinitions.Select(t => t.Key));

        vm.AddAllImportedCommand.Execute(null);

        Assert.Equal(["clean", "lead", "crunch"], project.ToneDefinitions.Select(t => t.Key));
        Assert.Equal("lead tone", project.ToneDefinitions[1].Name);
        Assert.Contains("skipped: CLEAN", vm.ImportStatus, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AProjectWithTonesInTwoArrangements_ListsEveryTone_AndWritesNothing()
    {
        var source = ProjectWithTones("clean", "dist", "bassy");
        source.Arrangements[1].ToneBase = "bassy";
        var path = WriteProject("other.dcproj", source);
        var before = File.ReadAllBytes(path);
        var filesBefore = Directory.GetFiles(_tempDir, "*", SearchOption.AllDirectories).Length;
        var harness = new Harness(CreateProject());
        var vm = harness.Open();
        harness.Storage.NextOpenFile = path;

        await ImportFile(vm);

        Assert.Equal(["clean", "dist", "bassy"], vm.ImportedTones.Select(t => t.Key));
        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.Equal(filesBefore, Directory.GetFiles(_tempDir, "*", SearchOption.AllDirectories).Length);
    }

    [Fact]
    public async Task AProjectSavedAsRscpWithOneTone_AddsItAtOnce()
    {
        var project = CreateProject();
        var harness = new Harness(project) { Features = PackageFeatures.None };
        var vm = harness.Open();
        harness.Storage.NextOpenFile = WriteProject("old.rscp", ProjectWithTones("solo"));

        await ImportFile(vm);

        Assert.Equal("solo", Assert.Single(project.ToneDefinitions).Key);
        Assert.Equal("solo", vm.SelectedTone?.Key);
    }

    [Fact]
    public async Task DotCharterFilesWithoutTones_SayThereIsNothing()
    {
        var harness = new Harness(CreateProject());
        var vm = harness.Open();

        harness.Storage.NextOpenFile = WriteProject("empty.dcproj", CreateProject());
        await ImportFile(vm);
        Assert.Equal("The file holds no tones.", vm.ImportStatus);

        vm = harness.Open();
        harness.Storage.NextOpenFile = WriteSongPackage("empty.dcsong", CreateProject());
        await ImportFile(vm);
        Assert.Equal("The file holds no tones.", vm.ImportStatus);
    }

    [Fact]
    public async Task ADamagedSongPackage_IsACleanErrorInTheStatusLine_WithoutAChange()
    {
        var project = CreateProject();
        var harness = new Harness(project) { Features = PackageFeatures.None };
        var vm = harness.Open();

        // Not a zip at all: the untrusted reader refuses it, and the add-on's package reader is never asked.
        harness.Storage.NextOpenFile = Path.Combine(_tempDir, "broken.dcsong");
        File.WriteAllBytes(harness.Storage.NextOpenFile, RandomBytes(2048, 9));
        await ImportFile(vm);
        Assert.StartsWith("Could not read tones: The file could not be read.", vm.ImportStatus, StringComparison.Ordinal);

        // A package whose chart member was tampered with fails its checksum.
        var tampered = Path.Combine(_tempDir, "tampered.dcsong");
        var chart = ChartBytes(_tempDir, ProjectWithTones("lead"));
        BuildPackage(tampered, [new Member("chart.rscp", chart), new Member("audio/song.opus", RandomBytes(4096, 1))]);
        FlipByteInside(tampered, chart);
        harness.Storage.NextOpenFile = tampered;
        vm = harness.Open();
        await ImportFile(vm);
        Assert.StartsWith("Could not read tones:", vm.ImportStatus, StringComparison.Ordinal);

        Assert.Empty(project.ToneDefinitions);
        Assert.Empty(vm.ImportedTones);
    }
}
