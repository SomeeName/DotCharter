using DotCharter.Analysis.Features;
using DotCharter.Services.Audio.Features;
using DotCharter.Tone.Diagnostics;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     What <c>find_stem_gaps</c> searches: one arrangement (index AND name) on a level, the range (measures or ms), the
///     stem, how far a pluck may sit from its note, and how strong and long a pluck with no note must be to count.
/// </summary>
internal sealed record FindStemGapsArgs(int Arrangement, string ArrangementName, string Stem, int? Level = null, int? FromMeasure = null, int? ToMeasure = null,
    double? FromMs = null, double? ToMs = null, double? ToleranceMs = null, double? MinStrength = null, double? MinLengthMs = null);

/// <summary>
///     <c>find_stem_gaps</c>: the stem's plucks with no chart note (inside a held note: a likely re-pluck) and the chart
///     notes with no pluck (legato, same pitch as the note before, or unexplained), each with the <c>notes</c> step that
///     would add, split or merge it. Thin over the shared stem analysis (<see cref="StemPitchTrackStore" />) and the pure
///     <see cref="StemGapFinder" />. Suggests, never edits; never separates stems.
/// </summary>
internal sealed class McpStemGapTool(IUiDispatcher ui, IMcpOpenChart chart, StemPitchTrackStore tracks)
{
    /// <summary>The most rows of each kind one call returns.</summary>
    public const int MaxRows = 200;

    public async Task<object> ReadAsync(FindStemGapsArgs args, CancellationToken cancellationToken = default)
    {
        var options = new StemGapOptions(args.ToleranceMs ?? StemGapOptions.Default.ToleranceMs, (float)(args.MinStrength ?? StemGapOptions.Default.MinStrength),
            args.MinLengthMs ?? StemGapOptions.Default.MinLengthMs);
        if (options.ToleranceMs is < 5 or > 500) throw new McpToolException("toleranceMs must be 5 to 500");
        if (options.MinStrength is < 0 or > 10) throw new McpToolException("minStrength must be 0 to 10");
        if (options.MinLengthMs is < 0 or > 5000) throw new McpToolException("minLengthMs must be 0 to 5000");

        var (scope, notes, range, stems, projectPath, audioFile) = await ui.InvokeAsync(() =>
        {
            var s = McpChartScope.Open(chart, args.Arrangement, args.ArrangementName, args.Level);
            var r = s.Range(args.FromMeasure, args.ToMeasure, args.FromMs, args.ToMs);
            return (s, McpStemNoteCheckTool.StruckNotes(s), r, McpStemSource.Declared(s.Project), chart.ProjectPath, chart.AudioFile);
        });

        return await Task.Run(() =>
        {
            var (source, stem) = McpStemSource.Load(tracks, args.Stem, stems, projectPath, audioFile, cancellationToken);
            var chartNotes = notes.Select(n => new StemChartNote(n.At.Ms, n.EndMs, n.Midi, n.Legato)).ToList();
            var gaps = StemGapFinder.Find(stem, chartNotes, Math.Max(0, range.From), Math.Min(stem.Pitch.DurationMs, range.To), options);
            var arrangement = new { arrangement = scope.ArrangementIndex, arrangementName = scope.Arrangement.Name };
            return new
            {
                arrangement = scope.ArrangementIndex,
                arrangementName = scope.Arrangement.Name,
                level = scope.LevelIndex,
                revision = scope.Revision,
                stem = source.Name,
                toleranceMs = options.ToleranceMs,
                extraPlucks = gaps.Extra.Take(MaxRows).Select(e => Extra(scope, arrangement, notes, e)).ToList(),
                missingPlucks = gaps.Missing.Take(MaxRows).Select(m => Missing(scope, arrangement, notes, m)).ToList(),
                truncated = gaps.Extra.Count > MaxRows || gaps.Missing.Count > MaxRows ? true : (bool?)null
            };
        }, cancellationToken);
    }

    private static object Extra(McpChartScope scope, object arrangement, List<StruckNote> notes, StemExtraPluck pluck)
    {
        var at = scope.Grid.SpellMs(pluck.Ms);
        var held = pluck.HeldBy is { } h ? notes[h] : null;
        var step = held is null || at is null
            ? null
            : Step(scope, arrangement,
                new { kind = "set", at = held.At.At, @string = held.String, endAt = at },
                new { kind = "add", at, @string = held.String, fret = held.Fret, endAt = scope.Grid.SpellMs(held.EndMs) });
        return new
        {
            ms = Math.Round(pluck.Ms, 1),
            at,
            strength = Math.Round(pluck.Strength, 2),
            lengthMs = Math.Round(pluck.LengthMs),
            heard = McpAudioSource.NoteName(pluck.HeardMidi ?? -1),
            kind = held is null ? "extra" : "re-pluck",
            heldNote = held is null ? null : new { at = held.At.At, @string = held.String, fret = held.Fret, note = McpAudioSource.NoteName(held.Midi) },
            step,
            suggest = held is null ? "add the heard note here (notes step, kind add)" : "split the held note here"
        };
    }

    private static object Missing(McpChartScope scope, object arrangement, List<StruckNote> notes, StemMissingPluck missing)
    {
        var note = notes[missing.Note];
        var before = notes.LastOrDefault(n => n.At.Ms < note.At.Ms && n.Midi == note.Midi);
        var step = missing.Kind == StemMissingPluckKind.SamePitch && before is not null
            ? Step(scope, arrangement, new { kind = "delete", at = note.At.At, @string = note.String },
                new { kind = "set", at = before.At.At, @string = before.String, endAt = scope.Grid.SpellMs(Math.Max(note.EndMs, note.At.Ms)) })
            : null;
        return new
        {
            at = note.At.At,
            ms = Math.Round(note.At.Ms, 1),
            @string = note.String,
            fret = note.Fret,
            note = McpAudioSource.NoteName(note.Midi),
            kind = missing.Kind switch
            {
                StemMissingPluckKind.Legato => "legato",
                StemMissingPluckKind.SamePitch => "same-pitch",
                _ => "unexplained"
            },
            step,
            suggest = missing.Kind switch
            {
                StemMissingPluckKind.Legato => "none: played legato",
                StemMissingPluckKind.SamePitch => "merge into the note before (one held note)",
                _ => "listen: the stem has no pluck here"
            }
        };
    }

    private static object Step(McpChartScope scope, object arrangement, params object[] edits) =>
        new { op = "notes", arrangement, level = scope.LevelIndex, edits };
}
