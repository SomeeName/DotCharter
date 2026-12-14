using DotCharter.Services.Editing.ChordShapes;
using DotCharter.Services.Editing.Fingering;
using DotCharter.Services.Editing.Fixing;
using DotCharter.Services.Editing.HandShapes;
using DotCharter.Services.Editing.Highway;
using DotCharter.Services.Editing.Maintenance;
using DotCharter.Services.State;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     The <see cref="PairFingeringStep" /> on the allow-list: the editor's two-fret fingering toggles
///     (<see cref="TwoFretPairFingering.Plan" />, the same plan). The template actions redraw nothing (no editor).
/// </summary>
internal sealed class PairFingeringStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(PairFingeringStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var pair = (PairFingeringStep)step;
        if (FixStepPlan.Resolve(project, pair.Arrangement, out var refusal) is not { } arrangement) return refusal!;

        var what = pair.Pair == TwoFretPair.PowerChord ? "power-chord" : "two-fret-octave";
        if (TwoFretPairFingering.Plan(arrangement, pair.Pair, pair.Fingering, null) is not { } plan)
            return ChartOperationStepPlan.Refused(Codes.NoChange, $"\"{arrangement.Name}\" has no {what} grip this fingering may change");
        return plan.Actions.Count == 0
            ? ChartOperationStepPlan.Refused(Codes.NoChange,
                $"every {what} grip in \"{arrangement.Name}\" is already {(plan.Fingering == PairFingering.IndexRing ? "1·3" : "1·4")}")
            : new ChartOperationStepPlan(new CompositeAction([.. plan.Actions]), plan.ChangedTemplateIds.Count, null);
    }
}

/// <summary>
///     The <see cref="ChordFlagStep" /> on the allow-list: the editor's chord-flag toggles (<see cref="ChordFlags.Plan" />,
///     the same plan) over the chords of the span.
/// </summary>
internal sealed class ChordFlagStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(ChordFlagStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var flag = (ChordFlagStep)step;
        if (ChordStepPlan.Resolve(project, flag.Span, out var refusal) is not var (_, level)) return refusal!;

        var chords = level.Chords.Where(c => ChordStepPlan.In(flag.Span, c.Position)).ToList();
        if (chords.Count == 0) return ChordStepPlan.Nothing(flag.Span, "no chord");
        var changes = flag.On is { } on ? chords.Count(c => ChordFlags.Get(c, flag.Flag) != on) : chords.Count;
        return ChordFlags.Plan(level, chords, flag.Flag, flag.On) is { } action
            ? new ChartOperationStepPlan(action, changes, null)
            : ChordStepPlan.Nothing(flag.Span, $"no chord whose {flag.Flag} flag is not already {(flag.On == true ? "on" : "off")}");
    }
}

/// <summary>
///     The <see cref="GhostGemsStep" /> on the allow-list: the editor's ghost-gem toggle (<see cref="GhostGems.Ghost" /> or
///     <see cref="GhostGems.Unghost" />, the plans <see cref="GhostGemCommands.Toggle" /> runs) over the span, every string
///     of a chord in scope.
/// </summary>
internal sealed class GhostGemsStepPlanner(IChordNamingPolicy policy) : IChartOperationStepPlanner
{
    public Type StepType => typeof(GhostGemsStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var ghost = (GhostGemsStep)step;
        if (ChordStepPlan.Resolve(project, ghost.Span, out var refusal) is not var (arrangement, level)) return refusal!;

        var plan = ghost.Unghost
            ? GhostGems.Unghost(arrangement, level, [.. level.HandShapes.Where(h => ChordStepPlan.In(ghost.Span, h.Position))])
            : GhostGems.Ghost(policy, arrangement, level, ChordStepPlan.Notes(level, ghost.Span),
                [.. level.Chords.Where(c => ChordStepPlan.In(ghost.Span, c.Position))], _ => true,
                ArrangementFingeringStyle.OfSong(project, arrangement));
        return plan.Action is { } action
            ? new ChartOperationStepPlan(action, plan.Gems, null)
            : ChordStepPlan.Nothing(ghost.Span, ghost.Unghost ? "no hand shape with a ghost gem" : "no note or chord that can become a ghost gem");
    }
}

/// <summary>
///     The <see cref="TappedHarmonicStep" /> on the allow-list: the editor's tapped-harmonic command
///     (<see cref="GhostGems.TappedHarmonic" />, the plan <see cref="GhostGemCommands.TappedHarmonic" /> runs) over the
///     single notes of the span.
/// </summary>
internal sealed class TappedHarmonicStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(TappedHarmonicStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var tapped = (TappedHarmonicStep)step;
        if (ChordStepPlan.Resolve(project, tapped.Span, out var refusal) is not var (arrangement, level)) return refusal!;

        var plan = GhostGems.TappedHarmonic(arrangement, level, ChordStepPlan.Notes(level, tapped.Span), tapped.FretOffset);
        return plan.Action is { } action
            ? new ChartOperationStepPlan(action, plan.Gems, null)
            : ChordStepPlan.Nothing(tapped.Span, "no single note that can become a tapped harmonic");
    }
}

/// <summary>
///     The <see cref="GenerateArpeggioStep" /> on the allow-list: Generate arpeggio from selection with every sound of the
///     span selected (<see cref="HandShapeFromSelectionGenerator.Plan" />, the editor's own plan), committed through the
///     highway's drag-and-drop command on the span's level (<see cref="HandShapeBarCommit" />).
/// </summary>
internal sealed class GenerateArpeggioStepPlanner(IChordNamingPolicy policy) : IChartOperationStepPlanner
{
    public Type StepType => typeof(GenerateArpeggioStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var arpeggio = (GenerateArpeggioStep)step;
        if (ChordStepPlan.Resolve(project, arpeggio.Span, out var refusal) is not var (arrangement, level)) return refusal!;

        var notes = ChordStepPlan.Notes(level, arpeggio.Span).ToHashSet();
        var chords = level.Chords.Where(c => ChordStepPlan.In(arpeggio.Span, c.Position)).ToHashSet();
        if (notes.Count == 0 && chords.Count == 0) return ChordStepPlan.Nothing(arpeggio.Span, "no note or chord");

        var plan = HandShapeFromSelectionGenerator.Plan(policy, project, arrangement, level.Notes, level.Chords, notes, chords, arpeggio: true,
            new FingeringGenerationService(), level.Anchors);
        if (plan is null) return ChordStepPlan.Nothing(arpeggio.Span, "no run of notes to put a hand shape over");
        return HandShapeBarCommit.Build(policy, project, arrangement, level, plan, arpeggio.Config) is { } action
            ? new ChartOperationStepPlan(action, plan.NewHandShapes.Count, null)
            : ChordStepPlan.Nothing(arpeggio.Span, "no hand shape the drop would add");
    }
}

/// <summary>
///     The <see cref="AcceptSuggestedArpeggiosStep" /> on the allow-list: Accept suggested as arpeggios over the sounds of
///     the span (<see cref="HandShapeSuggestionAcceptor.PlanHolding" />, the editor's own plan) with the actions Generate
///     hand shapes (arrangement) builds (<see cref="ArrangementHandShapeGenerator.BuildActions" />).
/// </summary>
internal sealed class AcceptSuggestedArpeggiosStepPlanner(IChordNamingPolicy policy) : IChartOperationStepPlanner
{
    public Type StepType => typeof(AcceptSuggestedArpeggiosStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var accept = (AcceptSuggestedArpeggiosStep)step;
        if (ChordStepPlan.Resolve(project, accept.Span, out var refusal) is not var (arrangement, level)) return refusal!;

        var positions = ChordStepPlan.Notes(level, accept.Span).Select(n => n.Position)
            .Concat(level.Chords.Where(c => ChordStepPlan.In(accept.Span, c.Position)).Select(c => c.Position));
        var plan = HandShapeSuggestionAcceptor.PlanHolding(policy, arrangement, level, positions, arpeggio: true,
            ArrangementFingeringStyle.OfSong(project, arrangement));
        return plan.IsEmpty
            ? ChordStepPlan.Nothing(accept.Span, "no suggested hand shape")
            : new ChartOperationStepPlan(new CompositeAction(ArrangementHandShapeGenerator.BuildActions(policy, arrangement, plan))
            {
                LabelKey = HandShapeSuggestionAcceptor.HistoryLabelKey
            }, plan.HandShapeCount, null);
    }
}
