using DotCharter.Analysis.Features;
using DotCharter.Services.Audio.Features;
using DotCharter.Tone.Diagnostics;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     What <c>suggest_stem_sustains</c> reads: one arrangement (index AND name) on a level, the range, the stem, how far
///     under its start a note's level must fall to count as stopped (<c>dropDb</c>), the shortest ring that gets a sustain
///     (<c>minSustainMs</c>), how far off a sustain must be to be listed (<c>minDiffMs</c>) and whether every note is listed.
/// </summary>
internal sealed record SuggestStemSustainsArgs(int Arrangement, string ArrangementName, string Stem, int? Level = null, int? FromMeasure = null, int? ToMeasure = null,
    double? FromMs = null, double? ToMs = null, double? DropDb = null, double? MinSustainMs = null, double? MinDiffMs = null, bool? All = null);

/// <summary>
///     <c>suggest_stem_sustains</c>: per struck note, how long the stem really rings it (<see cref="StemSustain" />: until
///     its pitch's level drops under the threshold or the next note on its string starts), the sustain that gives, and one
///     <c>notes</c> step that sets the listed sustains, for propose_steps. Notes whose sustain a link or a slide sets are
///     skipped. Thin over the shared stem analysis (<see cref="StemPitchTrackStore" />). Suggests, never edits; never
///     separates stems.
/// </summary>
internal sealed class McpStemSustainTool(IUiDispatcher ui, IMcpOpenChart chart, StemPitchTrackStore tracks)
{
    /// <summary>The most note rows one call returns; the counts and the step always cover the listed notes up to it.</summary>
    public const int MaxRows = 300;

    /// <summary>The grid a suggested end is rounded to: an eighth of a beat.</summary>
    public const int GridDivision = 8;

    public async Task<object> ReadAsync(SuggestStemSustainsArgs args, CancellationToken cancellationToken = default)
    {
        var options = new StemSustainOptions(args.DropDb ?? StemSustainOptions.Default.DropDb);
        if (options.DropDb is < -60 or > -3) throw new McpToolException("dropDb must be -60 to -3");
        var minSustain = args.MinSustainMs ?? 300;
        if (minSustain is < 0 or > 5000) throw new McpToolException("minSustainMs must be 0 to 5000");
        var minDiff = args.MinDiffMs ?? 150;
        if (minDiff is < 0 or > 5000) throw new McpToolException("minDiffMs must be 0 to 5000");

        var (scope, notes, range, stems, projectPath, audioFile) = await ui.InvokeAsync(() =>
        {
            var s = McpChartScope.Open(chart, args.Arrangement, args.ArrangementName, args.Level);
            var r = s.Range(args.FromMeasure, args.ToMeasure, args.FromMs, args.ToMs);
            return (s, McpStemNoteCheckTool.StruckNotes(s), r, McpStemSource.Declared(s.Project), chart.ProjectPath, chart.AudioFile);
        });

        return await Task.Run(() =>
        {
            var (source, stem) = McpStemSource.Load(tracks, args.Stem, stems, projectPath, audioFile, cancellationToken);
            var rows = new List<Suggestion>();
            var (fixedCount, unheard) = (0, 0);
            for (var i = 0; i < notes.Count; i++)
            {
                var note = notes[i];
                if (!range.Contains(note.At.Ms)) continue;
                if (note.SustainFixed)
                {
                    fixedCount++;
                    continue;
                }

                var next = notes.Skip(i + 1).FirstOrDefault(n => n.String == note.String && n.At.Ms > note.At.Ms);
                var limit = Math.Min(next?.At.Ms ?? double.MaxValue, stem.Pitch.DurationMs);
                if (StemSustain.RingEndMs(stem.Pitch, note.At.Ms, note.Midi, limit, options) is not { } end)
                {
                    unheard++;
                    continue;
                }

                var ring = end - note.At.Ms;
                var rounded = ring < minSustain ? null : Rounded(scope, end);
                var suggested = rounded is { } r ? Math.Max(0, scope.Grid.Ms(r) - note.At.Ms) : 0;
                var endAt = rounded is { } e && suggested > 0 ? scope.Grid.Spell(e) : note.At.At;
                var current = note.EndMs - note.At.Ms;
                rows.Add(new Suggestion(note, ring, current, suggested, endAt, Math.Abs(suggested - current) > minDiff));
            }

            var listed = rows.Where(r => args.All == true || r.Differs).Take(MaxRows).ToList();
            var arrangement = new { arrangement = scope.ArrangementIndex, arrangementName = scope.Arrangement.Name };
            var edits = listed.Where(r => r.Differs).Select(r => new { kind = "set", at = r.Note.At.At, @string = r.Note.String, endAt = r.EndAt }).ToList();
            return new
            {
                arrangement = scope.ArrangementIndex,
                arrangementName = scope.Arrangement.Name,
                level = scope.LevelIndex,
                revision = scope.Revision,
                stem = source.Name,
                dropDb = options.DropDb,
                minSustainMs = minSustain,
                minDiffMs = minDiff,
                @checked = rows.Count,
                differ = rows.Count(r => r.Differs),
                skippedFixed = fixedCount,
                unheard,
                notes = listed.Select(r => new
                {
                    at = r.Note.At.At,
                    ms = Math.Round(r.Note.At.Ms, 1),
                    @string = r.Note.String,
                    fret = r.Note.Fret,
                    note = McpAudioSource.NoteName(r.Note.Midi),
                    ringMs = Math.Round(r.RingMs),
                    sustainMs = Math.Round(r.CurrentMs),
                    suggestedMs = Math.Round(r.SuggestedMs),
                    endAt = r.EndAt,
                    differs = r.Differs
                }).ToList(),
                step = edits.Count == 0 ? null : new { op = "notes", arrangement, level = scope.LevelIndex, edits },
                truncated = rows.Count(r => args.All == true || r.Differs) > MaxRows ? true : (bool?)null
            };
        }, cancellationToken);
    }

    // The end rounded to the nearest eighth of a beat; null off the beat map.
    private static FractionalPosition? Rounded(McpChartScope scope, double ms) =>
        scope.Grid.PositionAtMs(ms) is { BeatId: >= 0 } p ? new FractionalPosition(p.BeatId, new Fraction((long)Math.Round(p.Fraction.DoubleValue * GridDivision), GridDivision)) : null;

    private sealed record Suggestion(StruckNote Note, double RingMs, double CurrentMs, double SuggestedMs, string EndAt, bool Differs);
}
