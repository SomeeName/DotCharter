using DotCharter.Services.Editing.Events;
using DotCharter.Services.State;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>
///     What the four event steps share: the arrangement, the marker at a beat, the codes, and the replacement the Event
///     dialog writes (the marker removed and a whole new one added, so history never holds a marker edited behind its back,
///     <see cref="EventMarkerEdit" />).
/// </summary>
internal static class EventStepPlan
{
    /// <summary>The arrangement, or the refusal.</summary>
    public static Arrangement? Resolve(ChartProject project, ChartArrangementTarget target, out ChartOperationStepPlan? refusal)
    {
        var arrangement = target.Resolve(project);
        refusal = arrangement is null
            ? ChartOperationStepPlan.Refused(Codes.UnknownArrangement, $"there is no arrangement {target.Index} named \"{target.Name}\"")
            : null;
        return arrangement;
    }

    /// <summary>A whole beat of the beat map, or the refusal: markers are authored on the grid.</summary>
    public static ChartOperationStepPlan? CheckPosition(ChartProject project, FractionalPosition position) =>
        position.Fraction == Fraction.Zero && position.BeatId >= 0 && position.BeatId < project.Beats.Count
            ? null
            : ChartOperationStepPlan.Refused(Codes.OffGrid, "an event sits on a beat of the song's beat map");

    /// <summary>The first code the Event dialog does not offer, or null; <paramref name="allowed" /> also lets the marker's own pass.</summary>
    public static ChartOperationStepPlan? CheckCodes(IReadOnlyList<string> codes, IReadOnlyList<string>? allowed = null)
    {
        var unknown = codes.FirstOrDefault(c => !RsEventCatalog.IsKnown(c) && allowed?.Contains(c, StringComparer.Ordinal) != true);
        return unknown is null
            ? null
            : ChartOperationStepPlan.Refused(Codes.UnknownEvent,
                $"\"{unknown}\" is not an event code the Event dialog offers ({string.Join(", ", RsEventCatalog.Events.Select(e => e.Code))})");
    }

    /// <summary>The marker at <paramref name="position" />, or null.</summary>
    public static EventPoint? At(Arrangement arrangement, FractionalPosition position) =>
        arrangement.EventPoints.FirstOrDefault(e => e.Position == position);

    /// <summary>The stored codes for a marker whose known codes are <paramref name="selected" />: the dialog's order, foreign codes last.</summary>
    public static string Compose(string? existing, IEnumerable<string> selected)
    {
        var chosen = selected.ToHashSet(StringComparer.Ordinal);
        return RsEventCatalog.Join([
            .. RsEventCatalog.Events.Select(e => e.Code).Where(chosen.Contains),
            .. RsEventCatalog.Parse(existing).Where(c => !RsEventCatalog.IsKnown(c))
        ]);
    }

    /// <summary>
    ///     Writes <paramref name="events" /> onto the marker at <paramref name="position" />: a new marker, a replacement, or
    ///     the marker removed when nothing is left on it. Null when that changes nothing.
    /// </summary>
    public static ChartOperationStepPlan Write(Arrangement arrangement, FractionalPosition position, EventPoint? existing, string events)
    {
        if (existing is not null && existing.Events == events)
            return ChartOperationStepPlan.Refused(Codes.NoChange, "the marker already has these event codes");
        if (existing is null && events.Length == 0)
            return ChartOperationStepPlan.Refused(Codes.NoChange, "there is no marker and no code to add");

        var actions = new List<IChartAction>();
        if (existing is not null) actions.Add(new RemoveEventPointsAction(arrangement.EventPoints, [existing]));
        if (existing is null || events.Length > 0 || existing.Section.Length > 0 || existing.Phrase.Length > 0)
        {
            actions.Add(new AddEventPointsAction(arrangement.EventPoints,
            [
                new EventPoint
                {
                    Position = position,
                    Section = existing?.Section ?? "",
                    Phrase = existing?.Phrase ?? "",
                    Status = existing?.Status ?? SectionStatus.None,
                    Events = events
                }
            ]));
        }

        return new ChartOperationStepPlan(new CompositeAction(actions), 1, null);
    }
}

/// <summary>The <see cref="AddEventStep" /> on the allow-list: the Event dialog's tick boxes, over its own replacement actions.</summary>
internal sealed class AddEventStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(AddEventStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var add = (AddEventStep)step;
        if (EventStepPlan.Resolve(project, add.Arrangement, out var refusal) is not { } arrangement) return refusal!;
        if (EventStepPlan.CheckPosition(project, add.At) is { } off) return off;
        if (add.Codes.Count == 0) return ChartOperationStepPlan.Refused(Codes.NoChange, "the step names no event code");
        if (EventStepPlan.CheckCodes(add.Codes) is { } unknown) return unknown;

        var existing = EventStepPlan.At(arrangement, add.At);
        var selected = RsEventCatalog.Parse(existing?.Events).Concat(add.Codes).ToList();
        return EventStepPlan.Write(arrangement, add.At, existing, EventStepPlan.Compose(existing?.Events, selected));
    }
}

/// <summary>The <see cref="EditEventStep" /> on the allow-list.</summary>
internal sealed class EditEventStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(EditEventStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var edit = (EditEventStep)step;
        if (EventStepPlan.Resolve(project, edit.Arrangement, out var refusal) is not { } arrangement) return refusal!;
        if (EventStepPlan.CheckPosition(project, edit.At) is { } off) return off;
        if (EventStepPlan.CheckCodes(edit.Codes) is { } unknown) return unknown;
        if (EventStepPlan.At(arrangement, edit.At) is not { } existing)
            return ChartOperationStepPlan.Refused(Codes.UnknownMarker, "there is no marker at that beat; add one with add-event");

        return EventStepPlan.Write(arrangement, edit.At, existing, EventStepPlan.Compose(existing.Events, edit.Codes));
    }
}

/// <summary>The <see cref="MoveEventStep" /> on the allow-list: the drag's own <see cref="MutateEventPointsAction" />.</summary>
internal sealed class MoveEventStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(MoveEventStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var move = (MoveEventStep)step;
        if (EventStepPlan.Resolve(project, move.Arrangement, out var refusal) is not { } arrangement) return refusal!;
        if (EventStepPlan.CheckPosition(project, move.At) is { } off) return off;
        if (EventStepPlan.CheckPosition(project, move.To) is { } offTo) return offTo;
        if (EventStepPlan.At(arrangement, move.At) is not { } marker)
            return ChartOperationStepPlan.Refused(Codes.UnknownMarker, "there is no marker at that beat");
        if (move.To == move.At) return ChartOperationStepPlan.Refused(Codes.NoChange, "the marker is already there");
        if (marker.Section.Length > 0 && !project.Beats[move.To.BeatId].IsMeasure)
            return ChartOperationStepPlan.Refused(Codes.OffGrid, "a section starts on a bar line");
        if (EventStepPlan.At(arrangement, move.To) is not null)
            return ChartOperationStepPlan.Refused(Codes.Conflict, "there is already a marker at the beat it would move to");

        var old = Copy(marker, marker.Position);
        var moved = Copy(marker, move.To);
        return new ChartOperationStepPlan(new MutateEventPointsAction(arrangement.EventPoints, [marker], [old], [moved]), 1, null);
    }

    private static EventPoint Copy(EventPoint source, FractionalPosition position) =>
        new() { Position = position, Section = source.Section, Phrase = source.Phrase, Status = source.Status, Events = source.Events };
}

/// <summary>The <see cref="RemoveEventStep" /> on the allow-list.</summary>
internal sealed class RemoveEventStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(RemoveEventStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var remove = (RemoveEventStep)step;
        if (EventStepPlan.Resolve(project, remove.Arrangement, out var refusal) is not { } arrangement) return refusal!;
        if (EventStepPlan.CheckPosition(project, remove.At) is { } off) return off;
        if (EventStepPlan.At(arrangement, remove.At) is not { } existing)
            return ChartOperationStepPlan.Refused(Codes.UnknownMarker, "there is no marker at that beat");

        var codes = RsEventCatalog.Parse(existing.Events);
        if (remove.Codes is { } named)
        {
            if (EventStepPlan.CheckCodes(named, codes) is { } unknown) return unknown;
            var left = codes.Where(c => !named.Contains(c, StringComparer.Ordinal));
            return EventStepPlan.Write(arrangement, remove.At, existing, RsEventCatalog.Join(left));
        }

        return EventStepPlan.Write(arrangement, remove.At, existing, "");
    }
}
