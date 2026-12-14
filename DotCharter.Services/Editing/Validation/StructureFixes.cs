using DotCharter.Services.Editing.Structure;
using DotCharter.Services.State;

namespace DotCharter.Services.Editing.Validation;

/// <summary>
///     The Issues-tab fixes that edit the chart's phrase and section markers, each one undo step on the live arrangement
///     (<see cref="MechanicalFixes" /> asks here):
///     <list type="bullet">
///         <item>I26, no END phrase: an END phrase on the first beat after everything stops sounding, the spot the export
///         already writes one at (<see cref="StructureGenerator.Plan" />). A marker already there with no phrase of its own
///         takes it; one that already names another phrase gets no fix.</item>
///         <item>D84, a silent stretch split into several noguitar sections: the later section's name is cleared, so the
///         first noguitar section covers the stretch. Its phrase stays; a marker left with nothing on it is removed.</item>
///         <item>D119, a section that plays nothing and is not called noguitar: the section is renamed noguitar. Its phrase
///         keeps its name.</item>
///     </list>
/// </summary>
public static class StructureFixes
{
    private const string NoGuitar = "noguitar";
    private const string End = "END";

    /// <summary>The fix of <paramref name="issue" /> when it is one of the findings above, or null.</summary>
    public static IChartAction? For(Arrangement arrangement, ArrangementIssue issue, IList<BeatMarker> beats)
    {
        ArgumentNullException.ThrowIfNull(arrangement);
        ArgumentNullException.ThrowIfNull(issue);
        ArgumentNullException.ThrowIfNull(beats);
        return issue.Type switch
        {
            ArrangementIssueType.NoEndPhrase => AddEndPhrase(arrangement, beats),
            ArrangementIssueType.NoGuitarSectionSplit => ClearSplitSection(arrangement, issue, beats),
            ArrangementIssueType.RuleEmptySectionNotNoguitar => NameSectionNoGuitar(arrangement, issue, beats),
            _ => null
        };
    }

    private static IChartAction? AddEndPhrase(Arrangement arrangement, IList<BeatMarker> beats)
    {
        if (StructureGenerator.Plan(arrangement, beats).EndPhrase is not { } at) return null;
        var existing = arrangement.EventPoints.FirstOrDefault(p => p.Position == at);
        if (existing == null) return new AddEventPointsAction(arrangement.EventPoints, [new EventPoint { Position = at, Phrase = End }]);
        if (!string.IsNullOrWhiteSpace(existing.Phrase)) return null;
        var named = Snapshot(existing);
        named.Phrase = End;
        return new MutateEventPointsAction(arrangement.EventPoints, [existing], [Snapshot(existing)], [named]);
    }

    private static IChartAction? ClearSplitSection(Arrangement arrangement, ArrangementIssue issue, IList<BeatMarker> beats)
    {
        if (SectionAt(arrangement, issue, beats, IsNoGuitar) is not { } marker) return null;
        if (string.IsNullOrWhiteSpace(marker.Phrase) && string.IsNullOrWhiteSpace(marker.Events))
            return new RemoveEventPointsAction(arrangement.EventPoints, [marker]);
        var cleared = Snapshot(marker);
        cleared.Section = "";
        return new MutateEventPointsAction(arrangement.EventPoints, [marker], [Snapshot(marker)], [cleared]);
    }

    private static IChartAction? NameSectionNoGuitar(Arrangement arrangement, ArrangementIssue issue, IList<BeatMarker> beats)
    {
        if (SectionAt(arrangement, issue, beats, name => !IsNoGuitar(name)) is not { } marker) return null;
        var renamed = Snapshot(marker);
        renamed.Section = NoGuitar;
        return new MutateEventPointsAction(arrangement.EventPoints, [marker], [Snapshot(marker)], [renamed]);
    }

    // The first section marker at the finding's time whose name passes `match`, as the rules read sections.
    private static EventPoint? SectionAt(Arrangement arrangement, ArrangementIssue issue, IList<BeatMarker> beats, Func<string, bool> match) =>
        issue.TimeMs is not { } ms
            ? null
            : arrangement.EventPoints.Where(p => !string.IsNullOrWhiteSpace(p.Section) && ValidationTimeMatch.Coincide(p.GetTimeMs(beats), ms))
                .OrderBy(p => p.Position).FirstOrDefault(p => match(p.Section));

    private static bool IsNoGuitar(string? section) => string.Equals(section?.Trim(), NoGuitar, StringComparison.OrdinalIgnoreCase);

    // Only what MutateEventPointsAction transfers; events and status stay on the live marker.
    private static EventPoint Snapshot(EventPoint source) => new() { Position = source.Position, Phrase = source.Phrase, Section = source.Section };
}
