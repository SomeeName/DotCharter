using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     Replace the FHP anchors of a range with the smallest set that covers every sound under the charting rules
///     (<see cref="AnchorSuggester" />): the generator's walk, kept only when it adds no finding the range does not have.
///     Refused with the reason when it would, or when the anchors there are already that set.
/// </summary>
[ChartOperation("Replace the FHP anchors of a measure range with the smallest set that covers every note under the charting rules (generator plus rule check); refused when it would add a finding. suggest_anchors shows it first.",
    Codes.Malformed, Codes.UnknownArrangement, Codes.StepFailed, Codes.NoChange)]
public sealed record SuggestAnchorsStep(ChordStepSpan Span) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "suggest-anchors";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>The <see cref="SuggestAnchorsStep" /> on the allow-list: the action <see cref="AnchorSuggester" /> plans, or its refusal.</summary>
internal sealed class SuggestAnchorsStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(SuggestAnchorsStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var span = ((SuggestAnchorsStep)step).Span;
        if (ChordStepPlan.Resolve(project, span, out var refusal) is not var (arrangement, level)) return refusal!;
        var suggestion = AnchorSuggester.Suggest(arrangement, arrangement.Levels.IndexOf(level), project.Beats, span.Start, span.End);
        return suggestion.Action is { } action
            ? new ChartOperationStepPlan(action, suggestion.Suggested.Count, null)
            : ChartOperationStepPlan.Refused(suggestion.Code!, $"{suggestion.Reason} in \"{span.Arrangement.Name}\"");
    }
}
