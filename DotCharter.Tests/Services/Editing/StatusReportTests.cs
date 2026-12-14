using DotCharter.Presentation;
using DotCharter.Services.Editing;

namespace DotCharter.Tests.Services.Editing;

/// <summary>#1667: services report <see cref="CommandResult" /> records; the presenter the UI installs says them.</summary>
public sealed class StatusReportTests
{
    [Fact]
    public void ABareStateShowsNothingForAReport()
    {
        var state = new ProjectState();

        state.Report(CommandResult.Done("Status_LoadedAudio", "a.ogg"));

        Assert.Equal("", state.MainDisplayMessage);
    }

    [Fact]
    public void AReportReachesTheInstalledPresenter()
    {
        var text = FakeLocalization.English();
        var state = new ProjectState();
        state.ResultPresenter = result => state.Show(result, text);

        state.Report(CommandResult.Done("Status_LoadedAudio", "a.ogg"));

        Assert.Equal(text.Format("Status_LoadedAudio", "a.ogg"), state.MainDisplayMessage);
    }

    [Fact]
    public void AnAlsoSentenceFollowsTheFirstWithOneSpace()
    {
        var text = FakeLocalization.English();
        var skipped = CommandResult.Counted(CommandOutcome.NothingToDo, "Status_LetRingShapesSkippedOne", "Status_LetRingShapesSkipped", 1);
        var result = CommandResult.Counted(CommandOutcome.Done, "Status_LetRingShapesCreatedOne", "Status_LetRingShapesCreated", 2) with { Also = skipped };

        var line = CommandResultText.Format(result, text);

        Assert.Equal(
            text.Plural("Status_LetRingShapesCreatedOne", "Status_LetRingShapesCreated", 2) + " " +
            text.Plural("Status_LetRingShapesSkippedOne", "Status_LetRingShapesSkipped", 1), line);
    }

    [Fact]
    public void ASilentAlsoAddsNothing()
    {
        var text = FakeLocalization.English();
        var result = CommandResult.NothingToDo("Status_NoChartLoaded") with { Also = CommandResult.Silent };

        Assert.Equal(text["Status_NoChartLoaded"], CommandResultText.Format(result, text));
    }
}
