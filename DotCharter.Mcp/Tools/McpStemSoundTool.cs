using DotCharter.Analysis.Features;
using DotCharter.Services.Audio.Features;
using DotCharter.Tone.Diagnostics;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     What <c>get_stem_sound</c> reads: the arrangement (index AND name) whose sections or phrases (<c>by</c>) split
///     the song, the measures, and the stem (guitar when left out).
/// </summary>
internal sealed record GetStemSoundArgs(int Arrangement, string ArrangementName, string? Stem = null, string? By = null, int? FromMeasure = null,
    int? ToMeasure = null);

/// <summary>
///     <c>get_stem_sound</c>: per section or phrase, a stem's drive, brightness, modulation and echo, and the spots where
///     they change sharply, for placing tone changes by what the recording does. Thin over the shared stem analysis
///     (<see cref="StemPitchTrackStore" />) and the pure <see cref="StemSoundProfile" />. Reads stems on disk only;
///     changes nothing.
/// </summary>
internal sealed class McpStemSoundTool(IUiDispatcher ui, IMcpOpenChart chart, StemPitchTrackStore tracks)
{
    // A change between neighbouring spans counts as sharp from these steps on.
    private const double DriveStep = 0.2;
    private const double BrightnessOctaves = 0.5;
    private const double EffectStep = 0.3;

    // How far around a span boundary the sharpest frame is searched.
    private const double RefineMs = 4000;

    public async Task<object> ReadAsync(GetStemSoundArgs args, CancellationToken cancellationToken = default)
    {
        var phrases = args.By switch
        {
            null or "section" => false,
            "phrase" => true,
            _ => throw new McpToolException("by must be section or phrase")
        };

        var (scope, spans, stems, projectPath, audioFile) = await ui.InvokeAsync(() =>
        {
            var s = McpChartScope.Open(chart, args.Arrangement, args.ArrangementName, null);
            var (first, last) = s.Measures(args.FromMeasure, args.ToMeasure);
            return (s, McpStemSpans.Read(s, phrases, first, last).Spans, McpStemSource.Declared(s.Project), chart.ProjectPath, chart.AudioFile);
        });

        return await Task.Run(() =>
        {
            var (source, stem) = McpStemSource.Load(tracks, args.Stem ?? "guitar", stems, projectPath, audioFile, cancellationToken);
            var summaries = spans.Select(s => stem.SoundOf(s.StartMs, s.EndMs)).ToList();
            return new
            {
                arrangement = scope.ArrangementIndex,
                arrangementName = scope.Arrangement.Name,
                stem = source.Name,
                by = phrases ? "phrase" : "section",
                spans = spans.Select((s, i) => Span(s, summaries[i])).ToList(),
                changes = Changes(scope, stem, spans, summaries)
            };
        }, cancellationToken);
    }

    private static object Span(McpStemSpan span, StemSoundSummary? sound) => new
    {
        name = span.Name,
        fromMeasure = span.FirstMeasure,
        toMeasure = span.LastMeasure,
        silent = sound is null ? true : (bool?)null,
        drive = Round(sound?.Drive),
        brightnessHz = sound is null ? (double?)null : Math.Round(sound.BrightnessHz),
        modulation = Round(sound?.Modulation),
        echo = Round(sound?.Echo),
        echoMs = sound?.EchoMs is { } e ? Math.Round(e) : (double?)null,
        levelDb = sound is null ? (double?)null : Math.Round(sound.LevelDb, 1)
    };

    // Each boundary between two sounding spans where a measure jumps, placed on the sharpest frame near it.
    private static List<object> Changes(McpChartScope scope, StemAnalysis stem, List<McpStemSpan> spans, List<StemSoundSummary?> sounds)
    {
        var changes = new List<object>();
        for (var i = 1; i < spans.Count; i++)
        {
            if (sounds[i - 1] is not { } a || sounds[i] is not { } b) continue;
            var what = Jumps(a, b);
            if (what.Count == 0) continue;
            var boundary = spans[i].StartMs;
            var ms = stem.Sound.SharpestChangeMs(Math.Max(spans[i - 1].StartMs, boundary - RefineMs), Math.Min(spans[i].EndMs, boundary + RefineMs)) ?? boundary;
            changes.Add(new
            {
                ms = Math.Round(ms),
                at = scope.Grid.SpellMs(ms),
                from = spans[i - 1].Name,
                to = spans[i].Name,
                toMeasure = spans[i].FirstMeasure,
                what
            });
        }

        return changes;
    }

    private static List<string> Jumps(StemSoundSummary a, StemSoundSummary b)
    {
        var what = new List<string>();
        if (Math.Abs(b.Drive - a.Drive) >= DriveStep) what.Add(b.Drive > a.Drive ? "more drive" : "less drive");
        var octaves = Math.Log2(Math.Max(1, b.BrightnessHz) / Math.Max(1, a.BrightnessHz));
        if (Math.Abs(octaves) >= BrightnessOctaves) what.Add(octaves > 0 ? "brighter" : "darker");
        if (Math.Abs(b.Modulation - a.Modulation) >= EffectStep) what.Add(b.Modulation > a.Modulation ? "modulation on" : "modulation off");
        if (Math.Abs(b.Echo - a.Echo) >= EffectStep) what.Add(b.Echo > a.Echo ? "echo on" : "echo off");
        return what;
    }

    private static double? Round(double? value) => value is { } v ? Math.Round(v, 2) : null;
}
