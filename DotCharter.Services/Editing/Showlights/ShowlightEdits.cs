using System.Collections.ObjectModel;
using DotCharter.Services.State;

namespace DotCharter.Services.Editing.Showlights;

/// <summary>
///     The undoable showlight edits the timeline's SHOWLIGHTS row makes: add a cue, delete cues,
///     change a cue's colour. They are built from the same collection actions the Showlights dialog
///     pushes (<see cref="AddElementsAction{T}" />, <see cref="RemoveElementsAction{T}" />, and
///     <see cref="MutateElementsAction{T}" /> for a change in place) on the same
///     <see cref="ChartProject.Showlights" /> list, so the row, the dialog and the 3D preview always
///     show one state. Every method returns null when the edit would change nothing, so no empty
///     undo step is made.
///     <para>
///         One cue per LANE per position, as the dialog keeps it: adding a fog cue where a fog cue
///         already is replaces it, in one undo step.
///     </para>
/// </summary>
public static class ShowlightEdits
{
    /// <summary>The lane <paramref name="light" /> belongs to (an unknown type counts as fog, as the catalogue resolves it).</summary>
    public static ShowlightLane LaneOf(Showlight light) =>
        ShowlightCatalog.TryGetDefinition(light.Type, light.Note, out var definition) ? definition.Lane : ShowlightLane.Fog;

    /// <summary>The cues <paramref name="lane" /> offers, in catalogue order.</summary>
    public static IReadOnlyList<ShowlightDefinition> Options(ShowlightLane lane) => lane switch
    {
        ShowlightLane.Fog => ShowlightCatalog.FogDefinitions,
        ShowlightLane.Beams => ShowlightCatalog.BeamDefinitions,
        _ => ShowlightCatalog.LaserDefinitions
    };

    /// <summary>A new cue of <paramref name="type" /> at <paramref name="at" />; null for an unknown type.</summary>
    public static Showlight? Create(FractionalPosition at, string type) =>
        ShowlightCatalog.TryGetDefinition(type, 0, out var definition) &&
        string.Equals(definition.Type, type, StringComparison.OrdinalIgnoreCase)
            ? new Showlight { Position = at, Type = definition.Type, Note = definition.Note }
            : null;

    /// <summary>
    ///     Adds a <paramref name="type" /> cue at <paramref name="at" />, replacing the cue of the same lane
    ///     already there. Null when that exact cue is already there or the type is unknown.
    /// </summary>
    public static IChartAction? Add(ChartProject project, FractionalPosition at, string type, Action? redraw)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (Create(at, type) is not { } light) return null;
        var lane = LaneOf(light);
        var replaced = project.Showlights.Where(s => s.Position == at && LaneOf(s) == lane).ToList();
        if (replaced.Count == 1 && ShowlightCatalog.NormalizeNote(replaced[0].Type, replaced[0].Note) == light.Note) return null;

        var add = new AddElementsAction<Showlight>(project.Showlights, [light], s => s.Position, redraw);
        if (replaced.Count == 0) return add;
        var remove = new RemoveElementsAction<Showlight>(project.Showlights, replaced, s => s.Position, redraw);
        return new CompositeAction([remove, add]) { LabelKey = "History_EditShowlights" };
    }

    /// <summary>Deletes <paramref name="lights" />; <paramref name="selection" /> drops them too, and gets them back on undo.</summary>
    public static IChartAction? Remove(ChartProject project, IEnumerable<Showlight> lights, ObservableCollection<Showlight>? selection,
        Action? redraw)
    {
        ArgumentNullException.ThrowIfNull(project);
        var present = lights.Where(project.Showlights.Contains).ToList();
        return present.Count == 0
            ? null
            : new RemoveElementsAction<Showlight>(project.Showlights, present, s => s.Position, redraw, selection);
    }

    /// <summary>
    ///     Changes every one of <paramref name="lights" /> in <paramref name="type" />'s lane to that cue (a
    ///     fog colour stays a fog cue: a cue of another lane is left alone). Null when nothing changes.
    /// </summary>
    public static IChartAction? SetType(ChartProject project, IEnumerable<Showlight> lights, string type, Action? redraw)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (Create(FractionalPosition.Zero, type) is not { } cue) return null;
        var lane = LaneOf(cue);
        var targets = lights.Where(s => project.Showlights.Contains(s) && LaneOf(s) == lane &&
                                        ShowlightCatalog.NormalizeNote(s.Type, s.Note) != cue.Note).ToList();
        if (targets.Count == 0) return null;
        var after = targets.Select(s => new Showlight { Position = s.Position, Type = cue.Type, Note = cue.Note });
        return Mutate(project.Showlights, targets, after, redraw);
    }

    /// <summary>One undo step that writes <paramref name="newStates" /> onto <paramref name="targets" /> and keeps the list in time order.</summary>
    internal static IChartAction Mutate(ObservableCollection<Showlight> collection, IReadOnlyList<Showlight> targets,
        IEnumerable<Showlight> newStates, Action? redraw)
    {
        var mutate = new MutateElementsAction<Showlight>(collection, targets, targets.Select(Copy), newStates, (t, s) =>
        {
            t.Position = s.Position;
            t.Type = s.Type;
            t.Note = s.Note;
        }, SameState, s => s.Position, redraw);
        return new CompositeAction([mutate]) { LabelKey = "History_EditShowlights" };
    }

    private static Showlight Copy(Showlight s) => new() { Position = s.Position, Type = s.Type, Note = s.Note };

    private static bool SameState(Showlight a, Showlight b) =>
        a.Position == b.Position && a.Note == b.Note && string.Equals(a.Type, b.Type, StringComparison.Ordinal);
}
