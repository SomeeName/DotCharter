using DotCharter.Services.Editing.ChordShapes;
using DotCharter.Services.State;

namespace DotCharter.Services.Editing.Highway;

/// <summary>
///     The highway's drag-and-drop commit (<see cref="CommitHighwayDragDropCommand" />) of new hand shapes on a FIXED
///     arrangement and level, for a chart step that plans without the live editor. It is the command the editor's
///     Generate hand shape / arpeggio from selection runs through <c>HighwayEditingService.CommitHandShapeDragAndDrop</c>:
///     the same collision service, the same spacing pass after each action (<c>ChartSpacingEnforcer.EnforceLevel</c>
///     with the settings the step carries) and the chord / hand shape sync when that setting is on, so both write the
///     same edit.
/// </summary>
public static class HandShapeBarCommit
{
    /// <summary>The commit of <paramref name="plan" /> on <paramref name="level" /> as one action that has not run, or null.</summary>
    public static IChartAction? Build(IChordNamingPolicy policy, ChartProject project, Arrangement arrangement, ChartLevel level, HandShapeRunPlan plan, AppConfig config)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return Build(policy, project, arrangement, level, [], plan.NewHandShapes, plan.Additional, config);
    }

    /// <summary>
    ///     The commit that takes <paramref name="replaced" /> out of <paramref name="level" /> and puts <paramref name="added" />
    ///     in (a split, a merge or a removal of bars), with <paramref name="additional" /> actions in the same node, as one
    ///     action that has not run, or null.
    /// </summary>
    public static IChartAction? Build(IChordNamingPolicy policy, ChartProject project, Arrangement arrangement, ChartLevel level,
        IReadOnlyList<HandShape> replaced, IReadOnlyList<HandShape> added, IEnumerable<IChartAction> additional, AppConfig config)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(additional);
        ArgumentNullException.ThrowIfNull(config);
        return Build(policy, project, arrangement, level, new HighwayDragDropChange([], [], [], [], replaced, added, [], []), additional, null, false,
            config);
    }

    /// <summary>
    ///     The whole drop of <paramref name="change" /> on <paramref name="level" /> (sounds, bars and anchors), as one
    ///     action that has not run, or null. A paste passes the templates its chords and bars came with and keeps the
    ///     sounds it does not cover, as the editor's paste does.
    /// </summary>
    internal static IChartAction? Build(IChordNamingPolicy policy, ChartProject project, Arrangement arrangement, ChartLevel level, HighwayDragDropChange change,
        IEnumerable<IChartAction> additional, IReadOnlyDictionary<int, ChordTemplate>? incomingTemplates, bool preserveUnpastedSounds,
        AppConfig config)
    {
        var beats = project.Beats;
        var command = new CommitHighwayDragDropCommand(
            new FixedEditingScope(project, arrangement, level),
            new StrictCollisionService(),
            change,
            additional,
            () => ChartSpacingEnforcer.EnforceLevel(level, beats, config),
            null,
            policy,
            p => p.ToString(),
            c => c.Position.ToString(),
            incomingTemplates)
        {
            SyncedHandShapes = config.SyncHandShapeToChordTemplate ? level.HandShapes : null,
            PreserveUnpastedSounds = preserveUnpastedSounds
        };
        return command.BuildAction();
    }
}
