using DotCharter.Services.Editing.ChordShapes;
using DotCharter.Services.Editing.Structure;
using DotCharter.Services.State;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     The <see cref="CopyStructureStep" /> on the allow-list: the merge "Copy structure to other arrangements" runs
///     (<see cref="StructureMarkerMerge.MergeInto(Arrangement, Arrangement)" />), from one named arrangement onto one other. With the fit option the
///     copied markers are first adjusted to the target's notes (<see cref="StructureCopyFit" />) and each change is a note on the plan. A marker the target
///     has at the same place is overwritten, one only the target has stays, and the solo flag follows its phrase.
/// </summary>
internal sealed class CopyStructureStepPlanner(IChordNamingPolicy policy) : IChartOperationStepPlanner
{
    public Type StepType => typeof(CopyStructureStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var copyStep = (CopyStructureStep)step;
        if (copyStep.From.Resolve(project) is not { } source)
            return Unknown(copyStep.From);
        if (copyStep.To.Resolve(project) is not { } target)
            return Unknown(copyStep.To);
        if (ReferenceEquals(source, target))
            return ChartOperationStepPlan.Refused(ChartProposalRejectionCodes.StepFailed, "it copies an arrangement onto itself");
        if (source.EventPoints.Count == 0 && PhraseMarkers.All(source).Count == 0)
        {
            return ChartOperationStepPlan.Refused(ChartProposalRejectionCodes.StepFailed,
                $"\"{source.Name}\" has no sections or phrases to copy");
        }

        // Counted by running the copy and taking it straight back, so the project is as it was. The anchors to restate
        // are read off the copied structure in between.
        var copy = new CopyStructureAction(source, target, copyStep.EmptyPhrasesNoguitar, copyStep.FitToTarget ? project.Beats : null);
        copy.Execute();
        var changes = copy.Changes;
        var notes = copy.Report;
        var anchors = copyStep.RestateAnchors ? StructureCopyExtras.RestatedAnchors(target) : [];

        // A hand shape held across a phrase marker the fit moved is split at the new place, as addPhrase does with splitHandShapesAtMarkers.
        List<IChartAction> actions = [copy];
        if (copyStep.SplitHandShapes is { } config && copy.MovedPhrases.Count > 0)
            PhraseStartHandShapeSplits.Splits(policy, project, target, copy.MovedPhrases.ToHashSet(), config, actions);
        for (var i = actions.Count - 1; i >= 0; i--) actions[i].Undo();
        if (actions.Count == 1 && anchors.Count == 0) return new ChartOperationStepPlan(copy, changes, null) { Notes = notes };
        actions.AddRange(anchors.Select(a => (IChartAction)new AddAnchorsAction(a.Key.Anchors, a.Value)));
        return new ChartOperationStepPlan(new CompositeAction(actions), changes + anchors.Sum(a => a.Value.Count), null) { Notes = notes };
    }

    private static ChartOperationStepPlan Unknown(ChartArrangementTarget target) =>
        ChartOperationStepPlan.Refused(ChartProposalRejectionCodes.UnknownArrangement,
            $"there is no arrangement {target.Index} named \"{target.Name}\"");

    /// <summary>
    ///     Runs the merge and puts the target's structure back on undo: its markers (the same objects, with their old
    ///     values), its phrase list, the phrase each iteration points at and the phrase infos. A redo puts back what the
    ///     first run wrote, with the SAME marker and phrase info objects, because the later steps of a proposal are
    ///     planned on the markers of the first run: a fresh merge would make new markers they never see.
    /// </summary>
    private sealed class CopyStructureAction(Arrangement source, Arrangement target, bool emptyPhrasesNoguitar, IList<BeatMarker>? fitBeats)
        : IChartAction, ILinkPolicyAction
    {
        /// <summary>The markers the last run changed, plus the phrases it named noguitar.</summary>
        public int Changes { get; private set; }

        /// <summary>What fitting the copy to the target changed, one line each (empty without the option).</summary>
        public IReadOnlyList<string> Report { get; private set; } = [];

        /// <summary>The new places of the phrase markers the fit moved (empty without the option).</summary>
        public List<FractionalPosition> MovedPhrases { get; } = [];

        /// <summary>A whole-chart tool like the menu's copy structure (a project snapshot): linked copies that end up different are unlinked.</summary>
        public LinkPolicy LinkPolicy => LinkPolicy.UnlinkOnDivergence;

        private Snapshot? _before;
        private Snapshot? _after;

        public void Execute()
        {
            _before = Snapshot.Of(target);
            if (_after is not null)
            {
                _after.RestoreInto(target);
                return;
            }

            if (fitBeats is null)
            {
                Changes = StructureMarkerMerge.MergeInto(source, target);
            }
            else
            {
                var markers = StructureMarkerMerge.StructureMarkers(source);
                MovedPhrases.Clear();
                Report = StructureCopyFit.Fit(markers, target, fitBeats, MovedPhrases);
                Changes = StructureMarkerMerge.MergeInto(markers, source.PhraseInfos, target);
            }

            if (emptyPhrasesNoguitar) Changes += StructureCopyExtras.NameEmptyPhrases(target);
            _after = Snapshot.Of(target);
        }

        public void Undo() => _before?.RestoreInto(target);
    }

    private sealed record Snapshot(
        List<(EventPoint Marker, string Section, string Phrase, string Events, SectionStatus Status)> Markers,
        List<string> Phrases,
        List<(PhraseIteration Iteration, int PhraseId)> Iterations,
        List<(string Name, PhraseInfo Info, int MaxDifficulty, bool Solo)> Infos)
    {
        public static Snapshot Of(Arrangement a) => new(
            [.. a.EventPoints.Select(e => (e, e.Section, e.Phrase, e.Events, e.Status))],
            [.. a.Phrases],
            [.. a.PhraseIterations.Select(i => (i, i.PhraseId))],
            [.. a.PhraseInfos.Select(kv => (kv.Key, kv.Value, kv.Value.MaxDifficulty, kv.Value.Solo))]);

        public void RestoreInto(Arrangement a)
        {
            a.EventPoints.Clear();
            foreach (var (marker, section, phrase, events, status) in Markers)
            {
                marker.Section = section;
                marker.Phrase = phrase;
                marker.Events = events;
                marker.Status = status;
                a.EventPoints.Add(marker);
            }

            a.Phrases.Clear();
            a.Phrases.AddRange(Phrases);
            foreach (var (iteration, phraseId) in Iterations) iteration.PhraseId = phraseId;
            a.PhraseInfos.Clear();
            foreach (var (name, info, max, solo) in Infos)
            {
                info.MaxDifficulty = max;
                info.Solo = solo;
                a.PhraseInfos[name] = info;
            }
        }
    }
}
