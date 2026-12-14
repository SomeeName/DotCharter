using DotCharter.Services.Editing.ChordShapes;
using DotCharter.Services.Editing.Fingering;
using DotCharter.Services.Editing.HandShapes;
using DotCharter.Services.Editing.Highway;
using DotCharter.Services.Editing.Maintenance;
using DotCharter.Services.Editing.Targets;
using DotCharter.Services.Editing.Tracks;
using DotCharter.Services.State;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     What the range steps share: the sounds of a span as the editor's selection, handed to the editor's own highway
///     command, whose action is taken as the plan (<see cref="CapturingHistory" />) instead of run.
/// </summary>
internal static class NoteRangePlan
{
    public static (List<GuitarNote> Notes, List<Chord> Chords) Sounds(ChartLevel level, ChordStepSpan span) =>
        (ChordStepPlan.Notes(level, span), [.. level.Chords.Where(c => ChordStepPlan.In(span, c.Position))]);

    /// <summary>The selection the editor's mutation keys take, with every string (an empty string mask) and the level's spacing pass.</summary>
    public static SelectedSoundMutationTargets Targets(IChordNamingPolicy policy, ChartProject project, Arrangement arrangement, ChartLevel level,
        List<GuitarNote> notes, List<Chord> chords, AppConfig config) =>
        new(level.Notes, level.Chords, notes, chords, arrangement, StringEditMask.Empty, PostPass(project, level, config), policy)
        {
            SyncedHandShapes = config.SyncHandShapeToChordTemplate ? level.HandShapes : null
        };

    public static Action PostPass(ChartProject project, ChartLevel level, AppConfig config) =>
        () => ChartSpacingEnforcer.EnforceLevel(level, project.Beats, config);

    public static ChartOperationStepPlan Of(IChartAction? action, int changes, ChordStepSpan span, string what) =>
        action is null ? ChordStepPlan.Nothing(span, what) : new ChartOperationStepPlan(action, changes, null);
}

/// <summary>The <see cref="ShiftNotesStep" /> on the allow-list: the editor's fret and string keys (<see cref="SelectedNoteMutationCommands" />).</summary>
internal sealed class ShiftNotesStepPlanner(IChordNamingPolicy policy) : IChartOperationStepPlanner
{
    public Type StepType => typeof(ShiftNotesStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var shift = (ShiftNotesStep)step;
        if (ChordStepPlan.Resolve(project, shift.Span, out var refusal) is not var (arrangement, level)) return refusal!;
        var (notes, chords) = NoteRangePlan.Sounds(level, shift.Span);
        if (notes.Count + chords.Count == 0) return ChordStepPlan.Nothing(shift.Span, "no note or chord");

        var t = NoteRangePlan.Targets(policy, project, arrangement, level, notes, chords, shift.Config ?? new AppConfig());
        var strings = ChartSoundFacts.StringCount(arrangement);
        var command = shift.Shift switch
        {
            NoteShift.FretUp => SelectedNoteMutationCommands.MoveFretUp(t),
            NoteShift.FretDown => SelectedNoteMutationCommands.MoveFretDown(t),
            NoteShift.FretUpOctave => SelectedNoteMutationCommands.MoveFretBy(t, 12),
            NoteShift.FretDownOctave => SelectedNoteMutationCommands.MoveFretBy(t, -12),
            NoteShift.StringUp => SelectedNoteMutationCommands.MoveStringUp(t, strings),
            NoteShift.StringDown => SelectedNoteMutationCommands.MoveStringDown(t),
            NoteShift.StringUpSamePitch => SelectedNoteMutationCommands.MoveStringPreservingPitch(t, 1, strings),
            _ => SelectedNoteMutationCommands.MoveStringPreservingPitch(t, -1, strings)
        };
        return NoteRangePlan.Of(CapturingHistory.Plan(command), notes.Count + chords.Count, shift.Span, "no note or chord that key would move");
    }
}

/// <summary>
///     The <see cref="NoteTechniqueStep" /> on the allow-list: the editor's Pick slide (<see cref="PickSlideCommand" />)
///     and bass picking and pass other notes toggles (<see cref="SelectedNoteMutationCommands" />).
/// </summary>
internal sealed class NoteTechniqueStepPlanner(IChordNamingPolicy policy) : IChartOperationStepPlanner
{
    public Type StepType => typeof(NoteTechniqueStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var technique = (NoteTechniqueStep)step;
        if (ChordStepPlan.Resolve(project, technique.Span, out var refusal) is not var (arrangement, level)) return refusal!;
        var (notes, chords) = NoteRangePlan.Sounds(level, technique.Span);
        if (notes.Count + chords.Count == 0) return ChordStepPlan.Nothing(technique.Span, "no note or chord");

        var config = technique.Config ?? new AppConfig();
        var t = NoteRangePlan.Targets(policy, project, arrangement, level, notes, chords, config);
        var command = technique.Technique switch
        {
            NoteRangeTechnique.PickSlide => new PickSlideCommand(new FixedEditingScope(project, arrangement, level),
                new EditTarget(EditTargetSource.Selection, notes, chords, []), new SelectionService(), StringEditMask.Empty, null, 0, config,
                NoteRangePlan.PostPass(project, level, config)),
            NoteRangeTechnique.Picking => SelectedNoteMutationCommands.TogglePicking(t),
            NoteRangeTechnique.PickingGroup => SelectedNoteMutationCommands.TogglePickingGroup(t),
            NoteRangeTechnique.PassOtherNotes => SelectedNoteMutationCommands.TogglePassOtherNotes(t),
            _ => SelectedNoteMutationCommands.TogglePassOtherNotesGroup(t)
        };
        return NoteRangePlan.Of(CapturingHistory.Plan(command), notes.Count + chords.Count, technique.Span, "no note or chord the key would change");
    }
}

/// <summary>The <see cref="NudgeNotesStep" /> on the allow-list: the editor's millisecond nudge keys (<see cref="MoveSelectedInTimeCommand" />).</summary>
internal sealed class NudgeNotesStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(NudgeNotesStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var nudge = (NudgeNotesStep)step;
        if (nudge.Ms == 0 || Math.Abs(nudge.Ms) > NudgeNotesStep.MaxMs)
            return ChartOperationStepPlan.Refused(Codes.Malformed, $"ms is 1 to {NudgeNotesStep.MaxMs} earlier (below 0) or later");
        if (ChordStepPlan.Resolve(project, nudge.Span, out var refusal) is not var (_, level)) return refusal!;
        var (notes, chords) = NoteRangePlan.Sounds(level, nudge.Span);
        List<HandShape> shapes = [.. level.HandShapes.Where(h => ChordStepPlan.In(nudge.Span, h.Position))];
        if (notes.Count + chords.Count + shapes.Count == 0) return ChordStepPlan.Nothing(nudge.Span, "no note, chord or hand shape");

        var beats = project.Beats;
        var command = new MoveSelectedInTimeCommand(
            new MoveSelectedInTimeCommand.Scope(level.Notes, level.Chords, level.HandShapes, level.Anchors, notes, chords, shapes, [], beats),
            starts => TimeShift.PlanMilliseconds(starts, nudge.Ms, beats),
            NoteRangePlan.PostPass(project, level, nudge.Config ?? new AppConfig()));
        if (CapturingHistory.Plan(command) is { } action) return new ChartOperationStepPlan(action, notes.Count + chords.Count + shapes.Count, null);
        return command.Result.Outcome switch
        {
            TimeMoveOutcome.AtStart => ChartOperationStepPlan.Refused(Codes.BeforeZero, "the range is already at the first beat"),
            TimeMoveOutcome.Collision or TimeMoveOutcome.HandShapeOverlap => ChartOperationStepPlan.Refused(Codes.Overlap,
                $"the nudge would land on another sound or hand shape ({command.Result.Outcome})"),
            _ => ChordStepPlan.Nothing(nudge.Span, "nothing the nudge would move")
        };
    }
}

/// <summary>
///     The <see cref="PasteRangeStep" /> on the allow-list: the span copied as the editor copies a selection, shifted as
///     the clipboard shifts a paste (<see cref="ClipboardPayload.ShiftedTo" />), what it replaces chosen by the paste's own
///     rule (<see cref="EditingClipboardCoordinator.CollectOverwriteTargets" />) and dropped through the highway's
///     drag-and-drop command, as Paste and Paste special commit.
/// </summary>
internal sealed class PasteRangeStepPlanner(IChordNamingPolicy policy) : IChartOperationStepPlanner
{
    public Type StepType => typeof(PasteRangeStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var paste = (PasteRangeStep)step;
        if (ChordStepPlan.Resolve(project, paste.Span, out var refusal) is not var (arrangement, level)) return refusal!;
        var config = paste.Config ?? new AppConfig();
        var (notes, chords) = NoteRangePlan.Sounds(level, paste.Span);
        List<HandShape> shapes = [.. level.HandShapes.Where(h => ChordStepPlan.In(paste.Span, h.Position))];
        if (paste.Mode is null)
        {
            notes = config.PasteIncludeNotes ? notes : [];
            chords = config.PasteIncludeChords ? chords : [];
            shapes = config.PasteIncludeHandShapes ? shapes : [];
        }

        if (notes.Count + chords.Count == 0) return ChordStepPlan.Nothing(paste.Span, "no note or chord to paste");
        var ids = chords.Select(c => c.TemplateId).Concat(shapes.Select(h => h.TemplateId)).Where(id => id >= 0).ToHashSet();
        var payload = new ClipboardPayload
        {
            BasePosition = paste.Span.Start,
            Notes = [.. notes.Select(n => n.Clone())],
            Chords = [.. chords.Select(c => c.Clone())],
            HandShapes = [.. shapes.Select(h => h.Clone())],
            ChordTemplates = arrangement.ChordTemplates.Where(t => ids.Contains(t.Id)).GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.First().Clone())
        }.ShiftedTo(paste.PasteAt);

        var mode = paste.Mode ?? (config.PasteReplacesExisting ? PasteSpecialMode.OverwriteSameType : PasteSpecialMode.Preserve);
        var track = new TrackEditorContext(arrangement, new SelectionService()) { Project = project, Level = level };
        var (rangeStart, rangeEnd) = EditingClipboardCoordinator.ComputePayloadRange(payload);
        var removals = EditingClipboardCoordinator.CollectOverwriteTargets(track, payload, mode, rangeStart, rangeEnd);
        var postPass = NoteRangePlan.PostPass(project, level, config);
        List<IChartAction> additional = removals.retainedHandShapes.Count > 0 ? [new AddHandShapesAction(level.HandShapes, removals.retainedHandShapes, postPass)] : [];
        var action = HandShapeBarCommit.Build(policy, project, arrangement, level,
            new HighwayDragDropChange(removals.notes, payload.Notes, removals.chords, payload.Chords, removals.hs, payload.HandShapes, [], []),
            additional, payload.ChordTemplates, paste.Mode != PasteSpecialMode.OverwriteAll, config);
        return NoteRangePlan.Of(action, payload.Notes.Count + payload.Chords.Count, paste.Span, "nothing the paste would add");
    }
}

/// <summary>
///     The <see cref="ApplyHandShapeTemplateStep" /> on the allow-list: Apply hand-shape template to chords
///     (<see cref="ChordEditingMaintenance.HandShapeTemplateTargets" /> and the <see cref="SwitchTemplateAction" /> it runs).
/// </summary>
internal sealed class ApplyHandShapeTemplateStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(ApplyHandShapeTemplateStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var apply = (ApplyHandShapeTemplateStep)step;
        if (ChordStepPlan.Resolve(project, apply.Span, out var refusal) is not var (arrangement, level)) return refusal!;
        var (_, chords) = NoteRangePlan.Sounds(level, apply.Span);
        var (targets, newStates) = ChordEditingMaintenance.HandShapeTemplateTargets(arrangement, level, chords);
        return targets.Count == 0
            ? ChordStepPlan.Nothing(apply.Span, "no chord off the template of the hand shape over it")
            : new ChartOperationStepPlan(StrandedShapes.Wrap(arrangement, new SwitchTemplateAction(targets, newStates, [], [], null)),
                targets.Count, null);
    }
}

/// <summary>
///     The <see cref="AcceptSuggestedHandShapesStep" /> on the allow-list: Accept suggested hand shapes over the sounds of
///     the span (<see cref="HandShapeSuggestionAcceptor.PlanHolding" />, the editor's own plan, not as arpeggios).
/// </summary>
internal sealed class AcceptSuggestedHandShapesStepPlanner(IChordNamingPolicy policy) : IChartOperationStepPlanner
{
    public Type StepType => typeof(AcceptSuggestedHandShapesStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var accept = (AcceptSuggestedHandShapesStep)step;
        if (ChordStepPlan.Resolve(project, accept.Span, out var refusal) is not var (arrangement, level)) return refusal!;
        var (notes, chords) = NoteRangePlan.Sounds(level, accept.Span);
        var plan = HandShapeSuggestionAcceptor.PlanHolding(policy, arrangement, level, notes.Select(n => n.Position).Concat(chords.Select(c => c.Position)),
            arpeggio: false, ArrangementFingeringStyle.OfSong(project, arrangement));
        return plan.IsEmpty
            ? ChordStepPlan.Nothing(accept.Span, "no suggested hand shape")
            : new ChartOperationStepPlan(new CompositeAction(ArrangementHandShapeGenerator.BuildActions(policy, arrangement, plan))
            {
                LabelKey = HandShapeSuggestionAcceptor.HistoryLabelKey
            }, plan.HandShapeCount, null);
    }
}

/// <summary>
///     The <see cref="NameChordsStep" /> on the allow-list: the Shape editor's Apply on the "Selected" rung
///     (<see cref="ShapeEditPlanner.Plan" />, the same plan) for each shape the chords of the span play, with only the name
///     changed. Each shape's plan runs while the next one plans, and is undone again, so two new shapes never take one id.
/// </summary>
internal sealed class NameChordsStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(NameChordsStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var naming = (NameChordsStep)step;
        var name = naming.ChordName?.Trim() ?? "";
        if (ChordNameLimit.Exceeds(name) || name.Any(char.IsControl))
            return ChartOperationStepPlan.Refused(Codes.NameInvalid, $"\"{name}\" is not a usable chord name");
        // A span that ends where it starts is one position (the "This chord" rung).
        var span = naming.Span;
        var single = span.Start == span.End;
        var resolved = single
            ? ChordStepPlan.Resolve(project, span.Arrangement, span.Level, out var refusal)
            : ChordStepPlan.Resolve(project, span, out refusal);
        if (resolved is not var (arrangement, level)) return refusal!;

        var chords = single ? level.Chords.Where(c => c.Position == span.Start).ToList() : NoteRangePlan.Sounds(level, span).Chords;
        var sync = (naming.Config ?? new AppConfig()).SyncHandShapeToChordTemplate;
        var done = new List<IChartAction>();
        var named = 0;
        try
        {
            foreach (var group in chords.Where(c => c.TemplateId >= 0).GroupBy(c => c.TemplateId))
            {
                if (arrangement.FindChordTemplate(group.Key) is not { } shape) continue;
                var draft = new ShapeEditDraft(shape.Frets, shape.Fingers, name, name.Length == 0);
                var plan = ShapeEditPlanner.Plan(new ShapeEditInput(arrangement, shape, null, [.. group], []), ShapeEditScope.Selection, draft, sync, null);
                if (plan.Action is not { } action) continue;
                action.Execute();
                done.Add(action);
                named += plan.Reach.Chords.Count;
            }

            return done.Count == 0
                ? ChordStepPlan.Nothing(naming.Span, $"no chord on a shape that is not already named \"{name}\"")
                : new ChartOperationStepPlan(new CompositeAction([.. done]) { LabelKey = ShapeEditPlanner.EditLabelKey }, named, null);
        }
        finally
        {
            for (var i = done.Count - 1; i >= 0; i--) done[i].Undo();
        }
    }
}
