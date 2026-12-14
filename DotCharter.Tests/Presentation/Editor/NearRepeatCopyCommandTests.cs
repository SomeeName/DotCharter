using DotCharter.Presentation.Screens.Editor;
using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Selection;
using DotCharter.Tests.Services.State.Linking;

namespace DotCharter.Tests.Presentation.Editor;

/// <summary>
///     The palette's and the right-click menu's "Copy bar to near repeats": the bar the selection starts in, else the
///     playhead's bar, goes onto its near repeats as one undo step, and the status line names the bars.
/// </summary>
public sealed class NearRepeatCopyCommandTests
{
    [Fact]
    public void The_selected_bar_goes_onto_its_near_repeats_as_one_undo_step()
    {
        var (h, selection, command) = Setup();
        var before = Enumerable.Range(0, 8).Select(m => NearRepeatChart.Bar(h.Lead, m)).ToList();
        selection.SelectedNotes.Add(h.Lead.Levels[0].Notes.Single(n => n.Position == NearRepeatChart.At(0, 3)));

        var result = command.Run();

        Assert.Equal(CommandOutcome.Done, result.Outcome);
        Assert.Equal("NearRepeat_DoneOne", result.ResolvedKey);
        Assert.Equal(1, result.Args[0]);
        Assert.Equal(before[0], NearRepeatChart.Bar(h.Lead, 4));
        Assert.False(string.IsNullOrEmpty(h.State.MainDisplayMessage));
        h.History.Undo();
        Assert.Equal(before[4], NearRepeatChart.Bar(h.Lead, 4));
    }

    [Fact]
    public void Without_a_selection_the_playhead_bar_is_copied()
    {
        var (h, _, command) = Setup();
        var before = NearRepeatChart.Bar(h.Lead, 0);
        h.State.CurrentTimeMs = 100;

        var result = command.Run();

        Assert.Equal(CommandOutcome.Done, result.Outcome);
        Assert.Equal(before, NearRepeatChart.Bar(h.Lead, 4));
    }

    [Fact]
    public void A_bar_with_no_near_repeat_changes_nothing()
    {
        var (h, selection, command) = Setup();
        var before = Enumerable.Range(0, 8).Select(m => NearRepeatChart.Bar(h.Lead, m)).ToList();
        selection.SelectedNotes.Add(h.Lead.Levels[0].Notes.First(n => n.Position == NearRepeatChart.At(7, 0)));

        var result = command.Run();

        Assert.Equal(CommandOutcome.NothingToDo, result.Outcome);
        Assert.Equal("NearRepeat_None", result.Key);
        Assert.Equal(before, Enumerable.Range(0, 8).Select(m => NearRepeatChart.Bar(h.Lead, m)));
        Assert.False(h.History.CanUndo);
    }

    private static (LinkHarness H, SelectionService Selection, NearRepeatCopyCommand Command) Setup()
    {
        var h = new LinkHarness(NearRepeatChart.Project());
        var selection = new SelectionService();
        var config = new FakeConfigurationService { AppConfig = h.Config };
        return (h, selection, new NearRepeatCopyCommand(h.State, selection, h.History, config, FakeLocalization.KeysOnly()));
    }
}
