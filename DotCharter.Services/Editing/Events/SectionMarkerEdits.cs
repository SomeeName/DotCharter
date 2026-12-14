using System.Collections.ObjectModel;
using DotCharter.Services.State;
using EventPoint = DotCharter.Core.Domain.Events.EventPoint;

namespace DotCharter.Services.Editing.Events;

/// <summary>
///     The section-marker edits the editor and a chart-steps proposal share: Stamp section (the last marker dropped
///     again at a beat) and the Song tab's rename and delete of a section group. Each returns the action not run yet,
///     or null when it would change nothing.
/// </summary>
public static class SectionMarkerEdits
{
    /// <summary>
    ///     Puts the marker <paramref name="section" /> / <paramref name="phrase" /> at <paramref name="position" />: a new
    ///     marker, or a replacement of the one there (never an edit in place, history holds markers by reference). Null when
    ///     the marker there already says exactly that.
    /// </summary>
    public static IChartAction? Stamp(ObservableCollection<EventPoint> eventPoints, FractionalPosition position, string section,
        string phrase)
    {
        ArgumentNullException.ThrowIfNull(eventPoints);
        var existing = eventPoints.FirstOrDefault(ep => ep.Position.Equals(position));
        if (existing == null)
            return new AddEventPointsAction(eventPoints, [new EventPoint { Position = position, Section = section, Phrase = phrase }]);

        if (string.Equals(existing.Section, section, StringComparison.Ordinal) &&
            string.Equals(existing.Phrase, phrase, StringComparison.Ordinal))
        {
            return null;
        }

        var replacement = new EventPoint
        {
            Position = existing.Position,
            Section = section,
            Phrase = phrase,
            Status = existing.Status,
            Events = existing.Events
        };
        return new CompositeAction(new List<IChartAction>
        {
            new RemoveEventPointsAction(eventPoints, [existing]),
            new AddEventPointsAction(eventPoints, [replacement])
        });
    }

    /// <summary>Every marker of every arrangement named <paramref name="oldName" /> renamed to <paramref name="newName" />; null when none is.</summary>
    public static IChartAction? Rename(ChartProject project, string oldName, string newName)
    {
        ArgumentNullException.ThrowIfNull(project);
        var events = project.Arrangements.SelectMany(a => a.EventPoints).Where(e => e.Section == oldName).ToList();
        var action = new RenameStringFieldAction<EventPoint>(events, (e, v) => e.Section = v, oldName, newName);
        return action.HasEffect ? action : null;
    }

    /// <summary>
    ///     The section <paramref name="name" /> taken off every arrangement: a marker whose only payload is the section
    ///     goes, one that also carries a phrase keeps it. Null when no marker names it.
    /// </summary>
    public static IChartAction? Delete(ChartProject project, string name)
    {
        ArgumentNullException.ThrowIfNull(project);
        var parts = new List<IChartAction>();
        foreach (var arrangement in project.Arrangements)
        {
            var remove = arrangement.EventPoints.Where(ev => ev.Section == name && string.IsNullOrEmpty(ev.Phrase)).ToList();
            var clear = arrangement.EventPoints.Where(ev => ev.Section == name && !string.IsNullOrEmpty(ev.Phrase)).ToList();
            if (remove.Count > 0) parts.Add(new RemoveEventPointsAction(arrangement.EventPoints, remove));
            if (clear.Count > 0)
                parts.Add(new RenameStringFieldAction<EventPoint>(clear, (e, v) => e.Section = v, name, string.Empty));
        }

        var action = new CompositeAction(parts) { LabelKey = "History_Delete" };
        return action.HasEffect ? action : null;
    }
}
