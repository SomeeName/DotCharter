using DotCharter.Services.Editing.ChordShapes;
using DotCharter.Services.Editing.Fingering;
using DotCharter.Services.Editing.Highway;
using DotCharter.Services.State;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     Splits every hand shape held across a new phrase start at that start, on every level, as the editor's Split
///     hand shape does (<see cref="HandShapeSplitter.ComputeSplits" />, <see cref="HandShapeSplitter.PlanSplits" />,
///     committed through <see cref="HandShapeBarCommit" />): the head keeps its grip, the tail takes the grip of its
///     own notes. Asked for by <c>splitHandShapesAtMarkers</c> on a structure proposal or an <c>addPhrase</c> step.
/// </summary>
internal static class PhraseStartHandShapeSplits
{
    /// <summary>
    ///     The structure write <paramref name="structure" /> followed by the splits at the starts of the phrases in
    ///     <paramref name="changes" /> that ask for them, as one action that has not run; <paramref name="structure" />
    ///     itself when none asks or nothing is held across a start.
    /// </summary>
    public static IChartAction With(IChordNamingPolicy policy, ChartProject project, Arrangement arrangement, IReadOnlyList<ChartStructureChange> changes, IChartAction structure)
    {
        var asked = changes.Where(c => c is { SplitHandShapes: not null, Kind: ChartStructureKind.Phrase, Op: ChartStructureOp.Add or ChartStructureOp.Move, To: not null })
            .ToList();
        if (asked.Count == 0) return structure;
        var positions = asked.Select(c => c.To!.Value).ToHashSet();
        var done = new List<IChartAction> { structure };
        structure.Execute();
        try
        {
            Splits(policy, project, arrangement, positions, asked[0].SplitHandShapes!, done);
        }
        finally
        {
            for (var i = done.Count - 1; i >= 0; i--) done[i].Undo();
        }

        return done.Count == 1 ? structure : new CompositeAction(done) { LabelKey = ChartSoundProposalApplier.HistoryLabelKey };
    }

    /// <summary>
    ///     The splits at <paramref name="positions" /> on every level of <paramref name="arrangement" />, each already executed and added to
    ///     <paramref name="done" /> (the caller undoes them, last first): level by level, each planned on the state the ones before it leave.
    ///     A hand shape the split rule leaves alone is left alone.
    /// </summary>
    public static void Splits(IChordNamingPolicy policy, ChartProject project, Arrangement arrangement, IReadOnlyCollection<FractionalPosition> positions, AppConfig config,
        List<IChartAction> done)
    {
        // A tail's new grip takes the next free id.
        foreach (var level in arrangement.Levels)
        {
            if (Level(policy, project, arrangement, level, positions, config) is not { } split) continue;
            split.Execute();
            done.Add(split);
        }
    }

    private static IChartAction? Level(IChordNamingPolicy policy, ChartProject project, Arrangement arrangement, ChartLevel level, IReadOnlyCollection<FractionalPosition> positions,
        AppConfig config)
    {
        var splits = HandShapeSplitter.ComputeSplits([.. level.HandShapes], positions);
        if (splits.Count == 0) return null;
        var plan = HandShapeSplitter.PlanSplits(new FingeringGenerationService(), config.SyncHandShapeToChordTemplate, arrangement, level.Notes,
            level.Chords, splits);
        List<IChartAction> additional = plan.NewTemplates.Count > 0 ? [new AddChordTemplatesAction(arrangement.ChordTemplates, plan.NewTemplates)] : [];
        return HandShapeBarCommit.Build(policy, project, arrangement, level, plan.Replaced, plan.Added, additional, config);
    }
}
