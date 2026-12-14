using DotCharter.Presentation.Contracts.Settings;
using DotCharter.Presentation.Screens.Settings;

namespace DotCharter.Tests.Presentation.Settings;

/// <summary>#1391: Settings ▸ Charting rules loads, counts, saves, reverts, resets and searches the app's charting rules.</summary>
public sealed class ChartingRulesSettingsViewModelTests
{
    private static (ChartingRulesSettingsViewModel Vm, FakeConfigurationService Config, ProjectState State) NewRig(Action<ChartingRulesConfig>? seed = null)
    {
        var config = new FakeConfigurationService();
        seed?.Invoke(config.AppConfig.ChartingRules);
        var state = new ProjectState();
        var vm = new ChartingRulesSettingsViewModel(config, FakeLocalization.English(), state);
        vm.Load();
        return (vm, config, state);
    }

    [Fact]
    public void Load_ShowsTheSavedRules_AndCountsNothing()
    {
        var (vm, _, _) = NewRig(r =>
        {
            r.FhpShiftOnNote = true;
            r.MaxToneEffects = 2;
            r.Notes = "a";
        });

        Assert.True(vm.FhpShiftOnNote);
        Assert.False(vm.PhraseHasSection);
        Assert.Equal(2, vm.MaxToneEffects);
        Assert.Equal("a", vm.Notes);
        Assert.Empty(vm.UnsavedSettings);
    }

    [Fact]
    public void Save_WritesEveryRule_AndMovesTheRevisionTheIssuesTabWatches()
    {
        var (vm, config, state) = NewRig();
        var revision = state.ChartingRulesRevision;
        vm.PhraseHasSection = true;
        vm.EmptySectionIsNoguitar = true;
        vm.FhpShiftOnNote = true;
        vm.NoOneFretFhpShift = true;
        vm.NoteOutsideKey = true;
        vm.NearRepeatBar = true;
        vm.FhpOneNoteMicroshift = true;
        vm.LimitToneEffects = true;
        vm.MaxToneEffects = 40;
        vm.Notes = "rule";
        Assert.Equal(10, vm.UnsavedSettings.Count);

        vm.Save();

        var rules = config.AppConfig.ChartingRules;
        Assert.True(rules.PhraseHasSection && rules.EmptySectionIsNoguitar && rules.FhpShiftOnNote && rules.NoOneFretFhpShift && rules.NoteOutsideKey && rules.NearRepeatBar && rules.FhpOneNoteMicroshift && rules.LimitToneEffects);
        Assert.Equal(ChartingRulesConfig.MaxToneEffectSlots, rules.MaxToneEffects);
        Assert.Equal("rule", rules.Notes);
        Assert.Equal(revision + 1, state.ChartingRulesRevision);
        Assert.Empty(vm.UnsavedSettings);
    }

    [Fact]
    public void Revert_GoesBackToTheSavedRules_Reset_ToNewInstallRules()
    {
        var (vm, _, _) = NewRig(r => r.NoOneFretFhpShift = true);
        vm.NoOneFretFhpShift = false;
        vm.Notes = "draft";

        vm.Revert();
        Assert.True(vm.NoOneFretFhpShift);
        Assert.Equal("", vm.Notes);

        vm.Reset();
        Assert.False(vm.NoOneFretFhpShift);
        Assert.Equal(ChartingRulesConfig.DefaultMaxToneEffects, vm.MaxToneEffects);
        Assert.Single(vm.UnsavedSettings);
    }

    [Fact]
    public void Search_HidesTheRowsThatDoNotMatch()
    {
        var (vm, _, _) = NewRig();

        vm.ApplySearch("noguitar");

        Assert.DoesNotContain("chartingRules.emptySectionIsNoguitar", vm.HiddenKeys);
        Assert.Contains("chartingRules.phraseHasSection", vm.HiddenKeys);
        Assert.Contains("chartingRules.group.1", vm.HiddenKeys);
        vm.ApplySearch("");
        Assert.Empty(vm.HiddenKeys);
    }

    /// <summary>#1410: the import options stay on Import &amp; Export; the row here asks the shell for that page.</summary>
    [Fact]
    public void TheImportOptionsRow_AsksForTheImportPage()
    {
        var (vm, _, _) = NewRig();
        var asked = new List<string>();
        vm.PageRequested += asked.Add;

        vm.OpenImportOptionsCommand.Execute(null);

        Assert.Equal([SettingsPageKeys.ImportExport], asked);
        Assert.Contains(vm.SearchGroups.SelectMany(g => g.Rows), r => r.Key == "chartingRules.importOptions");
    }

    [Fact]
    public void TheTab_ConformsToItsContract() =>
        Assert.Empty(ContractConformanceTests.Violations(typeof(IChartingRulesSettingsScreen), NewRig().Vm));
}
