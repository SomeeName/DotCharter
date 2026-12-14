using DotCharter.Tone.Infrastructure.Storage;
using DotCharter.Services.Export;
using DotCharter.Services.Export.Rocksmith;
using DotCharter.Services.Parsing.Rscp;

namespace DotCharter.Tests.UI.ViewModels.Dialogs;

/// <summary>The export dialog's per-song fields live in the project file, not in memory (#1811).</summary>
public sealed partial class RocksmithExportDialogViewModelTests
{
    [Fact]
    public void Export_fields_survive_a_save_and_a_reload_into_a_new_project()
    {
        var projectPath = Path.Combine(_tempDir, "song.rscp");
        var cover = Path.Combine(_tempDir, "cover.png");
        File.WriteAllText(cover, "png");
        var outside = Directory.CreateTempSubdirectory("dotcharter-exportvm-out-").FullName;
        try
        {
            var first = new Harness(CreateValidProject());
            first.State.CurrentProjectPath = projectPath;
            using (var vm = first.Open())
            {
                vm.DlcKey = "mycustomkey";
                vm.PreviewAudioPath = Path.Combine(outside, "preview.wav");
                vm.AlbumArtPath = cover;
                vm.OutputPath = Path.Combine(outside, "mine_p.psarc");
                vm.TestFolder = outside;
                vm.CloseCommand.Execute(null);
            }

            new RscpChartSerializer().Save(projectPath, first.State.ActiveProject!);
            var reloaded = new RscpChartSerializer().Load(projectPath);
            Assert.NotSame(first.State.ActiveProject, reloaded);
            Assert.Equal("mycustomkey", reloaded.Chart.DlcKey);

            var second = new Harness(reloaded);
            second.State.CurrentProjectPath = projectPath;
            using var again = second.Open();
            Assert.Equal("mycustomkey", again.DlcKey);
            Assert.Equal(Path.Combine(outside, "preview.wav"), again.PreviewAudioPath);
            Assert.Equal(cover, again.AlbumArtPath);
            Assert.Equal(Path.Combine(outside, "mine_p.psarc"), again.OutputPath);
            Assert.Equal(outside, again.TestFolder);
        }
        finally
        {
            BestEffortDelete.Directory(outside);
        }
    }

    [Fact]
    public void The_dialogs_key_is_the_song_metadata_key_and_undo_takes_it_back()
    {
        var project = CreateValidProject();
        project.Chart.DlcKey = "fromMetadata";
        var h = new Harness(project);
        using (var vm = h.Open())
        {
            Assert.Equal("fromMetadata", vm.DlcKey);
            vm.DlcKey = "typedhere";
            vm.CloseCommand.Execute(null);
        }

        Assert.Equal("typedhere", project.Chart.DlcKey);
        h.History.Undo();
        Assert.Equal("fromMetadata", project.Chart.DlcKey);
    }

    [Fact]
    public async Task A_key_typed_in_the_dialog_is_the_key_of_the_export_and_of_the_save_companion_build()
    {
        using var keys = TestRocksmithKeys.UseNoKeys();
        var project = CreateValidProject();
        var harness = new Harness(project);
        var projectPath = Path.Combine(_tempDir, "project.dcproj");
        File.WriteAllText(projectPath, "project");
        harness.State.CurrentProjectPath = projectPath;
        using var vm = harness.Open();
        vm.AudioPath = CreateFakeWem();
        project.AudioFileName = Path.GetFileName(vm.AudioPath);
        vm.DlcKey = "TypedKeyOne";

        await vm.ExportCommand.ExecuteAsync(null);

        Assert.True(vm.HasResult);
        Assert.Equal("TypedKeyOne", project.Chart.DlcKey);
        var dialog = RsPackageMetadataFactory.Create(project, vm.BuildOptions(project)).DlcKey;
        var companionOptions = new RocksmithBuildOptions { OutputPath = "", AudioPath = "" };
        var companion = RsPackageMetadataFactory.Create(project, companionOptions).DlcKey;
        Assert.Equal("TypedKeyOne", dialog);
        Assert.Equal(dialog, companion);

        harness.Config.AppConfig.SaveCompanionPsarc = true;
        var saver = new SaveCompanionService(harness.Config, harness.Edit.Logger);
        Assert.NotNull(await saver.BuildPsarcAsync(projectPath, project, harness.State.TotalAudioLengthMs, TestContext.Current.CancellationToken));
        Assert.Equal("TypedKeyOne", project.Chart.DlcKey);
    }

    [Fact]
    public async Task The_dialog_warns_when_another_project_in_the_charts_folder_stores_the_key()
    {
        var charts = Directory.CreateDirectory(Path.Combine(_tempDir, "charts")).FullName;
        var mine = Directory.CreateDirectory(Path.Combine(charts, "Mine")).FullName;
        var copy = Directory.CreateDirectory(Path.Combine(charts, "Original Song")).FullName;
        File.WriteAllText(Path.Combine(copy, "project.dcproj"), "<project><dcDlcKey>SharedKey1</dcDlcKey><musicFileName>a.wav</musicFileName></project>");
        var project = CreateValidProject();
        project.Chart.DlcKey = "SharedKey1";
        var harness = new Harness(project);
        harness.State.CurrentProjectPath = Path.Combine(mine, "project.dcproj");
        using var vm = harness.Open();
        await vm.FindingsReady;

        Assert.Contains(vm.ValidationItems, i => i.Message.Contains("SharedKey1") && i.Message.Contains("Original Song"));
        Assert.False(vm.HasBlockingErrors);

        vm.DlcKey = "OtherKey99";
        await vm.FindingsReady;
        Assert.DoesNotContain(vm.ValidationItems, i => i.Message.Contains("Original Song"));
    }
}
