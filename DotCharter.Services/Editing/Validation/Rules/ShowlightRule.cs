namespace DotCharter.Services.Editing.Validation.Rules;

/// <summary>
///     Checks authored Rocksmith showlights for missing lanes, a closing fog change after the audio ends (D12, pointed at the
///     spot where it is missing, naming the colour it must differ from; fixed by <see cref="ShowlightFixes.ClosingFog" />),
///     and show lights placed after the last beat (D130), which a beat-map edit leaves behind.
/// </summary>
public sealed class ShowlightRule : IArrangementRule
{
    public void Validate(ArrangementValidationContext context, ICollection<ArrangementIssue> issues)
    {
        if (context.Project?.Showlights is not { Count: > 0 } showlights) return;

        var beats = context.Beats;
        var songEnd = ShowlightFixes.SongEnd(beats, context.TotalAudioLengthMs);
        var ordered = showlights.OrderBy(light => light.Position)
            .ThenBy(light => ShowlightCatalog.GetSortOrder(light.Type, light.Note)).ToList();
        var firstTimeMs = ordered[0].GetTimeMs(beats);
        var hasBeam = false;
        ShowlightDefinition? firstFog = null;
        ShowlightDefinition? lastInSongFog = null;
        var hasClosingFog = false;

        foreach (var light in ordered)
        {
            if (!ShowlightCatalog.TryGetDefinition(light.Type, light.Note, out var definition)) continue;
            if (definition.Lane == ShowlightLane.Beams) hasBeam = true;
            if (definition.Lane != ShowlightLane.Fog) continue;

            firstFog ??= definition;
            if (light.Position < songEnd)
                lastInSongFog = definition;
            else if (lastInSongFog != null && definition.Note != lastInSongFog.Note)
                hasClosingFog = true;
        }

        if (!hasBeam)
        {
            issues.Add(ArrangementIssues.Make(ArrangementIssueType.ShowlightSequence,
                "Validation_ShowlightsMissingBeam", firstTimeMs));
        }

        if (firstFog == null)
        {
            issues.Add(ArrangementIssues.Make(ArrangementIssueType.ShowlightSequence,
                "Validation_ShowlightsMissingFog", firstTimeMs));
        }
        else if (!hasClosingFog)
        {
            issues.Add(ArrangementIssues.Make(ArrangementIssueType.ShowlightSequence,
                ShowlightFixes.ClosingFogKey, songEnd.GetPositionMs(beats), args: [(lastInSongFog ?? firstFog).DisplayName]));
        }

        if (beats.Count == 0) return;
        var lastBeat = new FractionalPosition(beats.Count - 1);
        var late = ordered.Where(light => light.Position > lastBeat).ToList();
        if (late.Count > 0)
        {
            issues.Add(ArrangementIssues.Make(ArrangementIssueType.ShowlightAfterLastBeat,
                "Validation_ShowlightsAfterLastBeat", late[0].GetTimeMs(beats), args: [late.Count]));
        }
    }
}
