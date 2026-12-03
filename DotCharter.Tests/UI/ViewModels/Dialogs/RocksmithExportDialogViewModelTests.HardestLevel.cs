namespace DotCharter.Tests.UI.ViewModels.Dialogs;

/// <summary>#1155: the "Hardest level only" box beside "Export DLC Builder project".</summary>
public sealed partial class RocksmithExportDialogViewModelTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_box_starts_from_the_setting_and_no_package_follows_it(bool setting)
    {
        var project = CreateValidProject();
        var harness = new Harness(project);
        harness.Config.AppConfig.ExportXmlHardestLevelOnly = setting;
        var vm = harness.Open();

        Assert.Equal(setting, vm.DlcBuilderHardestLevelOnly);
        Assert.True(vm.BuildOptions(project).DlcBuilderSteps!.GenerateDynamicDifficulty);
        vm.DlcBuilderHardestLevelOnly = !setting;
        Assert.True(vm.BuildOptions(project).DlcBuilderSteps!.GenerateDynamicDifficulty);
        Assert.Equal(setting, harness.Config.AppConfig.ExportXmlHardestLevelOnly);
    }

    [Fact]
    public void A_changed_box_is_remembered_for_the_project_and_an_unchanged_one_follows_the_setting()
    {
        var harness = OpenHarness(CreateValidProject());
        harness.Vm.DlcBuilderHardestLevelOnly = true;
        harness.Vm.TryCancel();
        harness.Open();
        Assert.True(harness.Vm.DlcBuilderHardestLevelOnly);

        harness.Vm.DlcBuilderHardestLevelOnly = false;
        harness.Vm.TryCancel();
        harness.Config.AppConfig.ExportXmlHardestLevelOnly = true;
        harness.Open();
        Assert.True(harness.Vm.DlcBuilderHardestLevelOnly);
    }
}
