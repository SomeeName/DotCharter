using DotCharter.Analysis.Features;
using DotCharter.Services.Audio.Features;
using DotCharter.Tone.Diagnostics;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     <c>get_tempo_curve</c>: the beats of one source tracked with their local tempo (<see cref="TempoCurveTracker" />),
///     the suggested downbeats and the bar lengths between them, and on request the <c>moveBeat</c> (and <c>setBeat</c>)
///     steps that put a stretch of the chart's beats onto the tracked ones, for <c>propose_steps</c>. Read-only.
/// </summary>
internal sealed class McpTempoCurveTool(IUiDispatcher ui, IMcpOpenChart chart, IMcpOpenChart liveChart, McpTempoSources? sources, AudioFeatureStore store)
{
    public async Task<object> ReadAsync(TempoCurveArgs args, CancellationToken cancellationToken = default)
    {
        var band = McpAudioFeaturesTool.Band(args.Band);
        var minBpm = args.MinBpm ?? 50;
        var maxBpm = args.MaxBpm ?? 300;
        if (minBpm < 20 || maxBpm > 400 || minBpm >= maxBpm) throw new McpToolException("give minBpm below maxBpm, both within 20 to 400");
        if (args.StepsFromMeasure.HasValue != args.StepsToMeasure.HasValue || args.StepsFromMeasure > args.StepsToMeasure)
            throw new McpToolException("give both stepsFromMeasure and stepsToMeasure (from before to), or neither");

        var (source, features) = await McpAudioSource.LoadAsync(ui, liveChart, sources, store, args.Source, cancellationToken);
        var (from, to) = McpAudioFeaturesTool.Span(args.FromMs, args.ToMs, features.DurationMs);
        var curve = await Task.Run(() => TempoCurveTracker.Analyze(features, from, to, band, minBpm, maxBpm, cancellationToken), cancellationToken);
        var beats = curve.Beats;
        object? steps = null;
        if (args.StepsFromMeasure is { } first && args.StepsToMeasure is { } last)
            steps = await ui.InvokeAsync(() => Steps(McpChartScope.RequireProject(chart), beats, first, last, args.FirstBeatMs));

        var downbeats = beats.Where(b => b.IsDownbeat).ToList();
        return new
        {
            source = source.Name,
            fromMs = Math.Round(from, 1),
            toMs = Math.Round(to, 1),
            band = band.ToString().ToLowerInvariant(),
            beats = beats.Select(b => new { ms = Math.Round(b.TimeMs, 1), bpm = Math.Round(b.Bpm, 2), confidence = b.Confidence, downbeat = b.IsDownbeat }).ToList(),
            bars = downbeats.Count < 2 ? null : curve.BarLengths.Select((n, i) => new { fromMs = Math.Round(downbeats[i].TimeMs, 1), beats = n }).ToList(),
            beatsPerBar = curve.BarLengths.Count == 0 ? (int?)null : curve.BarLengths.GroupBy(n => n).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).First().Key,
            downbeatNote = downbeats.Count < 2 ? "no beat stands out as a downbeat (accents are read from the low band and the whole spectrum)" : null,
            steps
        };
    }

    // The chart beats of the measures paired in order with the tracked beats, from the tracked beat nearest the first
    // chart beat (or firstBeatMs): each becomes a moveBeat onto its tracked time, which anchors it as a drag does, so the
    // next move reprices only the beats after it; a beat already in place is anchored by a setBeat.
    private static object Steps(ChartProject project, IReadOnlyList<TrackedBeat> tracked, int fromMeasure, int toMeasure, double? firstBeatMs)
    {
        var grid = new McpGrid(project.Beats);
        if (fromMeasure < 1 || toMeasure > grid.MeasureCount)
            throw new McpToolException($"stepsFromMeasure and stepsToMeasure must be within 1 to {grid.MeasureCount}");
        if (tracked.Count == 0) throw new McpToolException("no beats were tracked, so there is nothing to make steps from");
        var start = grid.MeasureStartBeat(fromMeasure);
        var end = grid.MeasureEndBeat(toMeasure);
        var target = firstBeatMs ?? project.Beats[start].Time;
        var k0 = 0;
        for (var k = 1; k < tracked.Count; k++)
        {
            if (Math.Abs(tracked[k].TimeMs - target) < Math.Abs(tracked[k0].TimeMs - target)) k0 = k;
        }

        var list = new List<object>();
        var paired = 0;
        for (var b = start; b < end && k0 + b - start < tracked.Count; b++)
        {
            paired++;
            var measure = grid.MeasureOf(new FractionalPosition(b));
            var beat = b - grid.MeasureStartBeat(measure) + 1;
            var toMs = Math.Round(tracked[k0 + b - start].TimeMs, 1);
            if (Math.Abs(project.Beats[b].Time - toMs) >= 0.5) list.Add(new { op = "moveBeat", measure, beat, toMs });
            else if (!project.Beats[b].IsAnchor) list.Add(new { op = "setBeat", measure, beat, anchor = true });
        }

        return new
        {
            fromMeasure,
            toMeasure,
            beatsPaired = paired,
            beatsLeft = end - start - paired,
            firstTrackedMs = Math.Round(tracked[k0].TimeMs, 1),
            list,
            note = "send list as the steps of propose_steps, quoting projectRevision from get_project; a moved beat becomes an anchor, so the next move leaves it in place"
        };
    }
}
