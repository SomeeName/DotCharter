using System.Collections.ObjectModel;
using DotCharter.Services.Editing.Tones;
using DotCharter.Services.State;
using EventPoint = DotCharter.Core.Domain.Events.EventPoint;

namespace DotCharter.Services.Editing.Events;

/// <summary>
///     The edits of ONE place on the Song area's lists: a section, a tone change or a phrase where it starts. A section
///     and a tone change are moments of the song, so an edit reaches every arrangement that has that name at that time
///     (the Song tab lists them once); a phrase belongs to its arrangement. Each returns one action not run yet (one
///     undo step), or null when it would change nothing.
/// </summary>
public static class SongPlaceEdits
{
    /// <summary>The place's time in ms matches <paramref name="position" /> (the Song tab rounds times to 0.1 ms).</summary>
    public static bool IsAt(FractionalPosition position, IList<BeatMarker> beats, double timeMs) =>
        Math.Abs(position.GetPositionMs(beats) - timeMs) < 0.5;

    /// <summary>A section name no arrangement uses yet: "section", then "section2", "section3"…</summary>
    public static string NewSectionName(ChartProject project)
    {
        ArgumentNullException.ThrowIfNull(project);
        var used = project.Arrangements.SelectMany(a => a.EventPoints).Select(e => e.Section).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!used.Contains("section")) return "section";
        var n = 2;
        while (used.Contains("section" + n)) n++;
        return "section" + n;
    }

    /// <summary>A section named <paramref name="name" /> at <paramref name="at" /> in every arrangement; a marker there keeps its phrase.</summary>
    public static IChartAction? AddSection(ChartProject project, FractionalPosition at, string name)
    {
        ArgumentNullException.ThrowIfNull(project);
        var parts = project.Arrangements
            .Select(a => SectionMarkerEdits.Stamp(a.EventPoints, at, name, a.EventPoints.FirstOrDefault(e => e.Position.Equals(at))?.Phrase ?? ""))
            .OfType<IChartAction>().ToList();
        return Composite(parts, "History_AddEventPoints");
    }

    /// <summary>
    ///     The section <paramref name="name" /> at <paramref name="fromMs" /> moved to <paramref name="to" /> in every
    ///     arrangement: it leaves its marker (which goes, or keeps its phrase) and lands on the marker at the target (which
    ///     keeps its phrase) or a new one. Null when nothing is there or the target is the same place.
    /// </summary>
    public static IChartAction? MoveSection(ChartProject project, string name, double fromMs, FractionalPosition to)
    {
        ArgumentNullException.ThrowIfNull(project);
        var parts = new List<IChartAction>();
        foreach (var arrangement in project.Arrangements)
        {
            var points = arrangement.EventPoints;
            var from = points.FirstOrDefault(e => e.Section == name && IsAt(e.Position, project.Beats, fromMs));
            if (from is null || from.Position.Equals(to)) continue;
            parts.Add(Leave(points, from, e => e.Section = "", e => e.Phrase));
            var target = points.FirstOrDefault(e => e.Position.Equals(to));
            parts.Add(target is null
                ? new AddEventPointsAction(points, [new EventPoint { Position = to, Section = name, Phrase = "", Status = from.Status, Events = from.Events }])
                : Replace(points, target, name, target.Phrase ?? ""));
        }

        return Composite(parts, "History_MoveSection");
    }

    /// <summary>The section <paramref name="name" /> taken off the one place at <paramref name="atMs" />, in every arrangement.</summary>
    public static IChartAction? DeleteSectionPlace(ChartProject project, string name, double atMs)
    {
        ArgumentNullException.ThrowIfNull(project);
        var parts = project.Arrangements
            .Select(a => (a, point: a.EventPoints.FirstOrDefault(e => e.Section == name && IsAt(e.Position, project.Beats, atMs))))
            .Where(p => p.point is not null)
            .Select(p => Leave(p.a.EventPoints, p.point!, e => e.Section = "", e => e.Phrase)).ToList();
        return Composite(parts, "History_RemoveEventPoints");
    }

    /// <summary>The tone changes to <paramref name="tone" /> at <paramref name="atMs" />, in every arrangement.</summary>
    public static IReadOnlyList<(Arrangement Arrangement, ToneChange Change)> ToneChangesAt(ChartProject project, string tone, double atMs)
    {
        ArgumentNullException.ThrowIfNull(project);
        return
        [
            .. project.Arrangements.SelectMany(a => a.ToneChanges
                .Where(c => string.Equals(c.ToneName?.Trim(), tone, StringComparison.OrdinalIgnoreCase) && IsAt(c.Position, project.Beats, atMs))
                .Select(c => (a, c)))
        ];
    }

    /// <summary>A change to <paramref name="tone" /> at <paramref name="at" /> in <paramref name="arrangement" />; null when one is already there.</summary>
    public static IChartAction? AddToneChange(Arrangement arrangement, FractionalPosition at, string tone)
    {
        ArgumentNullException.ThrowIfNull(arrangement);
        if (arrangement.ToneChanges.Any(c => c.Position.Equals(at))) return null;
        return new AddToneChangesAction(arrangement.ToneChanges, [new ToneChange { Position = at, ToneName = tone }]);
    }

    /// <summary>The changes to <paramref name="tone" /> at <paramref name="fromMs" /> moved to <paramref name="to" />; an arrangement with a change already there keeps its own.</summary>
    public static IChartAction? MoveToneChange(ChartProject project, string tone, double fromMs, FractionalPosition to)
    {
        var parts = new List<IChartAction>();
        foreach (var (arrangement, change) in ToneChangesAt(project, tone, fromMs))
        {
            if (change.Position.Equals(to) || arrangement.ToneChanges.Any(c => c.Position.Equals(to))) continue;
            parts.Add(new RemoveToneChangesAction(arrangement.ToneChanges, [change]));
            parts.Add(new AddToneChangesAction(arrangement.ToneChanges, [new ToneChange { Position = to, ToneName = change.ToneName }]));
        }

        return Composite(parts, "History_MoveToneChange");
    }

    /// <summary>The changes to <paramref name="tone" /> at <paramref name="atMs" /> deleted, in every arrangement.</summary>
    public static IChartAction? DeleteToneChange(ChartProject project, string tone, double atMs) =>
        Composite([.. ToneChangesAt(project, tone, atMs).GroupBy(p => p.Arrangement)
            .Select(g => (IChartAction)new RemoveToneChangesAction(g.Key.ToneChanges, g.Select(p => p.Change)))], "History_RemoveToneChanges");

    /// <summary>The changes to <paramref name="tone" /> at <paramref name="atMs" /> switched to <paramref name="newTone" />.</summary>
    public static IChartAction? SwitchToneChange(ChartProject project, string tone, double atMs, string newTone)
    {
        var action = new RetargetToneChangesAction(ToneChangesAt(project, tone, atMs).Select(p => p.Change), newTone);
        return action.HasEffect ? action : null;
    }

    /// <summary>
    ///     The phrase <paramref name="name" /> at <paramref name="fromMs" /> moved to <paramref name="to" /> in
    ///     <paramref name="arrangement" />, in whichever phrase store holds it: a marker leaves its spot (which goes, or
    ///     keeps its section) and lands on the target's marker (which keeps its section) or a new one; an imported
    ///     iteration moves with its place in the list.
    /// </summary>
    public static IChartAction? MovePhrase(Arrangement arrangement, IList<BeatMarker> beats, string name, double fromMs, FractionalPosition to)
    {
        ArgumentNullException.ThrowIfNull(arrangement);
        var parts = new List<IChartAction>();
        var points = arrangement.EventPoints;
        if (points.FirstOrDefault(e => e.Phrase == name && IsAt(e.Position, beats, fromMs)) is { } from && !from.Position.Equals(to))
        {
            parts.Add(Leave(points, from, e => e.Phrase = "", e => e.Section));
            var target = points.FirstOrDefault(e => e.Position.Equals(to));
            parts.Add(target is null
                ? new AddEventPointsAction(points, [new EventPoint { Position = to, Section = "", Phrase = name, Status = from.Status, Events = from.Events }])
                : Replace(points, target, target.Section ?? "", name));
        }

        var id = arrangement.Phrases.IndexOf(name);
        if (id >= 0 && arrangement.PhraseIterations.FirstOrDefault(i => i.PhraseId == id && IsAt(i.Position, beats, fromMs)) is { } iteration
                    && !iteration.Position.Equals(to))
        {
            parts.Add(new MovePhraseIterationAction(arrangement.PhraseIterations, iteration, to));
        }

        return Composite(parts, "History_MovePhrase");
    }

    /// <summary>
    ///     A marker giving up a section or a phrase: it goes when the other field (<paramref name="other" />) is empty,
    ///     else that field is cleared on a replacement (history holds markers by reference).
    /// </summary>
    private static IChartAction Leave(ObservableCollection<EventPoint> points, EventPoint point, Action<EventPoint> clear,
        Func<EventPoint, string?> other)
    {
        if (string.IsNullOrEmpty(other(point))) return new RemoveEventPointsAction(points, [point]);
        var replacement = new EventPoint { Position = point.Position, Section = point.Section, Phrase = point.Phrase, Status = point.Status, Events = point.Events };
        clear(replacement);
        return new CompositeAction([new RemoveEventPointsAction(points, [point]), new AddEventPointsAction(points, [replacement])]);
    }

    private static CompositeAction Replace(ObservableCollection<EventPoint> points, EventPoint target, string section, string phrase) =>
        new([
            new RemoveEventPointsAction(points, [target]),
            new AddEventPointsAction(points, [new EventPoint { Position = target.Position, Section = section, Phrase = phrase, Status = target.Status, Events = target.Events }])
        ]);

    private static CompositeAction? Composite(List<IChartAction> parts, string label)
    {
        if (parts.Count == 0) return null;
        var action = new CompositeAction(parts) { LabelKey = label };
        return action.HasEffect ? action : null;
    }
}

/// <summary>Moves one imported phrase iteration to a new position and keeps the list in time order; undo puts it back.</summary>
public sealed class MovePhraseIterationAction(ObservableCollection<PhraseIteration> iterations, PhraseIteration iteration, FractionalPosition to)
    : IChartAction, ILinkPolicyAction
{
    private readonly FractionalPosition _from = iteration.Position;
    private int _oldIndex = -1;

    /// <summary>Phrase iterations are arrangement-wide, not linked-measure content.</summary>
    public LinkPolicy LinkPolicy => LinkPolicy.Retain;

    public bool HasEffect => _from != to;

    public void Execute()
    {
        _oldIndex = iterations.IndexOf(iteration);
        iterations.Remove(iteration);
        iteration.Position = to;
        var index = 0;
        while (index < iterations.Count && iterations[index].Position.CompareTo(to) <= 0) index++;
        iterations.Insert(index, iteration);
    }

    public void Undo()
    {
        iterations.Remove(iteration);
        iteration.Position = _from;
        iterations.Insert(Math.Clamp(_oldIndex, 0, iterations.Count), iteration);
    }
}
