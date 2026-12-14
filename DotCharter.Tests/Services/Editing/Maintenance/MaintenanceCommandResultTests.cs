using DotCharter.Presentation;
using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Maintenance;

namespace DotCharter.Tests.Services.Editing.Maintenance;

/// <summary>
///     The chart generation, power tool, structure and export-fix verbs report through a <see cref="CommandResult" />
///     and leave the status bar to the caller (#1667). These pin the key, the arguments and the outcome of each family,
///     and that the service itself wrote nothing.
/// </summary>
public sealed class MaintenanceCommandResultTests
{
    private const string Untouched = "untouched";

    private static string Text(CommandResult result) => CommandResultText.Format(result, FakeLocalization.English());

    private static ChartPowerToolsTests.Harness Setup()
    {
        var h = new ChartPowerToolsTests.Harness(new LevelSquashService());
        var level = h.State.ActiveArrangement!.Levels[0];
        level.Notes.Clear();
        int[] frets = [3, 5, 7, 8, 10, 12, 14, 15];
        for (var i = 0; i < frets.Length; i++)
            level.Notes.Add(new GuitarNote { Position = new FractionalPosition(i), StringIndex = 1, Fret = frets[i] });
        h.State.MainDisplayMessage = Untouched;
        return h;
    }

    private static CommandResult Run(ChartPowerToolsTests.Harness h, string verb) => verb switch
    {
        "FixChart" => h.Maintenance.FixChart(FixChartGroups.Both),
        "RemoveDoubleStopChordNames" => h.Maintenance.RemoveDoubleStopChordNames(),
        "SquashLevels" => h.Maintenance.SquashLevels(),
        "DeleteActiveArrangement" => h.Maintenance.DeleteActiveArrangement(),
        "DeleteActiveVocalTrack" => h.Maintenance.DeleteActiveVocalTrack(),
        "GenerateHandShapesForArrangement" => h.Maintenance.GenerateHandShapesForArrangement(),
        "GenerateLevels" => h.Maintenance.GenerateLevels(3),
        "PropagatePhraseAtPlayhead" => h.Maintenance.PropagatePhraseAtPlayhead(),
        "Refret" => h.Maintenance.Refret(),
        "CopyStructureToOtherArrangements" => h.Maintenance.CopyStructureToOtherArrangements(),
        "ApplyDlcBuilderFixes" => h.Maintenance.ApplyDlcBuilderFixes(),
        _ => throw new ArgumentOutOfRangeException(nameof(verb), verb, null)
    };

    [Theory]
    [InlineData("FixChart", "Status_NoChartLoaded")]
    [InlineData("RemoveDoubleStopChordNames", "Status_NoChartLoaded")]
    [InlineData("SquashLevels", "Status_NoArrangementSelected")]
    [InlineData("DeleteActiveArrangement", "Status_NoChartLoaded")]
    [InlineData("DeleteActiveVocalTrack", "Status_NoChartLoaded")]
    [InlineData("GenerateLevels", "Status_NoArrangementSelected")]
    [InlineData("Refret", "Status_NoArrangementSelected")]
    [InlineData("CopyStructureToOtherArrangements", "Status_NoArrangementSelected")]
    [InlineData("ApplyDlcBuilderFixes", "Status_NoChartLoaded")]
    public void WithNoChart_EachVerbRefusesWithItsKey_AndWritesNothing(string verb, string key)
    {
        var h = Setup();
        h.State.ActiveProject = null;

        var result = Run(h, verb);

        Assert.Equal(CommandOutcome.NothingToDo, result.Outcome);
        Assert.Equal(key, result.Key);
        Assert.Equal(FakeLocalization.English()[key], Text(result));
        Assert.Equal(Untouched, h.State.MainDisplayMessage);
    }

    [Fact]
    public void GenerateLevels_ThenSquash_ReportTheirLinesAsSuccesses()
    {
        var h = Setup();
        var name = h.State.ActiveArrangement!.Name;

        var generated = h.Maintenance.GenerateLevels(3);

        Assert.True(generated.Succeeded);
        Assert.Equal("Status_GenerateLevelsApplied", generated.Key);
        Assert.Equal([3, name], generated.Args);
        Assert.Equal(StatusSeverity.Success, generated.Severity);
        Assert.Equal(FakeLocalization.English().Format("Status_GenerateLevelsApplied", 3, name), Text(generated));

        var squashed = h.Maintenance.SquashLevels();

        Assert.True(squashed.Succeeded);
        Assert.Equal("Status_SquashLevelsApplied", squashed.Key);
        Assert.Equal([name], squashed.Args);
        Assert.Equal(StatusSeverity.Success, squashed.Severity);
        Assert.Equal(Untouched, h.State.MainDisplayMessage);
    }

    [Fact]
    public void SquashOnASingleLevel_AndTooFewLevels_AreNothingToDo()
    {
        var h = Setup();

        Assert.Equal("Status_SquashLevelsNoChange", h.Maintenance.SquashLevels().Key);
        var tooFew = h.Maintenance.GenerateLevels(1);
        Assert.Equal(CommandOutcome.NothingToDo, tooFew.Outcome);
        Assert.Equal("Status_GenerateLevelsNoChange", tooFew.Key);
    }

    [Fact]
    public void DeletingTheLastArrangement_IsRefused_WithItsOwnKey()
    {
        var h = Setup();
        Assert.Single(h.State.ActiveProject!.Arrangements);

        var result = h.Maintenance.DeleteActiveArrangement();

        Assert.Equal(CommandOutcome.NothingToDo, result.Outcome);
        Assert.Equal("Status_CannotDeleteLastArrangement", result.Key);
        Assert.Single(h.State.ActiveProject!.Arrangements);
    }

    [Fact]
    public void StructureVerbs_WithOneArrangement_SayThereIsNoOtherOne()
    {
        var h = Setup();
        var only = h.State.ActiveArrangement!;

        Assert.Equal("Status_CopyStructureNoTargets", h.Maintenance.CopyStructureToOtherArrangements().Key);
        var sync = h.Maintenance.SyncArrangement(only, only);
        Assert.Equal("Status_ArrangementSyncNoPair", sync.Result.Key);
        Assert.Equal(CommandOutcome.NothingToDo, sync.Result.Outcome);
        Assert.Equal(Untouched, h.State.MainDisplayMessage);
    }
}
