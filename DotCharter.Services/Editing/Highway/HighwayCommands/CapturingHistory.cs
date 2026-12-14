using DotCharter.Services.State;

namespace DotCharter.Services.Editing.Highway.HighwayCommands;

/// <summary>
///     A history that keeps the one action a highway command hands it and runs nothing, so a chart step can take the
///     editor's own command as a plan: <see cref="Action" /> is what the command would have done, not done yet.
/// </summary>
internal sealed class CapturingHistory : IHistoryService
{
    /// <summary>The action the command handed over, or null when it found nothing to do.</summary>
    public IChartAction? Action { get; private set; }

    public event Action? HistoryChanged { add { } remove { } }
    public event Action<Arrangement?>? FocusRequested { add { } remove { } }
    public event Action? ActionFailed { add { } remove { } }
    public event Action<bool>? StepEnded { add { } remove { } }
    public event Action<IReadOnlyList<LinkPropagationReport>>? LinksPropagated { add { } remove { } }
    public bool IsApplyingStep => false;
    public bool CanUndo => false;
    public bool CanRedo => false;
    public int CurrentNodeId => 0;
    public int CurrentContentId => 0;

    /// <summary>The action <paramref name="command" /> plans, not run, or null.</summary>
    public static IChartAction? Plan(IHighwayEditCommand command)
    {
        var history = new CapturingHistory();
        return command.Execute(history) ? history.Action : null;
    }

    public bool OnlyHere(LinkPropagationReport report) => false;

    public void Clear() => Action = null;

    public bool Do(IChartAction action)
    {
        Action = action;
        return true;
    }

    public bool PushAction(IChartAction action) => Do(action);

    public void Undo()
    {
    }

    public void Redo()
    {
    }

    public void EndGesture()
    {
    }

    public IReadOnlyList<HistoryNodeSnapshot> GetTree() => [];

    public bool NavigateTo(int nodeId) => false;

    public IReadOnlyList<HistoryStepInfo> GetUndoSteps(int max = 64) => [];

    public IReadOnlyList<HistoryStepInfo> GetRedoSteps(int max = 64) => [];
}
