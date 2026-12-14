using DotCharter.Localization;
using DotCharter.Presentation;
using DotCharter.Services.Editing;
using DotCharter.Tests.Services.Editing.Maintenance;

namespace DotCharter.Tests.Services.Editing;

/// <summary>
///     #1667: the tempo-map commands return a <see cref="CommandResult" /> and the caller shows it through
///     <see cref="CommandResultText" />. These pin each converted command's outcome and key, and that the formatter
///     reads the line exactly as the services used to (plain, formatted, and both plural forms).
/// </summary>
public sealed class CommandResultTests
{
    private static readonly ILocalizationService English = FakeLocalization.English();

    [Fact]
    public void Formatter_ReadsPlainFormattedAndPluralLines_LikeTheLocalizationService()
    {
        Assert.Equal(English["Status_NoChartLoaded"], CommandResultText.Format(CommandResult.NoChartLoaded(), English));
        Assert.Equal(English.Format("Status_BeatInserted", 3), CommandResultText.Format(CommandResult.Done("Status_BeatInserted", 3), English));
        foreach (var count in new[] { 1, 2 })
        {
            var result = CommandResult.Counted(CommandOutcome.Done, "Status_MeasuresAddedAtEndOne", "Status_MeasuresAddedAtEnd", count, count * 4);
            Assert.Equal(English.Plural("Status_MeasuresAddedAtEndOne", "Status_MeasuresAddedAtEnd", count, count * 4),
                CommandResultText.Format(result, English));
        }
    }

    [Fact]
    public void Severity_FollowsTheOutcome_AndShowWritesItWithTheLine()
    {
        Assert.Equal(StatusSeverity.Info, CommandResult.Done("Status_BeatInserted", 1).Severity);
        Assert.Equal(StatusSeverity.Error, CommandResult.Failed("Status_InsertBeatFailed", "boom").Severity);
        Assert.Equal(StatusSeverity.Warning, CommandResult.NothingToDo("Status_TempoMapOperationNoChange").AsWarning().Severity);

        var state = new ProjectState();
        state.Show(CommandResult.Failed("Status_InsertBeatFailed", "boom"), English);
        Assert.Equal(English.Format("Status_InsertBeatFailed", "boom"), state.MainDisplayMessage);
        Assert.Equal(StatusSeverity.Error, state.MainDisplaySeverity);
    }

    [Fact]
    public void TempoMapCommands_WithNoChart_SayNoChartLoaded_AndWriteNothing()
    {
        var h = new ChartPowerToolsTests.Harness();
        h.State.ActiveProject = null;
        var before = h.State.MainDisplayMessage;

        foreach (var result in AllTempoCommands(h))
        {
            Assert.Equal(CommandOutcome.NothingToDo, result.Outcome);
            Assert.Equal("Status_NoChartLoaded", result.Key);
        }

        Assert.Equal(before, h.State.MainDisplayMessage);
    }

    [Fact]
    public void TempoMapCommands_OnALockedGrid_SayBeatMapLocked()
    {
        var h = new ChartPowerToolsTests.Harness();
        h.State.ActiveProject!.IsBeatMapLocked = true;

        foreach (var result in AllTempoCommands(h))
        {
            Assert.False(result.Succeeded);
            Assert.Equal("Status_BeatMapLocked", result.Key);
        }

        Assert.False(h.History.CanUndo);
    }

    [Fact]
    public void TempoMapCommands_ThatChangeTheGrid_ReturnDoneWithTheirLine()
    {
        var h = new ChartPowerToolsTests.Harness();

        var inserted = h.Maintenance.InsertBeatAtPlayhead();
        Assert.Equal((CommandOutcome.Done, "Status_BeatInserted"), (inserted.Outcome, inserted.Key));

        var removed = h.Maintenance.RemoveBeatAtPlayhead();
        Assert.Equal((CommandOutcome.Done, "Status_BeatRemoved"), (removed.Outcome, removed.Key));

        var oneAtEnd = h.Maintenance.AddMeasuresAtEnd(1);
        Assert.Equal("Status_MeasuresAddedAtEndOne", oneAtEnd.ResolvedKey);
        Assert.Equal(1, oneAtEnd.Args[0]);

        var twoAtPlayhead = h.Maintenance.InsertMeasuresAtPlayhead(2);
        Assert.Equal("Status_MeasuresInsertedAtPlayhead", twoAtPlayhead.ResolvedKey);

        Assert.Equal(CommandOutcome.NothingToDo, h.Maintenance.AddMeasuresAtEnd(0).Outcome);
    }

    [Fact]
    public void AddMeasuresAtStart_WithNoRoomBeforeTheFirstBeat_IsAWarningThatChangesNothing()
    {
        var h = new ChartPowerToolsTests.Harness();

        var result = h.Maintenance.AddMeasuresAtStart(1);

        Assert.Equal((CommandOutcome.NothingToDo, "Status_NoRoomBeforeFirstBeat"), (result.Outcome, result.Key));
        Assert.Equal(StatusSeverity.Warning, result.Severity);
        Assert.False(h.History.CanUndo);
    }

    private static IEnumerable<CommandResult> AllTempoCommands(ChartPowerToolsTests.Harness h)
    {
        yield return h.Maintenance.AnchorEveryMeasure();
        yield return h.Maintenance.RemoveAllAnchors();
        yield return h.Maintenance.AddMeasuresAtStart(1);
        yield return h.Maintenance.AddMeasuresAtEnd(1);
        yield return h.Maintenance.InsertBeatAtPlayhead();
        yield return h.Maintenance.RemoveBeatAtPlayhead();
        yield return h.Maintenance.InsertMeasuresAtPlayhead(1);
        yield return h.Maintenance.AlignBeatGridToNotes(100);
        yield return h.Maintenance.MoveBeatGrid(100);
    }
}
