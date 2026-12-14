using DotCharter.Analysis.Features;
using DotCharter.Services.Audio.Features;
using DotCharter.Tone.Diagnostics;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     <c>get_audio_offsets</c>: per measure, where the chart's notes sit against the onsets of one source. Each measure's
///     notes, with the chart around them, are matched by search (<see cref="ChartAudioOffsets" />), so a chart seconds off
///     the audio reads as seconds off, and a match that cannot be told apart from another shift says so instead of 0 ms.
///     Rows where the offset jumps show where a drift starts. Read-only.
/// </summary>
internal sealed class McpAudioOffsetsTool(IUiDispatcher ui, IMcpOpenChart chart, IMcpOpenChart liveChart, McpTempoSources? sources, AudioFeatureStore store)
{
    /// <summary>The widest search either way.</summary>
    public const double MaxSearchMs = 120_000;

    /// <summary>An offset this far from the one before is listed as a jump.</summary>
    public const double JumpMs = 30;

    public async Task<object> ReadAsync(AudioOffsetsArgs args, CancellationToken cancellationToken = default)
    {
        var band = McpAudioFeaturesTool.Band(args.Band);
        var search = args.SearchMs ?? 10_000;
        if (search is < 100 or > MaxSearchMs) throw new McpToolException($"searchMs must be 100 to {MaxSearchMs:0}");
        var context = args.ContextMs ?? 4000;
        if (context is < 0 or > 30_000) throw new McpToolException("contextMs must be 0 to 30000");

        var (scope, onsets, measures) = await ui.InvokeAsync(() =>
        {
            var s = McpChartScope.Open(chart, args.Arrangement, args.ArrangementName, args.Level);
            var count = s.Grid.MeasureCount;
            if (count == 0) throw new McpToolException("the chart has no measures");
            var from = args.FromMeasure ?? 1;
            var to = args.ToMeasure ?? count;
            if (from < 1 || to > count || from > to) throw new McpToolException($"fromMeasure and toMeasure must be within 1 to {count}, from first");
            return (s, ChartOnsets(s), Enumerable.Range(from, to - from + 1).Select(m => (m, Start: BeatMs(s, s.Grid.MeasureStartBeat(m)), End: BeatMs(s, s.Grid.MeasureEndBeat(m)))).ToList());
        });
        var (source, features) = await McpAudioSource.LoadAsync(ui, liveChart, sources, store, args.Source, cancellationToken);
        return await Task.Run(() => Table(scope, source, features, band, onsets, measures, search, context, args.Notes == true), cancellationToken);
    }

    /// <summary>The time of every note and chord on the scope's level, in order, once per time.</summary>
    public static List<double> ChartOnsets(McpChartScope scope) =>
        [.. scope.Level.Notes.Select(n => n.Position).Concat(scope.Level.Chords.Select(c => c.Position)).Select(scope.Grid.Ms).Distinct().Order()];

    private static object Table(McpChartScope scope, AudioFeatureSource source, AudioFeatureAnalyzer features, AudioFeatureBand band,
        List<double> chartOnsets, List<(int Measure, double Start, double End)> measures, double search, double context, bool notes)
    {
        var heard = features.Onsets(band, 0, features.DurationMs).Select(o => o.TimeMs).ToList();
        var rows = new List<object>();
        var jumps = new List<object>();
        double? previous = null;
        var matched = 0;
        foreach (var (measure, start, end) in measures)
        {
            var own = chartOnsets.Where(c => c >= start && c < end).ToList();
            var around = chartOnsets.Where(c => c >= start - context / 2 && c < end + context / 2).ToList();
            var match = ChartAudioOffsets.Match(around, heard, search, previous);
            var chartMs = own.Count > 0 ? own[0] : start;
            var onsetMs = match.OffsetMs is { } shift ? ChartAudioOffsets.Nearest(heard, chartMs + shift, ChartAudioOffsets.ToleranceMs) : null;
            if (match.OffsetMs is { } offset)
            {
                matched++;
                if (previous is { } before && Math.Abs(offset - before) > JumpMs)
                    jumps.Add(new { measure, fromMs = Math.Round(before, 1), toMs = Math.Round(offset, 1) });
                previous = offset;
            }

            rows.Add(new
            {
                measure,
                chartMs = Math.Round(chartMs, 1),
                onsetMs = onsetMs is { } o ? Math.Round(o, 1) : (double?)null,
                offsetMs = match.OffsetMs is { } m ? Math.Round(m, 1) : (double?)null,
                noMatch = match.OffsetMs is null,
                ambiguous = match.Ambiguous,
                followed = match.Followed,
                confidence = match.Confidence,
                score = match.Score,
                notes = own.Count,
                matchedNotes = match.Matched,
                notesCompared = match.ChartOnsets,
                candidatesMs = match.Ambiguous ? match.Candidates : null,
                noteRows = notes && match.OffsetMs is { } lag
                    ? own.Select(c => NoteRow(heard, c, lag)).ToList()
                    : null
            });
        }

        return new
        {
            arrangement = scope.ArrangementIndex,
            arrangementName = scope.Arrangement.Name,
            level = scope.LevelIndex,
            revision = scope.Revision,
            source = source.Name,
            band = band.ToString().ToLowerInvariant(),
            searchMs = search,
            contextMs = context,
            offsetMeaning = "audio minus chart: positive means the audio comes later than the chart",
            matchedMeasures = matched,
            noMatchMeasures = measures.Count - matched,
            jumps,
            measures = rows
        };
    }

    private static object NoteRow(List<double> heard, double chartMs, double lag)
    {
        var onset = ChartAudioOffsets.Nearest(heard, chartMs + lag, 4 * ChartAudioOffsets.ToleranceMs);
        return new
        {
            chartMs = Math.Round(chartMs, 1),
            onsetMs = onset is { } o ? Math.Round(o, 1) : (double?)null,
            offsetMs = onset is { } h ? Math.Round(h - chartMs, 1) : (double?)null
        };
    }

    // A beat's time; the end of the last measure is one beat past the last beat.
    private static double BeatMs(McpChartScope scope, int beat)
    {
        var beats = scope.Project.Beats;
        if (beat < beats.Count) return beats[beat].Time;
        return beats.Count < 2 ? beats[^1].Time : beats[^1].Time + (beats[^1].Time - beats[^2].Time) * (beat - beats.Count + 1);
    }
}
