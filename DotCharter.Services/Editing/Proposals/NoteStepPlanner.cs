using DotCharter.Services.State;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     Where the edits of one <see cref="NotesStep" /> work: the level, the arrangement's string count, and the editor's
///     spacing pass (<see cref="ChartSpacingEnforcer.EnforceLevel(ChartLevel?, IList{BeatMarker}, AppConfig)" />) every
///     note action runs after itself, as the highway's edits do.
/// </summary>
internal sealed record NoteEditScope(ChartLevel Level, int Strings, Action PostPass);

/// <summary>What one edit plans: an action that has not run yet, or the refusal.</summary>
internal readonly record struct NoteEditPlan(IChartAction? Action, ChartProposalRejection? Refusal)
{
    public static NoteEditPlan Refused(string code, string reason) => new(null, new ChartProposalRejection(code, reason));

    public static NoteEditPlan Of(IChartAction action) => new(action, null);
}

/// <summary>
///     The <see cref="NotesStep" /> on the allow-list: each edit is planned on the result of the ones before it (they run
///     while it plans, and are undone again before this returns) and becomes the editor's own note action, so the step is
///     one composite of them. Every action keeps its <see cref="LinkPolicy.Propagate" /> policy, the one a highway edit
///     has, so an edit inside linked measures reaches every placement in the same undo step.
/// </summary>
internal sealed class NotesStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(NotesStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var notes = (NotesStep)step;
        if (notes.Edits is not { Count: > 0 } edits || edits.Count > NotesStep.MaxEdits)
            return ChartOperationStepPlan.Refused(Codes.Malformed, $"a notes step carries 1 to {NotesStep.MaxEdits} edits");
        if (FixStepPlan.Resolve(project, notes.Arrangement, out var refusal) is not { } arrangement) return refusal!;
        var level = notes.Level is not { } index
            ? ChartLevels.Hardest(arrangement)
            : index >= 0 && index < arrangement.Levels.Count ? arrangement.Levels[index] : null;
        if (level is null)
        {
            return ChartOperationStepPlan.Refused(Codes.Malformed,
                $"\"{arrangement.Name}\" has no level {notes.Level}; it has {arrangement.Levels.Count}");
        }

        var config = notes.Config ?? new AppConfig();
        var scope = new NoteEditScope(level, ChartSoundFacts.StringCount(arrangement),
            () => ChartSpacingEnforcer.EnforceLevel(level, project.Beats, config));
        return PlanEdits(scope, edits);
    }

    private static ChartOperationStepPlan PlanEdits(NoteEditScope scope, IReadOnlyList<NoteEdit> edits)
    {
        var done = new List<IChartAction>(edits.Count);
        try
        {
            for (var i = 0; i < edits.Count; i++)
            {
                var plan = NoteEditPlans.Plan(scope, edits[i]);
                if (plan.Refusal is { } refused)
                    return ChartOperationStepPlan.Refused(refused.Code, $"edit {i + 1} ({edits[i].Kind}): {refused.Reason}");
                plan.Action!.Execute();
                done.Add(plan.Action);
            }

            return new ChartOperationStepPlan(new CompositeAction([.. done]), done.Count, null);
        }
        finally
        {
            for (var i = done.Count - 1; i >= 0; i--) done[i].Undo();
        }
    }
}
