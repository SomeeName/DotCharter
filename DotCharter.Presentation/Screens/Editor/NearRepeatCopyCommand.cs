using DotCharter.Core.Linking;
using DotCharter.Localization;
using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Collisions;
using DotCharter.Services.Editing.Linking;
using DotCharter.Services.Editing.Selection;
using DotCharter.Services.Infrastructure.Configuration;
using DotCharter.Services.State;

namespace DotCharter.Presentation.Screens.Editor;

/// <summary>
///     "Copy bar to near repeats", which the command palette and the charting view's right-click menu both run:
///     copies the bar the selection starts in (the playhead's bar without a selection) onto every bar that plays it
///     except for one or two notes, as one undo step. The status line names the bars it changed.
/// </summary>
public sealed class NearRepeatCopyCommand(ProjectState state, ISelectionService selection, IHistoryService history,
    IConfigurationService config, ILocalizationService localization)
{
    public CommandResult Run()
    {
        var result = Copy();
        state.Show(result, localization);
        return result;
    }

    private CommandResult Copy()
    {
        if (state.ActiveProject is not { } project || state.ActiveArrangement is not { } arrangement)
            return CommandResult.NothingToDo("NearRepeat_None");

        var at = SelectionSpan.OrPlayhead(selection, state.CurrentTimeMs, project.Beats).First;
        var rule = MeasureContentOptions.Detection with { Spacing = ChartSpacingEnforcer.SpacingGapOf(config.LoadAppConfig()) };
        var plan = NearRepeatCopy.Plan(project, arrangement, at, NearRepeatCopyMode.Bar, link: false, rule);
        if (plan.Action == null) return CommandResult.NothingToDo("NearRepeat_None");

        history.EndGesture();
        history.Do(plan.Action);
        return CommandResult.Done("NearRepeat_DoneFmt", plan.Bars.Count, string.Join(", ", plan.Bars)) with { OneKey = "NearRepeat_DoneOne" };
    }
}
