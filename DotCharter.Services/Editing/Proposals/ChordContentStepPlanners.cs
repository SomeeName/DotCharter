using DotCharter.Services.Editing.ChordShapes;
using DotCharter.Services.Editing.Fingering;
using DotCharter.Services.State;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>What the chord-content steps share: the level, the per-string arrays read as grips, and the refusals.</summary>
internal static class ChordContentPlan
{
    /// <summary>The finger numbers a template may hold: T, 1, 2, 3, 4.</summary>
    private const int MaxFinger = 4;

    public static (Arrangement Arrangement, ChartLevel Level)? Resolve(ChartProject project, ChartArrangementTarget target, int? levelIndex,
        out ChartOperationStepPlan? refusal)
    {
        var span = new ChordStepSpan(target, levelIndex, FractionalPosition.Zero, new FractionalPosition(1));
        return ChordStepPlan.Resolve(project, span, out refusal);
    }

    /// <summary>The strings of <paramref name="values" /> that carry a value (not -1), by string index; the refusal when it does not fit the neck.</summary>
    public static Dictionary<int, int>? Grip(IReadOnlyList<int> values, int stringCount, string what, int max, out ChartOperationStepPlan? refusal)
    {
        refusal = null;
        if (values.Count != stringCount)
        {
            refusal = ChartOperationStepPlan.Refused(Codes.Malformed, $"{what} needs one entry per string: {stringCount}, not {values.Count}");
            return null;
        }

        var grip = new Dictionary<int, int>();
        for (var s = 0; s < values.Count; s++)
        {
            if (values[s] == -1) continue;
            if (values[s] < 0 || values[s] > max)
            {
                refusal = ChartOperationStepPlan.Refused(Codes.Malformed, $"{what} {values[s]} on string {s} is not -1 or 0 to {max}");
                return null;
            }

            grip[s] = values[s];
        }

        return grip;
    }

    public static Dictionary<int, int>? Frets(IReadOnlyList<int> frets, Arrangement arrangement, out ChartOperationStepPlan? refusal)
    {
        var grip = Grip(frets, ChartSoundFacts.StringCount(arrangement), "frets", FretLimits.MaxFret, out refusal);
        if (grip is null) return null;
        if (grip.Count < 2)
        {
            refusal = ChartOperationStepPlan.Refused(Codes.Malformed, "a chord plays two strings or more; use a note for one");
            return null;
        }

        var probe = new ChordTemplate { Frets = grip };
        if (ChordShapePlacement.ShapeRefusal(arrangement, probe) is var why && why != ChordShapePlacementRefusal.None)
        {
            refusal = ChartOperationStepPlan.Refused(Codes.StepFailed, Describe(why));
            return null;
        }

        return grip;
    }

    public static Dictionary<int, int>? Fingers(IReadOnlyList<int> fingers, Dictionary<int, int> frets, Arrangement arrangement,
        out ChartOperationStepPlan? refusal)
    {
        var grip = Grip(fingers, ChartSoundFacts.StringCount(arrangement), "fingers", MaxFinger, out refusal);
        if (grip is null) return null;
        var stray = grip.Keys.FirstOrDefault(s => !frets.ContainsKey(s), -1);
        if (stray >= 0)
        {
            refusal = ChartOperationStepPlan.Refused(Codes.Malformed, $"string {stray} has a finger but no fret");
            return null;
        }

        return grip;
    }

    /// <summary>The fingering the editor suggests for <paramref name="frets" /> on this arrangement.</summary>
    public static Dictionary<int, int> Suggested(ChartProject project, Arrangement arrangement, Dictionary<int, int> frets)
    {
        var probe = new ChordTemplate { Frets = new Dictionary<int, int>(frets) };
        ArrangementFingeringStyle.SetSuggestedFingers(arrangement, probe, ChartSoundFacts.StringCount(arrangement),
            ArrangementFingeringStyle.OfSong(project, arrangement));
        return probe.Fingers;
    }

    public static ChartOperationStepPlan Placed(ChordShapePlacementPlan plan) => plan.Action is { } action
        ? new ChartOperationStepPlan(action, plan.Created + plan.Reshaped, null)
        : plan.Refusal == ChordShapePlacementRefusal.SameShape
            ? ChartOperationStepPlan.Refused(Codes.NoChange, "the chord there already has that shape")
            : ChartOperationStepPlan.Refused(Codes.StepFailed, Describe(plan.Refusal));

    private static string Describe(ChordShapePlacementRefusal refusal) => refusal switch
    {
        ChordShapePlacementRefusal.StringOutOfRange => "the shape plays a string the arrangement has not got",
        ChordShapePlacementRefusal.BelowCapo => "a fret sits between the nut and the capo",
        ChordShapePlacementRefusal.OffNeck => "a fret is past the 24th",
        ChordShapePlacementRefusal.EmptyShape => "the shape plays no string",
        ChordShapePlacementRefusal.NoPreviousChord => "there is no chord before that position to repeat",
        _ => "the shape cannot be placed there"
    };

    public static ChordShapePlacementTarget Target(Arrangement arrangement, ChartLevel level) =>
        new(arrangement, level.Notes, level.Chords, new StrictCollisionService(), null);
}

/// <summary>
///     The <see cref="SetChordFretsStep" /> on the allow-list: the Chord shapes palette's placement
///     (<see cref="ChordShapePlacement.Plan" />, the same plan) of a shape found or made by
///     <see cref="ChordTemplateResolver.Resolve" />, in the flavour of the chord's own template when it has one.
/// </summary>
internal sealed class SetChordFretsStepPlanner(IChordNamingPolicy policy) : IChartOperationStepPlanner
{
    public Type StepType => typeof(SetChordFretsStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var set = (SetChordFretsStep)step;
        if (ChordContentPlan.Resolve(project, set.Arrangement, set.Level, out var refusal) is not var (arrangement, level)) return refusal!;
        if (ChordContentPlan.Frets(set.Frets, arrangement, out refusal) is not { } frets) return refusal!;

        var existing = level.Chords.FirstOrDefault(c => c.Position == set.At);
        var flavour = ArpeggioFlavour.Of(existing is null ? null : arrangement.FindChordTemplate(existing.TemplateId));
        var minted = new List<ChordTemplate>();
        var template = ChordTemplateResolver.Resolve(policy, arrangement, frets, flavour, null, minted, ArrangementFingeringStyle.OfSong(project, arrangement));
        return ChordContentPlan.Placed(ChordShapePlacement.Plan(ChordContentPlan.Target(arrangement, level), template, [set.At], minted));
    }
}

/// <summary>
///     The <see cref="RepeatPreviousChordStep" /> on the allow-list: the Repeat previous chord command's plan
///     (<see cref="ChordShapePlacement.PlanRepeatPrevious" />) at the step's position.
/// </summary>
internal sealed class RepeatPreviousChordStepPlanner(IChordNamingPolicy policy) : IChartOperationStepPlanner
{
    public Type StepType => typeof(RepeatPreviousChordStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var repeat = (RepeatPreviousChordStep)step;
        if (ChordContentPlan.Resolve(project, repeat.Arrangement, repeat.Level, out var refusal) is not var (arrangement, level)) return refusal!;

        var plan = ChordShapePlacement.PlanRepeatPrevious(policy, ChordContentPlan.Target(arrangement, level), repeat.At,
            ArrangementFingeringStyle.OfSong(project, arrangement));
        return ChordContentPlan.Placed(plan);
    }
}

/// <summary>
///     The <see cref="AddChordTemplateStep" /> on the allow-list: a new template added by
///     <see cref="AddChordTemplatesAction" />, as the template editor's New does. A grip the arrangement already has in the
///     same arpeggio flavour is refused rather than doubled.
/// </summary>
internal sealed class AddChordTemplateStepPlanner(IChordNamingPolicy policy) : IChartOperationStepPlanner
{
    public Type StepType => typeof(AddChordTemplateStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var add = (AddChordTemplateStep)step;
        if (FixStepPlan.Resolve(project, add.Arrangement, out var refusal) is not { } arrangement) return refusal!;
        if (ChordContentPlan.Frets(add.Frets, arrangement, out refusal) is not { } frets) return refusal!;

        var flavour = new ArpeggioFlavour(add.AsArpeggio, false);
        var twin = arrangement.ChordTemplates.FirstOrDefault(t => flavour.Matches(t) && t.HasFrets(frets));
        if (twin is not null)
            return ChartOperationStepPlan.Refused(Codes.NoChange, $"template {twin.Id} already has these frets; edit it instead");

        var template = new ChordTemplate { Frets = frets, Name = (add.Name ?? "").Trim() };
        flavour.ApplyTo(template);
        if (add.Fingers is { } fingers)
        {
            if (ChordContentPlan.Fingers(fingers, frets, arrangement, out refusal) is not { } given) return refusal!;
            template.Fingers = given;
            template.Pinned = true;
        }
        else
        {
            template.Fingers = ChordContentPlan.Suggested(project, arrangement, frets);
        }

        if (template.Name.Length == 0) template.Name = NewChordNames.For(policy, arrangement, template.Frets);
        template.Id = arrangement.ChordTemplates.Count == 0 ? 0 : arrangement.ChordTemplates.Max(t => t.Id) + 1;
        return new ChartOperationStepPlan(new AddChordTemplatesAction(arrangement.ChordTemplates, [template]), 1, null);
    }
}

/// <summary>
///     The <see cref="EditChordTemplateStep" /> on the allow-list: the Edit shape dialog's Every use
///     (<see cref="ShapeEditPlanner.Apply" /> and <see cref="ShapeEditPlanner.RewriteInPlace" />, the same rewrite): the
///     template is changed in place and every chord on it plays the new grip. A grip another template already holds is
///     refused, so two templates never describe one shape.
/// </summary>
internal sealed class EditChordTemplateStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(EditChordTemplateStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var edit = (EditChordTemplateStep)step;
        if (FixStepPlan.Resolve(project, edit.Arrangement, out var refusal) is not { } arrangement) return refusal!;
        if (edit.Name is null && edit.Frets is null && edit.Fingers is null && edit.AsArpeggio is null)
            return ChartOperationStepPlan.Refused(Codes.Malformed, "the step changes nothing: give a name, frets, fingers or arpeggio");
        var shape = arrangement.FindChordTemplate(edit.TemplateId);
        if (shape is null)
            return ChartOperationStepPlan.Refused(Codes.StepFailed, $"\"{arrangement.Name}\" has no chord template {edit.TemplateId}");
        if (shape.GhostMask != 0)
            return ChartOperationStepPlan.Refused(Codes.StepFailed, $"template {shape.Id} holds ghost gems: edit them in the editor");

        var frets = shape.Frets;
        if (edit.Frets is { } given)
        {
            if (ChordContentPlan.Frets(given, arrangement, out refusal) is not { } checkedFrets) return refusal!;
            frets = checkedFrets;
        }

        var fingers = shape.Fingers;
        if (edit.Fingers is { } fingered)
        {
            if (ChordContentPlan.Fingers(fingered, frets, arrangement, out refusal) is not { } checkedFingers) return refusal!;
            fingers = checkedFingers;
        }
        else if (edit.Frets is not null && !MapEquality.SameEntries(frets, shape.Frets))
        {
            fingers = ChordContentPlan.Suggested(project, arrangement, frets);
        }

        var candidate = ShapeEditPlanner.Apply(shape, new ShapeEditDraft(frets, fingers, edit.Name ?? shape.Name, edit.Name is null && shape.Unnamed));
        if (edit.AsArpeggio is { } arpeggio) new ArpeggioFlavour(arpeggio, false).ApplyTo(candidate);
        else ArpeggioFlavour.Of(shape).ApplyTo(candidate);
        if (shape.HasSameShapeAs(candidate) && candidate.Name == shape.Name && candidate.Unnamed == shape.Unnamed
            && ArpeggioFlavour.Of(candidate) == ArpeggioFlavour.Of(shape))
        {
            return ChartOperationStepPlan.Refused(Codes.NoChange, $"template {shape.Id} already is that");
        }

        if (ShapeEditPlanner.FindMatch(arrangement, shape, candidate) is { } twin)
            return ChartOperationStepPlan.Refused(Codes.StepFailed, $"template {twin.Id} already has that grip");

        var (chords, shapes) = ChordShapeEdits.UsesOf(arrangement, shape);
        var action = ShapeEditPlanner.Composite(ShapeEditPlanner.RewriteInPlace(arrangement, shape, candidate, chords, shapes, true, null));
        return new ChartOperationStepPlan(action, 1 + chords.Count, null);
    }
}
