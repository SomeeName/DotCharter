using DotCharter.Presentation.Screens.Dialogs;
using DotCharter.Services.Editing;
using DotCharter.Services.Editing.ChordShapes;
using DotCharter.Services.Parsing.Rscp;
using DotCharter.Tone.Audio.Dsp.RsToneConversion;
using DotCharter.Tone.Audio.Dsp.Tones;

namespace DotCharter.Tests.Presentation.Dialogs;

/// <summary>#1602: the Tone designer searches the tones of the other recent projects, lists them with song and chain, and adds one as one undo step.</summary>
public sealed class ToneDesignerSearchTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("dotcharter-tonesearch-").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    private static ToneDefinition Tone(string key, params string[] descriptors)
    {
        var tone = RsToneAuthoring.CreateDefaultTone(key, key, RsGearCatalog.Shared) with { ToneDescriptors = descriptors };
        return new ToneDefinition { Key = key, Name = key, Json = RsToneJsonWriter.Write(tone) };
    }

    private string WriteProject(string file, string song, ToneDefinition tone)
    {
        var project = new ChartProject();
        project.Chart.SongName = song;
        project.Arrangements.Add(new Arrangement { Name = "Lead", ToneBase = tone.Key });
        project.ToneDefinitions.Add(tone);
        var path = Path.Combine(_dir, file);
        new RscpChartSerializer().Save(path, project);
        return path;
    }

    private (ToneDesignerViewModel Vm, HistoryService History, ChartProject Open) Open(params string[] recent)
    {
        var logger = new FakeAppLogger();
        var history = new HistoryService(logger);
        var chain = new FakeDspChainService([]);
        var open = new ChartProject();
        open.Arrangements.Add(new Arrangement { Name = "Lead" });
        var config = new FakeConfigurationService();
        config.LoadAppConfig().RecentProjects.AddRange(recent.Select(p => new RecentProjectEntry { Path = p, DisplayName = Path.GetFileName(p) }));
        var edit = new ChartEditDialogServices(RecordingProxy.Create<IChartEditorSurface>().Proxy, history, new ProjectState { ActiveProject = open },
            config, FakeLocalization.English(), logger, FixedChordNamingPolicy.Default);
        var vm = new ToneDesignerViewModel(edit, new FakeFileStorageService(), FakeTonelabSession.Targets(new TonePreviewSession(chain, new DcRigApplier(chain))),
            new DialogMemory(), DotCharter.Services.Plugins.PackageFeatures.All, NoOfflineRig.Instance);
        return (vm, history, open);
    }

    [Fact]
    public void ASearchByCharacter_ListsTheToneWithItsSong_AddsItAsOneUndoStep_AndSkipsABrokenProject()
    {
        var chorus = WriteProject("a.dcproj", "Song One", Tone("CleanChorus", "$[35723]CHORUS"));
        var lead = WriteProject("b.dcproj", "Song Two", Tone("SoloLead", "$[35724]LEAD"));
        var broken = Path.Combine(_dir, "broken.dcproj");
        File.WriteAllText(broken, "not a project");
        var (vm, history, open) = Open(broken, chorus, lead);

        vm.ProjectSearch.Text = "chorus";
        vm.ProjectSearch.Command.Execute(null);

        var item = Assert.Single(vm.ProjectSearch.Results);
        Assert.Equal("CleanChorus", item.Key);
        Assert.Contains("Song One", item.Detail, StringComparison.Ordinal);
        Assert.Contains("broken.dcproj", vm.ProjectSearch.Status, StringComparison.Ordinal);

        vm.AddImportedToProjectCommand.Execute(item);

        Assert.Equal(["CleanChorus"], open.ToneDefinitions.Select(t => t.Key));
        history.Undo();
        Assert.Empty(open.ToneDefinitions);
    }

    [Fact]
    public void ASearchThatFindsNothing_SaysSo()
    {
        var (vm, _, _) = Open(WriteProject("a.dcproj", "Song One", Tone("CleanChorus", "$[35723]CHORUS")));

        vm.ProjectSearch.Text = "fuzz";
        vm.ProjectSearch.Command.Execute(null);

        Assert.Empty(vm.ProjectSearch.Results);
        Assert.Equal(FakeLocalization.English()["Dialog_Tones_SearchNone"], vm.ProjectSearch.Status);
        Assert.Empty(vm.ImportStatus);
    }
}
