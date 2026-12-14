using System.Globalization;
using DotCharter.Services.Editing.Maintenance;
using DotCharter.Services.Export.Audio;
using DotCharter.Services.Export.Rocksmith;
using DotCharter.Services.State;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Services.Editing.Proposals;

/// <summary>The <see cref="GenerateShowlightsStep" /> on the allow-list: the export fix's own entry (<see cref="RsDefaultShowlights" />, <see cref="SetShowlightsAction" />).</summary>
internal sealed class GenerateShowlightsStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(GenerateShowlightsStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var generate = (GenerateShowlightsStep)step;
        if (project.Showlights.Count > 0 && !generate.Overwrite)
            return ChartOperationStepPlan.Refused(Codes.Conflict, "the project already has show lights; set overwrite to replace them");
        if (project.Beats.Count == 0)
            return ChartOperationStepPlan.Refused(Codes.NoChange, "the chart has no beats to put show lights on");
        return ShowlightFixes.Generate(project, generate.SongLengthMs) is not { } generated
            ? ChartOperationStepPlan.Refused(Codes.NoChange, "no show lights can be generated")
            : new ChartOperationStepPlan(generated.Action, generated.Count, null);
    }
}

/// <summary>
///     The <see cref="AddShowlightStep" />, <see cref="MoveShowlightStep" /> and <see cref="RemoveShowlightStep" /> on the
///     allow-list: one show light changed, the whole set stored as one <see cref="SetShowlightsAction" /> (one undo step).
/// </summary>
internal sealed class ShowlightEditStepPlanner(Type stepType) : IChartOperationStepPlanner
{
    public Type StepType => stepType;

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var lights = project.Showlights.Select(l => new Showlight { Type = l.Type, Note = l.Note, Position = l.Position }).ToList();
        switch (step)
        {
            case AddShowlightStep add:
            {
                if (!ShowlightCatalog.TryGetDefinition(add.Type, 0, out var definition) || !string.Equals(definition.Type, add.Type, StringComparison.OrdinalIgnoreCase))
                {
                    return ChartOperationStepPlan.Refused(Codes.Malformed,
                        $"\"{add.Type}\" is no show-light type; use one of {string.Join(", ", ShowlightCatalog.AllDefinitions.Select(d => d.Type))}");
                }

                if (TimeRefusal(project, add.Ms) is { } refusal) return refusal;
                var at = TimelineMath.PositionFromMs(add.Ms, project.Beats);
                if (lights.Any(l => l.Position == at && ShowlightCatalog.TryGetDefinition(l.Type, l.Note, out var d) && d.Note == definition.Note))
                    return ChartOperationStepPlan.Refused(Codes.NoChange, $"a {definition.Type} light is already there");
                lights.Add(new Showlight { Type = definition.Type, Note = definition.Note, Position = at });
                break;
            }
            case MoveShowlightStep move:
            {
                if (IndexRefusal(lights, move.Index) is { } refusal) return refusal;
                if (TimeRefusal(project, move.Ms) is { } late) return late;
                var at = TimelineMath.PositionFromMs(move.Ms, project.Beats);
                if (lights[move.Index].Position == at) return ChartOperationStepPlan.Refused(Codes.NoChange, $"show light {move.Index} is already there");
                lights[move.Index].Position = at;
                break;
            }
            case RemoveShowlightStep remove:
            {
                if (IndexRefusal(lights, remove.Index) is { } refusal) return refusal;
                lights.RemoveAt(remove.Index);
                break;
            }
        }

        return new ChartOperationStepPlan(new SetShowlightsAction(project, lights, allowEmpty: true), 1, null);
    }

    private static ChartOperationStepPlan? IndexRefusal(List<Showlight> lights, int index) => index < 0 || index >= lights.Count
        ? ChartOperationStepPlan.Refused(Codes.Malformed, $"there is no show light {index} (the project has {lights.Count}; see get_showlights)")
        : null;

    private static ChartOperationStepPlan? TimeRefusal(ChartProject project, double ms) => project.Beats.Count == 0
        ? ChartOperationStepPlan.Refused(Codes.Malformed, "the chart has no beats to put show lights on")
        : !double.IsFinite(ms) || ms < 0
            ? ChartOperationStepPlan.Refused(Codes.Malformed, "a show light needs a time at or after 0:00")
            : null;
}

/// <summary>The <see cref="SetAudioCheckSpotsStep" /> on the allow-list (<see cref="AudioCheckMarks" />, <see cref="SetAudioCheckSpotsAction" />).</summary>
internal sealed class SetAudioCheckSpotsStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(SetAudioCheckSpotsStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var set = (SetAudioCheckSpotsStep)step;
        var arrangement = set.Arrangement.Resolve(project);
        if (arrangement is null)
            return ChartOperationStepPlan.Refused(Codes.UnknownArrangement, $"there is no arrangement {set.Arrangement.Index} named \"{set.Arrangement.Name}\"");
        var count = arrangement.AudioCheckSpots.Count;
        var action = set.Mark == AudioCheckMark.All ? AudioCheckMarks.CheckAll(arrangement) : AudioCheckMarks.CheckFirst(arrangement);
        return action is null
            ? ChartOperationStepPlan.Refused(Codes.NoChange, $"\"{arrangement.Name}\" has no audio check spots; see get_audio_check_spots")
            : new ChartOperationStepPlan(action, set.Mark == AudioCheckMark.All ? count : 1, null);
    }
}

/// <summary>The <see cref="SetSongMetadataStep" /> on the allow-list: the dialog's Save, one <see cref="SetSongMetadataAction" />.</summary>
internal sealed class SetSongMetadataStepPlanner : IChartOperationStepPlanner
{
    public Type StepType => typeof(SetSongMetadataStep);

    public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
    {
        var set = (SetSongMetadataStep)step;
        var change = set.Change;
        if (change.IsEmpty) return ChartOperationStepPlan.Refused(Codes.Malformed, "the step sets no field");
        var chart = project.Chart;
        var before = SongMetadataFields.From(chart);
        if (!Read(change, before, set.SongLengthMs, out var after, out var refusal)) return refusal!;

        var action = new SetSongMetadataAction(chart, before, after!);
        return action.HasEffect
            ? new ChartOperationStepPlan(action, 1, null)
            : ChartOperationStepPlan.Refused(Codes.NoChange, "every field already has that value");
    }

    private static bool Read(SongMetadataChange change, SongMetadataFields before, double songLengthMs, out SongMetadataFields? after,
        out ChartOperationStepPlan? refusal)
    {
        after = null;
        refusal = null;
        foreach (var (field, text) in Texts(change))
        {
            if (text is not null && text.Any(char.IsControl))
            {
                refusal = ChartOperationStepPlan.Refused(Codes.Malformed, $"{field} may not contain control characters");
                return false;
            }
        }

        var year = change.Year?.Trim();
        if (year is { Length: > 0 } && (year.Length != 4 || !year.All(char.IsAsciiDigit)))
        {
            refusal = ChartOperationStepPlan.Refused(Codes.Malformed, "year is empty or four digits");
            return false;
        }

        var previewStart = before.PreviewStartMs;
        if (change.PreviewStart is not null)
        {
            if (!PreviewStartTime.TryParse(change.PreviewStart, out previewStart))
            {
                refusal = ChartOperationStepPlan.Refused(Codes.Malformed, "previewStart is m:ss, m:ss.fff or seconds (empty for automatic)");
                return false;
            }

            if (previewStart is { } start && songLengthMs > 0 && start > songLengthMs)
            {
                refusal = ChartOperationStepPlan.Refused(Codes.OutsideSong, string.Create(CultureInfo.InvariantCulture,
                    $"the preview start {start:0.#} ms is after the song's end ({songLengthMs:0.#} ms)"));
                return false;
            }
        }

        var artist = change.Artist?.Trim() ?? before.Artist;
        after = before with
        {
            Artist = artist,
            // The dialog's rule: a sort name that only mirrored the artist follows a rename.
            ArtistSort = change.Artist is not null && string.Equals(before.ArtistSort, before.Artist, StringComparison.Ordinal) ? artist : before.ArtistSort,
            SongName = change.Title?.Trim() ?? before.SongName,
            AlbumName = change.Album?.Trim() ?? before.AlbumName,
            AlbumYear = year ?? before.AlbumYear,
            Charter = change.Charter?.Trim() ?? before.Charter,
            Genre = change.Genre?.Trim() ?? before.Genre,
            Version = change.Version is null ? before.Version : string.IsNullOrWhiteSpace(change.Version) ? "1" : change.Version.Trim(),
            JapaneseArtist = change.JapaneseArtist?.Trim() ?? before.JapaneseArtist,
            JapaneseTitle = change.JapaneseTitle?.Trim() ?? before.JapaneseTitle,
            PreviewStartMs = previewStart
        };
        return true;
    }

    private static IEnumerable<(string Field, string? Text)> Texts(SongMetadataChange c) =>
    [
        ("title", c.Title), ("artist", c.Artist), ("album", c.Album), ("charter", c.Charter), ("genre", c.Genre), ("version", c.Version),
        ("japaneseArtist", c.JapaneseArtist), ("japaneseTitle", c.JapaneseTitle)
    ];
}
