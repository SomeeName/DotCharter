using DotCharter.Services.State;

namespace DotCharter.Services.Editing.Phrases;

/// <summary>
/// "This chorus appears 4× — edit one repeat, apply to all": replicates the
/// sound content of one <see cref="PhraseIteration"/>'s span into every other
/// iteration of the same phrase (<see cref="PhraseIteration.PhraseId"/>).
///
/// Span and clipping rules:
/// - An iteration's span runs from its position to the next phrase
///   iteration's position (any phrase), open-ended for the last iteration.
/// - Content is selected by its start position within the source span and
///   shifted by (targetStart − sourceStart) in beat space — a beat-grid shift,
///   so the copy lands on the corresponding beats of the target and its
///   wall-clock time follows the tempo map (see <c>TimelineMath</c>).
/// - When the target span is SHORTER than the source, shifted content that
///   would start at/after the target's end is dropped and sustains /
///   hand-shape ends are clamped to the target end.
/// - When the target span is LONGER, the remainder past the copied region is
///   left empty (the target's whole span is still cleared first — replace,
///   not merge).
/// - Sounds that start before a span but sustain into it belong to the
///   preceding span: they are neither copied from the source nor removed
///   from targets.
///
/// All removals + additions across every target go through the history
/// service as one <see cref="CompositeAction"/>, so a single undo restores
/// every target's previous content. The plan itself is <see cref="PhrasePropagation"/>,
/// which the chart-steps proposal runs too.
/// </summary>
public sealed class PhraseIterationPropagationService : IPhraseIterationPropagationService
{
    private readonly IHistoryService _historyManager;
    private readonly IAppLogger _logger;
    private readonly IEditingScope _scope;

    public PhraseIterationPropagationService(IHistoryService historyManager, IEditingScope scope, IAppLogger logger)
    {
        _historyManager = historyManager;
        _scope = scope;
        _logger = logger;
    }

    public int PropagateToAllIterations(PhraseIteration source)
    {
        ArgumentNullException.ThrowIfNull(source);

        if (_scope.Arrangement is not { } arrangement || _scope.Level is not { } level) return 0;

        var plan = PhrasePropagation.Plan(arrangement, level, source);
        if (plan.Source == null)
        {
            _logger.Warning(AppLogCategory.Events,
                $"Phrase propagation: source iteration at {source.Position} (phrase {source.PhraseId}) not found in the arrangement.");
            return 0;
        }

        if (plan.Action == null || !_historyManager.Do(plan.Action)) return 0;

        _logger.Info(AppLogCategory.Events,
            $"Propagated phrase iteration at {plan.Source.Position} (phrase {plan.Source.PhraseId}) to {plan.Targets} other iteration(s).");
        return plan.Targets;
    }
}
