using DotCharter.Services.Editing.ChordShapes;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     The <see cref="ApplyChordTemplateStep" /> on the allow-list: the chord template editor's shape pick
///     (<see cref="ChordTemplateSwitch.Build" />, the same action) over the chords of the span and the hand shapes over
///     them that share their template. A chord whose notes the template does not describe is refused, so no chord is
///     reshaped.
/// </summary>
internal sealed class ApplyChordTemplateStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(ApplyChordTemplateStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var apply = (ApplyChordTemplateStep)step;
        var span = apply.Span;
        if (span.End < span.Start) return ChartOperationStepPlan.Refused(Codes.Malformed, "the range ends before it starts");
        if (ChordStepPlan.Resolve(project, span.Arrangement, span.Level, out var refusal) is not var (arrangement, level)) return refusal!;
        if (arrangement.FindChordTemplate(apply.TemplateId) is not { } target)
            return ChartOperationStepPlan.Refused(Codes.UnknownTemplate, $"\"{arrangement.Name}\" has no chord template {apply.TemplateId}");
        if (apply.OnlyFromTemplateId is { } only && arrangement.FindChordTemplate(only) is null)
            return ChartOperationStepPlan.Refused(Codes.UnknownTemplate, $"\"{arrangement.Name}\" has no chord template {only}");

        bool Picked(int templateId) => templateId != target.Id && (apply.OnlyFromTemplateId is not { } from || templateId == from);

        var chords = level.Chords.Where(c => ChordTemplateStepPlan.Covers(span, c.Position) && Picked(c.TemplateId)).ToList();
        if (chords.FirstOrDefault(c => !target.DescribesChordNotes(c.ChordNotes)) is { } mismatch)
        {
            return new ChartOperationStepPlan(null, 0,
                new ChartProposalRejection(Codes.TemplateFrets, $"template {target.Id}'s frets are not those of the chord there", mismatch.Position));
        }

        var handShapes = level.HandShapes.Where(h => Picked(h.TemplateId)
            && chords.Any(c => c.TemplateId == h.TemplateId && h.Covers(c.Position))).ToList();
        if (handShapes.FirstOrDefault(h => arrangement.FindChordTemplate(h.TemplateId) is not { } own
                || !MapEquality.SameEntries(own.Frets, target.Frets)) is { } stray)
        {
            return new ChartOperationStepPlan(null, 0,
                new ChartProposalRejection(Codes.TemplateFrets, $"template {target.Id}'s frets are not those of the hand shape there", stray.Position));
        }

        if (chords.Count == 0 && handShapes.Count == 0)
            return ChartOperationStepPlan.Refused(Codes.NoChange, $"no chord there in \"{arrangement.Name}\" moves to template {target.Id}");

        return new ChartOperationStepPlan(ChordTemplateSwitch.Build(arrangement, target, chords, handShapes, null),
            chords.Count + handShapes.Count, null);
    }
}

/// <summary>
///     The <see cref="MergeChordTemplateStep" /> on the allow-list: the Chord shapes panel's Merge into
///     (<see cref="ChordShapeEdits.PlanMerge" />, the same plan), its refusals turned into refusal codes.
/// </summary>
internal sealed class MergeChordTemplateStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(MergeChordTemplateStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var merge = (MergeChordTemplateStep)step;
        if (FixStepPlan.Resolve(project, merge.Arrangement, out var refusal) is not { } arrangement) return refusal!;
        if (arrangement.FindChordTemplate(merge.FromTemplateId) is not { } source)
            return ChartOperationStepPlan.Refused(Codes.UnknownTemplate, $"\"{arrangement.Name}\" has no chord template {merge.FromTemplateId}");
        if (arrangement.FindChordTemplate(merge.IntoTemplateId) is not { } target)
            return ChartOperationStepPlan.Refused(Codes.UnknownTemplate, $"\"{arrangement.Name}\" has no chord template {merge.IntoTemplateId}");

        var plan = ChordShapeEdits.PlanMerge(arrangement, source, target, null);
        return plan.Action is { } action
            ? new ChartOperationStepPlan(action, plan.ChordsMoved + plan.HandShapesMoved, null)
            : plan.Refusal switch
            {
                ChordShapeEditRefusal.SameTemplate => ChartOperationStepPlan.Refused(Codes.SameTemplate, "a template cannot merge into itself"),
                ChordShapeEditRefusal.DifferentFrets => ChartOperationStepPlan.Refused(Codes.TemplateFrets,
                    $"templates {source.Id} and {target.Id} have different frets"),
                ChordShapeEditRefusal.DifferentArpeggio => ChartOperationStepPlan.Refused(Codes.TemplateArpeggio,
                    $"templates {source.Id} and {target.Id} differ in arpeggio"),
                ChordShapeEditRefusal.Unused => ChartOperationStepPlan.Refused(Codes.TemplateUnused, $"nothing uses template {source.Id}"),
                _ => ChartOperationStepPlan.Refused(Codes.StepFailed, "the merge cannot be built")
            };
    }
}

/// <summary>
///     The <see cref="RemoveUnusedChordTemplatesStep" /> on the allow-list: the Chord shapes panel's Remove unused
///     (<see cref="ChordShapeEdits.PlanRemoveUnused" />, the same plan).
/// </summary>
internal sealed class RemoveUnusedChordTemplatesStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(RemoveUnusedChordTemplatesStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var remove = (RemoveUnusedChordTemplatesStep)step;
        if (FixStepPlan.Resolve(project, remove.Arrangement, out var refusal) is not { } arrangement) return refusal!;
        var plan = ChordShapeEdits.PlanRemoveUnused(arrangement, null);
        return plan.Action is { } action
            ? new ChartOperationStepPlan(action, plan.TemplatesRemoved, null)
            : ChartOperationStepPlan.Refused(Codes.NoChange, $"every chord template of \"{arrangement.Name}\" is in use");
    }
}

/// <summary>What the chord template steps share.</summary>
internal static class ChordTemplateStepPlan
{
    /// <summary>Whether <paramref name="at" /> is in the span, or is its one position when its end equals its start.</summary>
    public static bool Covers(ChordStepSpan span, FractionalPosition at) => span.End == span.Start ? at == span.Start : ChordStepPlan.In(span, at);

    /// <summary>Refused: the arrangement has no template with that id.</summary>
    public static ChartOperationStepPlan Unknown(Arrangement arrangement, int templateId) =>
        ChartOperationStepPlan.Refused(Codes.UnknownTemplate, $"\"{arrangement.Name}\" has no chord template {templateId}");
}

/// <summary>
///     The <see cref="DeleteChordTemplateStep" /> on the allow-list: the Chord shapes panel's Delete
///     (<see cref="ChordShapeEdits.PlanDelete" />, the same plan), refused while the template is in use.
/// </summary>
internal sealed class DeleteChordTemplateStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(DeleteChordTemplateStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var delete = (DeleteChordTemplateStep)step;
        if (FixStepPlan.Resolve(project, delete.Arrangement, out var refusal) is not { } arrangement) return refusal!;
        if (arrangement.FindChordTemplate(delete.TemplateId) is not { } template) return ChordTemplateStepPlan.Unknown(arrangement, delete.TemplateId);

        var plan = ChordShapeEdits.PlanDelete(arrangement, template, null);
        return plan.Action is { } action
            ? new ChartOperationStepPlan(action, plan.TemplatesRemoved, null)
            : plan.Refusal == ChordShapeEditRefusal.InUse
                ? ChartOperationStepPlan.Refused(Codes.TemplateInUse, $"a chord or hand shape still uses template {template.Id}; merge it into another first")
                : ChartOperationStepPlan.Refused(Codes.StepFailed, "the delete cannot be built");
    }
}

/// <summary>
///     The <see cref="SplitChordTemplateStep" /> on the allow-list: the Chord shapes panel's Split off selection
///     (<see cref="ChordShapeEdits.PlanSplit" />, the same plan) over the uses the step names in place of a selection.
/// </summary>
internal sealed class SplitChordTemplateStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(SplitChordTemplateStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var split = (SplitChordTemplateStep)step;
        var span = split.Span;
        if (span.End < span.Start) return ChartOperationStepPlan.Refused(Codes.Malformed, "the range ends before it starts");
        if (ChordStepPlan.Resolve(project, span.Arrangement, span.Level, out var refusal) is not var (arrangement, level)) return refusal!;
        if (arrangement.FindChordTemplate(split.TemplateId) is not { } source) return ChordTemplateStepPlan.Unknown(arrangement, split.TemplateId);

        bool Picked(FractionalPosition at) => split.Positions is { Count: > 0 } positions ? positions.Contains(at) : ChordTemplateStepPlan.Covers(span, at);
        var plan = ChordShapeEdits.PlanSplit(arrangement, source,
            level.Chords.Where(c => c.TemplateId == source.Id && Picked(c.Position)),
            level.HandShapes.Where(h => h.TemplateId == source.Id && Picked(h.Position)), null);
        return plan.Action is { } action
            ? new ChartOperationStepPlan(action, plan.ChordsMoved + plan.HandShapesMoved, null)
            : plan.Refusal switch
            {
                ChordShapeEditRefusal.NothingSelected => ChartOperationStepPlan.Refused(Codes.NoChange,
                    $"no chord or hand shape on template {source.Id} starts there in \"{arrangement.Name}\""),
                ChordShapeEditRefusal.SelectionIsEveryUse => ChartOperationStepPlan.Refused(Codes.EveryUse,
                    $"that is every use of template {source.Id}; a split would only copy it"),
                _ => ChartOperationStepPlan.Refused(Codes.StepFailed, "the split cannot be built")
            };
    }
}

/// <summary>
///     The <see cref="SetChordTemplatePinnedStep" /> on the allow-list: a Chord shapes card's Pin grip
///     (<see cref="GripPins.SetPinned" />, the same action).
/// </summary>
internal sealed class SetChordTemplatePinnedStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(SetChordTemplatePinnedStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var pin = (SetChordTemplatePinnedStep)step;
        if (FixStepPlan.Resolve(project, pin.Arrangement, out var refusal) is not { } arrangement) return refusal!;
        if (arrangement.FindChordTemplate(pin.TemplateId) is not { } template) return ChordTemplateStepPlan.Unknown(arrangement, pin.TemplateId);
        if (!GripPins.CanToggle(template))
            return ChartOperationStepPlan.Refused(Codes.GhostGrip, $"template {template.Id} is a ghost grip, pinned by definition");

        return GripPins.SetPinned(arrangement, template, pin.Pinned) is { } action
            ? new ChartOperationStepPlan(action, 1, null)
            : ChartOperationStepPlan.Refused(Codes.NoChange, $"template {template.Id} is already {(pin.Pinned ? "pinned" : "unpinned")}");
    }
}

/// <summary>
///     The <see cref="ApplySuggestedChordNameStep" /> on the allow-list: the chord panel's suggested names
///     (<see cref="NewChordNames.Offers" />, the list it shows) and the shared template's rename for every use
///     (<see cref="ChordShapeEdits.PlanSetName" />, the same plan).
/// </summary>
internal sealed class ApplySuggestedChordNameStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(ApplySuggestedChordNameStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var apply = (ApplySuggestedChordNameStep)step;
        if (FixStepPlan.Resolve(project, apply.Arrangement, out var refusal) is not { } arrangement) return refusal!;
        if (arrangement.FindChordTemplate(apply.TemplateId) is not { } template) return ChordTemplateStepPlan.Unknown(arrangement, apply.TemplateId);

        var naming = ChordNamingOptions.For(apply.NamingStyle, arrangement, project.Chart);
        var offers = NewChordNames.Offers(arrangement, template.Frets, naming).Where(n => !string.IsNullOrWhiteSpace(n)).ToList();
        if (offers.Count == 0) return ChartOperationStepPlan.Refused(Codes.NoSuggestion, $"the panel suggests no name for template {template.Id}");
        var name = apply.ChordName ?? offers[0];
        if (!offers.Contains(name, StringComparer.Ordinal))
            return ChartOperationStepPlan.Refused(Codes.NotOffered, $"\"{name}\" is not a suggested name for template {template.Id}: {string.Join(", ", offers)}");

        var plan = ChordShapeEdits.PlanSetName(arrangement, template, name, false, null);
        return plan.Action is { } action
            ? new ChartOperationStepPlan(action, 1, null)
            : ChartOperationStepPlan.Refused(Codes.NoChange, $"template {template.Id} is already named \"{name}\"");
    }
}

/// <summary>
///     The <see cref="ApplyContainingShapeStep" /> on the allow-list: the chord panel's containing-shape offer
///     (<see cref="ChordShapeSuperset.FindContaining" />, the shapes it offers) applied with
///     <see cref="ChordTemplateSwitch.Build" />, the same action as picking one.
/// </summary>
internal sealed class ApplyContainingShapeStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(ApplyContainingShapeStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var apply = (ApplyContainingShapeStep)step;
        var span = apply.Span;
        if (span.End < span.Start) return ChartOperationStepPlan.Refused(Codes.Malformed, "the range ends before it starts");
        if (ChordStepPlan.Resolve(project, span.Arrangement, span.Level, out var refusal) is not var (arrangement, level)) return refusal!;
        if (arrangement.FindChordTemplate(apply.TemplateId) is not { } seed) return ChordTemplateStepPlan.Unknown(arrangement, apply.TemplateId);
        if (arrangement.FindChordTemplate(apply.IntoTemplateId) is not { } target) return ChordTemplateStepPlan.Unknown(arrangement, apply.IntoTemplateId);
        if (!ChordShapeSuperset.FindContaining(arrangement, seed).Any(t => ReferenceEquals(t, target)))
            return ChartOperationStepPlan.Refused(Codes.NotOffered, $"template {target.Id} is not a shape the panel offers as containing template {seed.Id}");

        var chords = level.Chords.Where(c => c.TemplateId == seed.Id && ChordTemplateStepPlan.Covers(span, c.Position)).ToList();
        var handShapes = level.HandShapes.Where(h => h.TemplateId == seed.Id
            && (ChordTemplateStepPlan.Covers(span, h.Position) || chords.Any(c => h.Covers(c.Position)))).ToList();
        if (chords.Count == 0 && handShapes.Count == 0)
            return ChartOperationStepPlan.Refused(Codes.NoChange, $"no chord or hand shape on template {seed.Id} starts there in \"{arrangement.Name}\"");

        return new ChartOperationStepPlan(ChordTemplateSwitch.Build(arrangement, target, chords, handShapes, null), chords.Count + handShapes.Count, null);
    }
}
