using DotCharter.Services.Editing.Maintenance;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Editing.Tempo;
using DotCharter.Services.Export.Rocksmith;
using DotCharter.Services.State;

namespace DotCharter.Services.Editing.Validation;

/// <summary>
///     The D12 repair: a fog change at the end of the audio, where the finding points, in a colour different from the last
///     fog before it, so Rocksmith shows that last colour correctly. One undo step (<see cref="SetShowlightsAction" />). When
///     the audio ends after the last beat, the same step first adds whole measures at the end until the beat map covers the
///     audio's end, as Tempo map ▸ Add measures does, so the new fog does not sit past the last beat (D130).
/// </summary>
public static class ShowlightFixes
{
    /// <summary>The message key of the missing closing fog finding.</summary>
    public const string ClosingFogKey = "Validation_ShowlightsClosingFog";

    /// <summary>The added fog and its colour name.</summary>
    public sealed record ClosingFogFix(IChartAction Action, string Colour);

    /// <summary>Where the song ends for the show lights: the end of the audio, or the last beat when there is no audio.</summary>
    public static FractionalPosition SongEnd(IList<BeatMarker> beats, double? audioLengthMs) => audioLengthMs is { } length
        ? TimelineMath.PositionFromMs(length, beats)
        : new FractionalPosition(Math.Max(0, beats.Count - 1));

    /// <summary>
    ///     The closing fog for a D12 finding: at the finding's spot (the end of the audio), in the first fog colour of the song
    ///     when that differs from the last fog before the spot, else the first catalogue colour that does. Null for any other
    ///     finding. When the spot lies after the last beat, the fix also adds measures at the end to cover it; null then when
    ///     the beat map is locked.
    /// </summary>
    public static ClosingFogFix? ClosingFog(ArrangementIssue? issue, ChartProject? project)
    {
        if (issue is not { Type: ArrangementIssueType.ShowlightSequence, MessageKey: ClosingFogKey, TimeMs: { } timeMs }
            || project is not { Beats.Count: > 0 })
        {
            return null;
        }

        var beats = project.Beats;
        var spot = TimelineMath.PositionFromMs(timeMs, beats);
        var pastLastBeat = spot > new FractionalPosition(beats.Count - 1);
        if (pastLastBeat && project.IsBeatMapLocked) return null;
        var fogs = project.Showlights
            .Select(light => ShowlightCatalog.TryGetDefinition(light.Type, light.Note, out var definition) ? (light, definition) : default)
            .Where(pair => pair.definition is { Lane: ShowlightLane.Fog })
            .OrderBy(pair => pair.light.Position).ToList();
        if (fogs.Count == 0) return null;
        var before = fogs.LastOrDefault(pair => pair.light.Position < spot).definition ?? fogs[0].definition;
        var colour = fogs[0].definition.Note != before.Note
            ? fogs[0].definition
            : ShowlightCatalog.FogDefinitions.First(fog => fog.Note != before.Note);
        if (!pastLastBeat)
        {
            var added = new Showlight { Type = colour.Type, Note = colour.Note, Position = spot };
            return new ClosingFogFix(new SetShowlightsAction(project, [.. project.Showlights, added]), colour.DisplayName);
        }

        var after = ChartProjectCloner.Clone(project, retainIdentities: true);
        if (CoverWithMeasures(after, timeMs) is not { } covered) return null;
        after.Showlights.Add(new Showlight { Type = colour.Type, Note = colour.Note, Position = covered });
        return new ClosingFogFix(TempoMapStepPlan.Snapshot(project, after, 1).Action!, colour.DisplayName);
    }

    /// <summary>The D130 repair: whole measures added at the end, at the last tempo, until the beat map reaches the last show light. One undo step; null for any other finding, when no light sits past the last beat, or when the beat map is locked.</summary>
    public static IChartAction? ExtendBeatMap(ArrangementIssue? issue, ChartProject? project)
    {
        if (issue is not { Type: ArrangementIssueType.ShowlightAfterLastBeat }
            || project is not { Beats.Count: > 0, IsBeatMapLocked: false, Showlights.Count: > 0 })
        {
            return null;
        }

        var lastMs = project.Showlights.Max(light => light.GetTimeMs(project.Beats));
        var after = ChartProjectCloner.Clone(project, retainIdentities: true);
        return CoverWithMeasures(after, lastMs) is null || after.Beats.Count == project.Beats.Count
            ? null
            : TempoMapStepPlan.Snapshot(project, after, 1).Action;
    }

    /// <summary>The D130 repair run IN PLACE on a project the caller owns (Fix all): measures are added until the beat map reaches the last show light. The number of beats added; 0 when nothing sits past the last beat or the beat map is locked.</summary>
    public static int ExtendBeatMapInPlace(ChartProject project)
    {
        if (project is not { Beats.Count: > 0, IsBeatMapLocked: false, Showlights.Count: > 0 }) return 0;
        var before = project.Beats.Count;
        CoverWithMeasures(project, project.Showlights.Max(light => light.GetTimeMs(project.Beats)));
        return project.Beats.Count - before;
    }

    /// <summary>The generated show lights as one undo step, and how many beats were added at the end (see <see cref="Generate" />).</summary>
    public sealed record GeneratedShowlights(IChartAction Action, int Count, int AddedBeats);

    /// <summary>
    ///     The default show lights for <paramref name="project" /> (null when none can be made). The closing fog sits at the
    ///     end of the audio, so when the beat map ends before it (and is not locked) the same step first adds measures at the
    ///     end, as Tempo map ▸ Add measures does; otherwise D12 and D130 could not both hold.
    /// </summary>
    public static GeneratedShowlights? Generate(ChartProject project, double songLengthMs)
    {
        var lights = RsDefaultShowlights.For(project, songLengthMs);
        if (lights.Count == 0) return null;
        var plain = new GeneratedShowlights(new SetShowlightsAction(project, lights), lights.Count, 0);
        if (songLengthMs <= 0 || project.IsBeatMapLocked || project.Beats.Count == 0 || project.Beats[^1].Time >= songLengthMs) return plain;

        var after = ChartProjectCloner.Clone(project, retainIdentities: true);
        if (CoverWithMeasures(after, songLengthMs) is null) return plain;
        var extended = RsDefaultShowlights.For(after, songLengthMs);
        after.Showlights.Clear();
        foreach (var light in extended) after.Showlights.Add(light);
        return new GeneratedShowlights(TempoMapStepPlan.Snapshot(project, after, 1).Action!, extended.Count, after.Beats.Count - project.Beats.Count);
    }

    // Adds whole measures at the end of the copy's beat map until its last beat reaches timeMs; that time's position on the
    // longer grid, or null when a thousand measures are not enough.
    private static FractionalPosition? CoverWithMeasures(ChartProject project, double timeMs)
    {
        const int maxMeasures = 1000;
        for (var i = 0; i < maxMeasures; i++)
        {
            var spot = TimelineMath.PositionFromMs(timeMs, project.Beats);
            if (spot <= new FractionalPosition(project.Beats.Count - 1)) return spot;
            TempoMapBeats.AppendMeasures(project, 1);
        }

        return null;
    }
}
