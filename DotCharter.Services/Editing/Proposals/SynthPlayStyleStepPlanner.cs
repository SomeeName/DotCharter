using DotCharter.Services.State;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     What a play-style step changes: a null field stays as it is. A gap is a note value's divisor (4 is a quarter note),
///     one of <see cref="ChartSynthPlayRules.GapDivisors" />. <see cref="Reset" /> puts every rule back to its default and
///     takes no other field.
/// </summary>
public sealed record SynthPlayStyleChange(
    bool? HandShapesRing = null,
    bool? HoldSingleNoteGaps = null,
    int? SingleNoteGap = null,
    bool? HoldChordGaps = null,
    int? ChordGap = null,
    bool Reset = false)
{
    /// <summary>True when no rule is set.</summary>
    public bool IsEmpty => HandShapesRing is null && HoldSingleNoteGaps is null && SingleNoteGap is null && HoldChordGaps is null && ChordGap is null;
}

/// <summary>
///     Sets the chart synth's play style for the rules <see cref="Arrangement" /> plays by (guitar or bass, the family
///     the Mixer tab's Guitar | Bass switch follows), as the Playing style card does: one <see cref="SetSynthPlayStyleAction" />.
/// </summary>
[ChartOperation("Set how the chart synth plays the song's guitar or bass parts (the arrangement picks which rules): whether hand shapes ring, whether a single note or a chord is held over a short gap and how short (a note value 1/n), or reset them, as the Mixer tab's Playing style card does.",
    Codes.UnknownArrangement, Codes.Malformed, Codes.NoChange)]
public sealed record SetSynthPlayStyleStep(ChartArrangementTarget Arrangement, SynthPlayStyleChange Change) : ChartOperationStep
{
    /// <summary>The name of this step.</summary>
    public const string Name = "set-synth-play-style";

    /// <inheritdoc />
    public override string Op => Name;
}

/// <summary>The <see cref="SetSynthPlayStyleStep" /> on the allow-list: the Playing style card's own <see cref="SetSynthPlayStyleAction" />.</summary>
internal sealed class SetSynthPlayStyleStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(SetSynthPlayStyleStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var set = (SetSynthPlayStyleStep)step;
        var arrangement = set.Arrangement.Resolve(project);
        if (arrangement is null)
            return ChartOperationStepPlan.Refused(Codes.UnknownArrangement, $"there is no arrangement {set.Arrangement.Index} named \"{set.Arrangement.Name}\"");
        var change = set.Change;
        if (change.Reset == !change.IsEmpty)
            return ChartOperationStepPlan.Refused(Codes.Malformed, "the step sets at least one rule, or reset alone");
        foreach (var gap in (int?[])[change.SingleNoteGap, change.ChordGap])
        {
            if (gap is { } d && Array.IndexOf(ChartSynthPlayRules.GapDivisors, d) < 0)
                return ChartOperationStepPlan.Refused(Codes.Malformed, $"a gap is one of {string.Join(", ", ChartSynthPlayRules.GapDivisors)} (1/n of a whole note)");
        }

        var bass = ArrangementInstrument.IsBassPart(arrangement);
        var target = project.SynthPlayStyle.For(bass);
        var next = change.Reset ? new ChartSynthPlayRules() : Edited(target, change);
        var action = new SetSynthPlayStyleAction(target, next);
        return action.HasEffect
            ? new ChartOperationStepPlan(action, 1, null)
            : ChartOperationStepPlan.Refused(Codes.NoChange, $"the {(bass ? "bass" : "guitar")} play style already has those rules");
    }

    private static ChartSynthPlayRules Edited(ChartSynthPlayRules target, SynthPlayStyleChange change)
    {
        var next = target.Clone();
        next.HandShapesRing = change.HandShapesRing ?? next.HandShapesRing;
        next.HoldSingleNoteGaps = change.HoldSingleNoteGaps ?? next.HoldSingleNoteGaps;
        next.SingleNoteGapDivisor = change.SingleNoteGap ?? next.SingleNoteGapDivisor;
        next.HoldChordGaps = change.HoldChordGaps ?? next.HoldChordGaps;
        next.ChordGapDivisor = change.ChordGap ?? next.ChordGapDivisor;
        return next;
    }
}
