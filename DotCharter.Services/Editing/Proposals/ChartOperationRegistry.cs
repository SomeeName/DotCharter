using System.Reflection;
using System.Runtime.CompilerServices;
using DotCharter.Services.Editing.ChordShapes;
using DotCharter.Services.State;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     The allow-list of chart steps a proposal may carry, and the runner that plans them. A step type with no planner
///     here is refused (<see cref="ChartProposalRejectionCodes.UnknownStep" />). Each planner wraps one existing pure
///     entry point; replaying menu commands was rejected because they depend on the selection, the playhead, dialogs and
///     audio. Stem separation, imports and anything that makes notes from audio stay off the list; notes the client names
///     itself are edited through <see cref="NotesStep" />.
/// </summary>
public sealed class ChartOperationRegistry
{
    private readonly Dictionary<Type, IChartOperationStepPlanner> _planners;
    private readonly IReadOnlyList<IChartOperationStepPlanner> _ordered;

    /// <summary>A registry over <paramref name="planners" />, one per step type, naming new chords under <paramref name="naming" />.</summary>
    public ChartOperationRegistry(IEnumerable<IChartOperationStepPlanner> planners, IChordNamingPolicy? naming = null)
    {
        Naming = naming ?? FixedChordNamingPolicy.Default;
        ArgumentNullException.ThrowIfNull(planners);
        _ordered = [.. planners];
        _planners = _ordered.ToDictionary(p => p.StepType);
    }

    /// <summary>
    ///     The steps with fixed chord naming (<see cref="FixedChordNamingPolicy.Default" />), for tests and tools; the app
    ///     builds its own with <see cref="For" /> over the policy from DI.
    /// </summary>
    public static ChartOperationRegistry Default { get; } = For(FixedChordNamingPolicy.Default);

    /// <summary>The steps the app ships, naming new chords under <paramref name="policy" />.</summary>
    public static ChartOperationRegistry For(IChordNamingPolicy policy) => new([
        new CopyStructureStepPlanner(policy), new MoveBeatGridStepPlanner(), new AddMeasuresStepPlanner(), new SetMeasureTempoStepPlanner(),
        new AddSilenceStepPlanner(), new CopyEditsStepPlanner(policy), new NotesStepPlanner(),
        .. LinkSteps, .. FixSteps(policy), .. ChordSteps(policy), .. ShapeSteps(policy), .. ToneChangeSteps, .. EventSteps, .. ChordContentSteps(policy), .. HandShapeSteps(policy), .. MetadataSteps(policy), .. BeatSteps, .. EditorToolSteps(policy),
        .. ProjectSteps, .. PhraseSteps, .. StructureSteps(policy), .. RiffSteps(policy), .. LyricSteps, .. TempoToolSteps, .. NoteRangeSteps(policy)
    ], policy);

    /// <summary>The chord-naming policy the planners name new chords under; tools that import beside a proposal read it too.</summary>
    public IChordNamingPolicy Naming { get; }

    /// <summary>
    ///     The refusals any step may meet, whatever it is: a different project revision, a step off the list, a step that
    ///     plans nothing, steps that change nothing together, and a result that adds a chart finding.
    /// </summary>
    public static IReadOnlyList<string> CommonRefusals { get; } =
    [
        ChartProposalRejectionCodes.StaleRevision, ChartProposalRejectionCodes.UnknownStep, ChartProposalRejectionCodes.StepFailed,
        ChartProposalRejectionCodes.NoChange, ChartProposalRejectionCodes.Rules
    ];

    /// <summary>The editor's selection keys over a range: fret and string shifts, technique keys, nudges, paste, hand-shape templates, chord names.</summary>
    private static IChartOperationStepPlanner[] NoteRangeSteps(IChordNamingPolicy policy) =>
    [
        new ShiftNotesStepPlanner(policy), new NoteTechniqueStepPlanner(policy), new NudgeNotesStepPlanner(), new PasteRangeStepPlanner(policy),
        new ApplyHandShapeTemplateStepPlanner(), new AcceptSuggestedHandShapesStepPlanner(policy), new NameChordsStepPlanner()
    ];

    /// <summary>The editor's range tools: refret, double time, half time, hand shapes from let ring.</summary>
    private static IChartOperationStepPlanner[] EditorToolSteps(IChordNamingPolicy policy) =>
    [
        new RefretStepPlanner(), new SlideInToSlideStepPlanner(), new TempoScaleStepPlanner(typeof(DoubleTimeStep), 2.0), new TempoScaleStepPlanner(typeof(HalfTimeStep), 0.5),
        new HandShapesFromLetRingStepPlanner(policy)
    ];

    /// <summary>The phrase and section verbs: propagate a phrase, stamp a section, rename and delete a section.</summary>
    private static IChartOperationStepPlanner[] PhraseSteps =>
    [
        new PropagatePhraseStepPlanner(), new StampSectionStepPlanner(), new RenameSectionStepPlanner(), new DeleteSectionStepPlanner()
    ];

    /// <summary>
    ///     One phrase or section added or removed (a structure proposal's changes as steps), one FHP anchor set, moved,
    ///     removed or resized, and an arrangement's tone list.
    /// </summary>
    private static IChartOperationStepPlanner[] StructureSteps(IChordNamingPolicy policy) =>
    [
        new StructureMarkerStepPlanner(typeof(AddPhraseStep), policy), new StructureMarkerStepPlanner(typeof(RemovePhraseStep), policy),
        new StructureMarkerStepPlanner(typeof(AddSectionStep), policy), new StructureMarkerStepPlanner(typeof(RemoveSectionStep), policy), new SetStructureStepPlanner(policy),
        new SetAnchorStepPlanner(), new MoveAnchorStepPlanner(), new RemoveAnchorStepPlanner(), new SetAnchorWidthStepPlanner(),
        new SetArrangementTonesStepPlanner()
    ];

    /// <summary>The riff library: capture, paste, rename and delete a riff.</summary>
    private static IChartOperationStepPlanner[] RiffSteps(IChordNamingPolicy policy) =>
    [
        new CaptureRiffStepPlanner(), new PasteRiffStepPlanner(policy), new RenameRiffStepPlanner(), new DeleteRiffStepPlanner()
    ];

    /// <summary>
    ///     The tempo map tools: align the grid to the notes, apply a BPM estimate, fit the grid to the recording, lock the
    ///     beat map, the default start silence.
    /// </summary>
    private static IChartOperationStepPlanner[] TempoToolSteps =>
    [
        new AlignBeatGridStepPlanner(), new ApplyBpmEstimateStepPlanner(), new AlignToRecordingStepPlanner(), new LockBeatMapStepPlanner(),
        new SetDefaultStartSilenceStepPlanner()
    ];

    /// <summary>The event steps: add, edit, move and remove the event codes of a marker.</summary>
    private static IChartOperationStepPlanner[] EventSteps =>
    [
        new AddEventStepPlanner(), new EditEventStepPlanner(), new MoveEventStepPlanner(), new RemoveEventStepPlanner()
    ];

    /// <summary>The hand-shape steps: set a bar's start and end, split, merge, remove, and a grip from the held notes.</summary>
    private static IChartOperationStepPlanner[] HandShapeSteps(IChordNamingPolicy policy) =>
    [
        new SetHandShapeSpanStepPlanner(policy), new SplitHandShapeStepPlanner(policy), new MergeHandShapesStepPlanner(policy),
        new RemoveHandShapeStepPlanner(), new GenerateGripStepPlanner(policy), new ArpeggioToGripStepPlanner(policy)
    ];

    /// <summary>The chord conversions: power chord, merge into chords, split chords, muted strums to chord, double-stop names.</summary>
    private static IChartOperationStepPlanner[] ChordSteps(IChordNamingPolicy policy) =>
    [
        new PowerChordStepPlanner(policy), new MergeIntoChordsStepPlanner(policy), new SplitChordsStepPlanner(), new MutedStrumsToChordsStepPlanner(policy),
        new RemoveDoubleStopNamesStepPlanner()
    ];

    /// <summary>
    ///     The chord content steps: set a chord's frets, repeat the previous chord, add, edit, apply, merge, delete, split,
    ///     pin and name a chord template, apply a containing shape, remove the unused ones.
    /// </summary>
    private static IChartOperationStepPlanner[] ChordContentSteps(IChordNamingPolicy policy) =>
    [
        new SetChordFretsStepPlanner(policy), new RepeatPreviousChordStepPlanner(policy), new AddChordTemplateStepPlanner(policy), new EditChordTemplateStepPlanner(),
        new ApplyChordTemplateStepPlanner(), new MergeChordTemplateStepPlanner(), new RemoveUnusedChordTemplatesStepPlanner(),
        new DeleteChordTemplateStepPlanner(), new SplitChordTemplateStepPlanner(), new SetChordTemplatePinnedStepPlanner(),
        new ApplySuggestedChordNameStepPlanner(), new ApplyContainingShapeStepPlanner()
    ];

    /// <summary>
    ///     The grip and hand-shape verbs: two-fret fingering, chord flags, ghost gems, tapped harmonic, generate arpeggio,
    ///     accept suggested as arpeggios.
    /// </summary>
    private static IChartOperationStepPlanner[] ShapeSteps(IChordNamingPolicy policy) =>
    [
        new PairFingeringStepPlanner(), new ChordFlagStepPlanner(), new GhostGemsStepPlanner(policy), new TappedHarmonicStepPlanner(),
        new GenerateArpeggioStepPlanner(policy), new AcceptSuggestedArpeggiosStepPlanner(policy)
    ];

    /// <summary>The show-light, audio-check, song-metadata, synth play-style and package-metadata steps, the file imports and the audio commands.</summary>
    private static IChartOperationStepPlanner[] MetadataSteps(IChordNamingPolicy policy) =>
    [
        new GenerateShowlightsStepPlanner(), new ShowlightEditStepPlanner(typeof(AddShowlightStep)), new ShowlightEditStepPlanner(typeof(MoveShowlightStep)),
        new ShowlightEditStepPlanner(typeof(RemoveShowlightStep)), new SetAudioCheckSpotsStepPlanner(), new SetSongMetadataStepPlanner(), new SetSynthPlayStyleStepPlanner(),
        new ImportRsXmlStepPlanner(), new SetPackageMetadataStepPlanner(), new ImportGuitarProStepPlanner(policy), new ImportMidiStepPlanner(),
        new AttachTabStepPlanner(),
        new MediaStepPlanner<AttachAudioStep>(MediaStepChecks.AudioFile),
        new MediaStepPlanner<AttachYoutubeAudioStep>(MediaStepChecks.YoutubeUrl),
        new MediaStepPlanner<SeparateStemsStep>(static _ => null)
    ];

    /// <summary>The tone-change steps: set the tone of tone changes, add, move and remove one.</summary>
    private static IChartOperationStepPlanner[] LyricSteps =>
    [
        new AddLyricStepPlanner(), new MoveLyricStepPlanner(), new ResizeLyricStepPlanner(), new SetLyricTextStepPlanner(),
        new MarkLyricReviewedStepPlanner(), new SetLyricPhraseEndStepPlanner(), new SetLyricWordPartStepPlanner(),
        new CloseLyricGapsStepPlanner(), new AddVocalTrackStepPlanner(), new RemoveVocalTrackStepPlanner(),
        new SetVocalTrackStyleStepPlanner(), new SetVocalPhrasesStepPlanner()
    ];

    private static IChartOperationStepPlanner[] ToneChangeSteps =>
    [
        new SetToneChangeToneStepPlanner(), new AddToneChangeStepPlanner(), new MoveToneChangeStepPlanner(), new RemoveToneChangesStepPlanner(),
        new ReplaceToneInArrangementStepPlanner()
    ];

    /// <summary>
    ///     The fix and generator steps: Fix chart, an export finding's Fix, hand shapes, FHP, levels, an Issues-tab finding's
    ///     Fix, fingerings, FHP for a range, DLC Builder's fixes.
    /// </summary>
    private static IChartOperationStepPlanner[] FixSteps(IChordNamingPolicy policy) =>
    [
        new FixChartStepPlanner(policy), new ExportFixStepPlanner(policy), new GenerateHandShapesStepPlanner(policy), new GenerateFhpStepPlanner(),
        new GenerateLevelsStepPlanner(policy), new FixFindingStepPlanner(policy), new FixAllStepPlanner(policy), new GenerateFingeringsStepPlanner(policy), new GenerateFhpRangeStepPlanner(),
        new DlcBuilderFixesStepPlanner(), new SuggestAnchorsStepPlanner()
    ];

    /// <summary>
    ///     The beat and level verbs: move one beat, the Beat dialog, insert and remove a beat or measures, squash levels and
    ///     copy a level.
    /// </summary>
    private static IChartOperationStepPlanner[] BeatSteps =>
    [
        new MoveBeatStepPlanner(), new SetBeatStepPlanner(), new TempoRampStepPlanner(), new FermataStepPlanner(), new InsertBeatStepPlanner(), new RemoveBeatStepPlanner(),
        new AnchorMeasuresStepPlanner(), new ClearAnchorsStepPlanner(), new InsertMeasuresStepPlanner(), new RemoveMeasuresStepPlanner(), new SquashLevelsStepPlanner(), new CopyLevelStepPlanner()
    ];

    /// <summary>
    ///     The project-level edits: annotations, bookmarks, ignored findings, arrangement settings, and adding and deleting
    ///     an arrangement.
    /// </summary>
    private static IChartOperationStepPlanner[] ProjectSteps =>
    [
        new AddAnnotationStepPlanner(), new EditAnnotationStepPlanner(), new ResolveAnnotationStepPlanner(), new DeleteAnnotationStepPlanner(),
        new SetBookmarkStepPlanner(), new ClearBookmarkStepPlanner(), new IgnoreFindingStepPlanner(), new UnignoreFindingStepPlanner(),
        new SetArrangementSettingsStepPlanner(), new AddArrangementStepPlanner(), new DeleteArrangementStepPlanner(),
        new ConvertArrangementTuningStepPlanner()
    ];

    /// <summary>The link steps: create, link all, add a placement, unlink, split, rename, unlink all.</summary>
    private static IChartOperationStepPlanner[] LinkSteps =>
    [
        new CreateLinkStepPlanner(), new LinkAllStepPlanner(), new AddLinkPlacementStepPlanner(), new UnlinkStepPlanner(),
        new SplitLinkGroupStepPlanner(), new RenameLinkGroupStepPlanner(), new UnlinkAllStepPlanner(), new CopyToNearRepeatsStepPlanner()
    ];

    /// <summary>The step types on the list.</summary>
    public IReadOnlyCollection<Type> StepTypes => _planners.Keys;

    /// <summary>
    ///     Every step on the list, in the list's order: its name, what it does and the refusals its planner gives, read off
    ///     the step type's <see cref="ChartOperationAttribute" />. A step type without one is described as such, never left
    ///     out, so the list always has every entry.
    /// </summary>
    public IReadOnlyList<ChartOperationInfo> Describe() =>
    [
        .. _ordered.Select(p =>
        {
            var op = ((ChartOperationStep)RuntimeHelpers.GetUninitializedObject(p.StepType)).Op;
            var about = p.StepType.GetCustomAttribute<ChartOperationAttribute>();
            return new ChartOperationInfo(op, p.StepType, about?.Description ?? "(not described)", about?.Refusals ?? []);
        })
    ];

    /// <summary>
    ///     Plans <paramref name="steps" /> in order on <paramref name="project" />: each step plans on the result of the
    ///     ones before it, so each is run as soon as it is planned and all are undone again before this returns. The
    ///     project is as it was afterwards; the composite has not run. Null with the first step's rejection when any
    ///     step is not on the list or cannot run, or when the whole proposal changes nothing.
    /// </summary>
    public ChartOperationPlan? Plan(ChartProject project, IReadOnlyList<ChartOperationStep> steps, out ChartProposalRejection? rejection)
    {
        var rejections = new List<ChartProposalRejection>();
        var plan = PlanAll(project, steps, rejections);
        rejection = rejections.Count > 0 ? rejections[0] : null;
        return rejections.Count > 0 ? null : plan;
    }

    /// <summary>
    ///     Plans <paramref name="steps" /> like <see cref="Plan" />, but a step that cannot run does not stop the others:
    ///     its rejection goes into <paramref name="rejections" /> and the steps after it are still tried, on the chart
    ///     without it, so a client hears about every step that fails in one answer. The plan of the steps that did run
    ///     comes back even when some failed, so their chart findings can be checked too; it is null when none ran or
    ///     they change nothing. The proposal is only good when <paramref name="rejections" /> stays empty. The 0-based
    ///     index of each step that could not run goes into <paramref name="failedSteps" /> when it is given.
    /// </summary>
    public ChartOperationPlan? PlanAll(ChartProject project, IReadOnlyList<ChartOperationStep> steps, List<ChartProposalRejection> rejections,
        List<int>? failedSteps = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(steps);
        ArgumentNullException.ThrowIfNull(rejections);
        // Steps that write outside the chart (the riff library) write nothing while they are only tried here.
        using var trial = PlanTrial.Enter();
        var done = new List<IChartAction>(steps.Count);
        var notes = new List<string>();
        var failed = rejections.Count;
        Func<double, double>? mapMs = null;
        // Template ids name the templates as they are before the first step, whatever an earlier step renumbers.
        var templates = ChordTemplateRefs.Capture(project, steps);
        try
        {
            var changes = 0;
            for (var i = 0; i < steps.Count; i++)
            {
                // The audio is padded before every other step runs (ChartProposalHost.ApplyAsync), so only the first may add silence.
                // An audio command (attach, download, stems) runs instead of a chart edit, so it stands alone.
                var plan = i > 0 && steps[i] is AddSilenceStep
                    ? ChartOperationStepPlan.Refused(ChartProposalRejectionCodes.StepFailed,
                        "add silence must be the first step: the audio is padded before the other steps run")
                    : steps.Count > 1 && steps[i] is IProjectMediaStep
                        ? ChartOperationStepPlan.Refused(ChartProposalRejectionCodes.StepFailed,
                            "this step runs one of the app's audio commands and must be the only step of its proposal")
                        : PlanStep(project, steps[i], templates.GetValueOrDefault(i));
                if (plan.Rejection is { } refused)
                {
                    rejections.Add(refused with { Reason = $"step {i + 1} ({steps[i]?.Op}): {refused.Reason}", Step = i + 1 });
                    failedSteps?.Add(i);
                    continue;
                }

                plan.Action!.Execute();
                done.Add(plan.Action);
                mapMs = Then(mapMs, plan.MapMs);
                changes += plan.Changes;
                notes.AddRange(plan.Notes.Select(n => $"step {i + 1} ({steps[i].Op}): {n}"));
            }

            if (changes == 0)
            {
                // Only worth saying when nothing else was wrong: a proposal whose steps all failed changes nothing anyway.
                if (rejections.Count == failed)
                    rejections.Add(new ChartProposalRejection(ChartProposalRejectionCodes.NoChange, "the steps change nothing"));
                return null;
            }

            return new ChartOperationPlan(new CompositeAction(done) { LabelKey = ChartSoundProposalApplier.HistoryLabelKey }, changes)
            {
                MapMs = mapMs,
                Notes = notes
            };
        }
        finally
        {
            for (var i = done.Count - 1; i >= 0; i--) done[i].Undo();
        }
    }

    /// <summary>The time map of <paramref name="first" /> followed by <paramref name="next" />; null when neither moves the chart.</summary>
    private static Func<double, double>? Then(Func<double, double>? first, Func<double, double>? next) =>
        first is null ? next : next is null ? first : ms => next(first(ms));

    private ChartOperationStepPlan PlanStep(ChartProject project, ChartOperationStep step, IReadOnlyDictionary<string, ChordTemplate>? templates)
    {
        if (step is IChordTemplateStep)
        {
            if (ChordTemplateRefs.Resolve(project, step, templates, out var unresolved) is not { } resolved) return unresolved!;
            step = resolved;
        }
        if (step is null || !_planners.TryGetValue(step.GetType(), out var planner))
        {
            return ChartOperationStepPlan.Refused(ChartProposalRejectionCodes.UnknownStep,
                $"\"{step?.Op}\" is not a step a proposal may carry");
        }

        var plan = planner.Plan(project, step);
        return plan.Rejection is null && plan.Action is null
            ? ChartOperationStepPlan.Refused(ChartProposalRejectionCodes.StepFailed, "the step planned nothing")
            : plan;
    }
}
