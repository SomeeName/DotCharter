using DotCharter.Analysis.Features;
using DotCharter.Services.Audio.Features;
using DotCharter.Tone.Diagnostics;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     What <c>check_stem_rhythm</c> compares: one arrangement (index AND name) on a level, the measures, the drum stem
///     (drums when left out), how far an attack may sit from a hit, and how strong an onset must be to count as a hit.
/// </summary>
internal sealed record CheckStemRhythmArgs(int Arrangement, string ArrangementName, string? Stem = null, int? Level = null, int? FromMeasure = null,
    int? ToMeasure = null, double? ToleranceMs = null, double? MinStrength = null);

/// <summary>
///     <c>check_stem_rhythm</c>: per section, how well the arrangement's attacks agree with the drum stem's kick and
///     snare hits, the bars that disagree most, and the bar or section whose drums fit them better (a rhythm copied from
///     the wrong place). Thin over the shared stem analysis (<see cref="StemPitchTrackStore" />), the pure
///     <see cref="StemDrumHits" /> and <see cref="StemRhythmCheck" />. Reads stems on disk only; changes nothing.
/// </summary>
internal sealed class McpStemRhythmTool(IUiDispatcher ui, IMcpOpenChart chart, StemPitchTrackStore tracks)
{
    /// <summary>The default allowance between an attack and a hit.</summary>
    public const double DefaultToleranceMs = 60;

    public async Task<object> ReadAsync(CheckStemRhythmArgs args, CancellationToken cancellationToken = default)
    {
        var tolerance = args.ToleranceMs ?? DefaultToleranceMs;
        if (tolerance is < 5 or > 300) throw new McpToolException("toleranceMs must be 5 to 300");
        var minStrength = (float)(args.MinStrength ?? StemDrumHits.DefaultMinStrength);
        if (minStrength is < 0 or > 10) throw new McpToolException("minStrength must be 0 to 10");

        var (scope, spans, measures, attacks, stems, projectPath, audioFile) = await ui.InvokeAsync(() =>
        {
            var s = McpChartScope.Open(chart, args.Arrangement, args.ArrangementName, args.Level);
            var (first, last) = s.Measures(args.FromMeasure, args.ToMeasure);
            var (sp, ms) = McpStemSpans.Read(s, false, first, last);
            return (s, sp, ms, McpStemSpans.Attacks(s), McpStemSource.Declared(s.Project), chart.ProjectPath, chart.AudioFile);
        });

        return await Task.Run(() =>
        {
            var (source, stem) = McpStemSource.Load(tracks, args.Stem ?? "drums", stems, projectPath, audioFile, cancellationToken);
            var hits = stem.DrumHits(measures[0].StartMs - tolerance, measures[^1].EndMs, minStrength);
            var bars = measures.Select(m => new StemRhythmBar(m.Measure, m.Span, m.StartMs, m.EndMs)).ToList();
            var sections = StemRhythmCheck.Check(bars, attacks, hits, tolerance);
            return new
            {
                arrangement = scope.ArrangementIndex,
                arrangementName = scope.Arrangement.Name,
                level = scope.LevelIndex,
                revision = scope.Revision,
                stem = source.Name,
                toleranceMs = tolerance,
                hits = new { kicks = hits.Count(h => h.Kind == DrumHitKind.Kick), snares = hits.Count(h => h.Kind == DrumHitKind.Snare) },
                sections = sections.Select(s => Section(s, spans)).ToList()
            };
        }, cancellationToken);
    }

    private static object Section(StemRhythmSectionResult s, List<McpStemSpan> spans) => new
    {
        name = spans[s.Section].Name,
        fromMeasure = s.FirstMeasure,
        toMeasure = s.LastMeasure,
        agreement = Round(s.Agreement),
        worstBars = s.WorstBars.Select(b => new
        {
            measure = b.Measure,
            agreement = Round(b.Agreement),
            attacks = b.Attacks,
            kicks = b.Kicks,
            snares = b.Snares,
            fitsBetter = b.Better is { } m ? new { measure = m.Measure, section = spans[m.Section].Name, agreement = Round(m.Agreement) } : null
        }).ToList(),
        fitsBetter = s.Better is { } better ? new { section = spans[better.Section].Name, fromMeasure = better.Measure, agreement = Round(better.Agreement) } : null
    };

    private static double? Round(double? value) => value is { } v ? Math.Round(v, 2) : null;
}
