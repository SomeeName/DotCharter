using DotCharter.Analysis.Features;
using DotCharter.Services.Audio.Features;
using DotCharter.Tone.Diagnostics;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     What <c>find_stem_mutes</c> searches: one arrangement (index AND name) on a level, the range, the stem, how far a
///     hit may sit from its chart note and how strong a hit must be.
/// </summary>
internal sealed record FindStemMutesArgs(int Arrangement, string ArrangementName, string Stem, int? Level = null, int? FromMeasure = null, int? ToMeasure = null,
    double? FromMs = null, double? ToMs = null, double? ToleranceMs = null, double? MinStrength = null);

/// <summary>
///     <c>find_stem_mutes</c>: the stem's hits with no stable pitch (<see cref="StemMuteFinder" />), as hints for muted
///     notes: where the chart has a pitched note there (<c>pitched-note</c>) and where it has nothing (<c>no-note</c>). Hits
///     at a chart mute are only counted. Thin over the shared stem analysis (<see cref="StemPitchTrackStore" />). Hints
///     only, never edits; never separates stems.
/// </summary>
internal sealed class McpStemMuteTool(IUiDispatcher ui, IMcpOpenChart chart, StemPitchTrackStore tracks)
{
    /// <summary>The most rows one call returns.</summary>
    public const int MaxRows = 300;

    public async Task<object> ReadAsync(FindStemMutesArgs args, CancellationToken cancellationToken = default)
    {
        var options = new StemMuteOptions(args.ToleranceMs ?? StemMuteOptions.Default.ToleranceMs, (float)(args.MinStrength ?? StemMuteOptions.Default.MinStrength));
        if (options.ToleranceMs is < 5 or > 500) throw new McpToolException("toleranceMs must be 5 to 500");
        if (options.MinStrength is < 0 or > 10) throw new McpToolException("minStrength must be 0 to 10");

        var (scope, notes, range, stems, projectPath, audioFile) = await ui.InvokeAsync(() =>
        {
            var s = McpChartScope.Open(chart, args.Arrangement, args.ArrangementName, args.Level);
            var r = s.Range(args.FromMeasure, args.ToMeasure, args.FromMs, args.ToMs);
            return (s, ChartNotes(s), r, McpStemSource.Declared(s.Project), chart.ProjectPath, chart.AudioFile);
        });

        return await Task.Run(() =>
        {
            var (source, stem) = McpStemSource.Load(tracks, args.Stem, stems, projectPath, audioFile, cancellationToken);
            var hits = StemMuteFinder.Find(stem, [.. notes.Select(n => new StemMuteChartNote(n.Ms, n.Muted))], Math.Max(0, range.From),
                Math.Min(stem.Pitch.DurationMs, range.To), options);
            var rows = hits.Where(h => h.Note is not { } i || !notes[i].Muted).ToList();
            return new
            {
                arrangement = scope.ArrangementIndex,
                arrangementName = scope.Arrangement.Name,
                level = scope.LevelIndex,
                revision = scope.Revision,
                stem = source.Name,
                toleranceMs = options.ToleranceMs,
                alreadyMuted = hits.Count - rows.Count,
                hits = rows.Take(MaxRows).Select(h => Row(scope, notes, h)).ToList(),
                truncated = rows.Count > MaxRows ? rows.Count - MaxRows : (int?)null
            };
        }, cancellationToken);
    }

    private static object Row(McpChartScope scope, List<MuteChartNote> notes, StemDeadHit hit)
    {
        var note = hit.Note is { } i ? notes[i] : null;
        return new
        {
            ms = Math.Round(hit.Ms, 1),
            at = scope.Grid.SpellMs(hit.Ms),
            strength = Math.Round(hit.Strength, 2),
            kind = note is null ? "no-note" : "pitched-note",
            chartNote = note is null ? null : new { at = note.At, @string = note.String, fret = note.Fret },
            suggest = note is null ? "listen: a muted note may be missing here" : "listen: this note may be a fret-hand mute"
        };
    }

    // Every single note and chord note in time order: its time, spelling, string, fret and whether it is a fret-hand mute.
    private static List<MuteChartNote> ChartNotes(McpChartScope scope) =>
    [
        .. scope.Level.Notes.Select(n => new MuteChartNote(scope.Grid.Ms(n.Position), scope.Grid.Spell(n.Position), n.StringIndex, n.Fret, n.Mute == MuteType.Full))
            .Concat(scope.Level.Chords.SelectMany(c => c.ChordNotes.Select(n =>
                new MuteChartNote(scope.Grid.Ms(c.Position), scope.Grid.Spell(c.Position), n.StringIndex, n.Fret, n.Mute == MuteType.Full))))
            .OrderBy(n => n.Ms).ThenBy(n => n.String)
    ];

    private sealed record MuteChartNote(double Ms, string At, int String, int Fret, bool Muted);
}
