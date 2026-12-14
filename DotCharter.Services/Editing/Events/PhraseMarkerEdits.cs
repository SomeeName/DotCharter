using System.Collections.ObjectModel;
using System.Globalization;
using DotCharter.Services.State;
using EventPoint = DotCharter.Core.Domain.Events.EventPoint;

namespace DotCharter.Services.Editing.Events;

/// <summary>
///     What Place phrase found at a spot: the phrase marker already there (<see cref="Existing" />, nothing to write),
///     or the edit that puts the new phrase <see cref="Name" /> there (<see cref="Action" />, not run yet).
/// </summary>
public sealed record PhrasePlacement(FractionalPosition Position, string Name, EventPoint? Existing, IChartAction? Action);

/// <summary>
///     The Place phrase dialog (EOF's "Place RS Phrase", Shift+P): a phrase at the playhead snapped to the grid, named
///     automatically unless the charter types a name, one per spot. A marker on that spot that has a section but no
///     phrase gets the phrase added and keeps its section. Edits go through <see cref="SectionMarkerEdits.Stamp" />, which replaces a marker instead of editing
///     it in place, because history holds markers by reference.
/// </summary>
public static class PhraseMarkerEdits
{
    /// <summary>The next automatic phrase name: "p" and one more than the highest "pN" already used (p1 when none is).</summary>
    public static string NextAutoName(IEnumerable<EventPoint> eventPoints)
    {
        ArgumentNullException.ThrowIfNull(eventPoints);
        var highest = 0;
        foreach (var point in eventPoints)
        {
            var name = point.Phrase;
            if (name is not { Length: > 1 } || name[0] != 'p') continue;
            if (int.TryParse(name.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var n)) highest = Math.Max(highest, n);
        }

        return "p" + (highest + 1).ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    ///     Place phrase at <paramref name="position" />: the phrase marker already there, or a new phrase named
    ///     <paramref name="name" /> (the next automatic name when null). A marker there that carries only a section keeps
    ///     its section, status and events and gains the phrase.
    /// </summary>
    public static PhrasePlacement Place(ObservableCollection<EventPoint> eventPoints, FractionalPosition position, string? name = null)
    {
        ArgumentNullException.ThrowIfNull(eventPoints);
        var existing = eventPoints.FirstOrDefault(ep => ep.Position.Equals(position));
        if (existing is { Phrase.Length: > 0 }) return new PhrasePlacement(position, existing.Phrase, existing, null);

        name ??= NextAutoName(eventPoints);
        return new PhrasePlacement(position, name, null, SectionMarkerEdits.Stamp(eventPoints, position, existing?.Section ?? "", name));
    }

    /// <summary>
    ///     The phrase of the marker at <paramref name="position" /> renamed to <paramref name="name" />, its section and
    ///     events kept. Null when no marker is there or it already has that name.
    /// </summary>
    public static IChartAction? Rename(ObservableCollection<EventPoint> eventPoints, FractionalPosition position, string name)
    {
        ArgumentNullException.ThrowIfNull(eventPoints);
        var existing = eventPoints.FirstOrDefault(ep => ep.Position.Equals(position));
        return existing == null ? null : SectionMarkerEdits.Stamp(eventPoints, position, existing.Section ?? "", name);
    }
}
