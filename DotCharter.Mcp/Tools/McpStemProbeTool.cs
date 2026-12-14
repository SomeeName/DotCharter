using DotCharter.Analysis.Features;
using DotCharter.Services.Audio.Features;
using DotCharter.Tone.Diagnostics;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     What <c>probe_stem_pitch</c> reads: the stem, the spot (a grid position <c>at</c> or <c>ms</c>), the candidate
///     pitches (MIDI numbers or note names), the window after the spot (<c>windowFromMs</c> to <c>windowToMs</c>) and
///     whether the first 300 ms are read as a slide shape.
/// </summary>
internal sealed record ProbeStemPitchArgs(string Stem, string? At = null, double? Ms = null, string[]? Candidates = null, double? WindowFromMs = null,
    double? WindowToMs = null, bool? Slide = null);

/// <summary>
///     <c>probe_stem_pitch</c>: which pitch the stem plays at one spot. Thin over the shared stem analysis
///     (<see cref="StemPitchTrackStore" />) and the pure <see cref="StemPitchProbe" />. Never separates, changes nothing.
/// </summary>
internal sealed class McpStemProbeTool(IUiDispatcher ui, IMcpOpenChart chart, StemPitchTrackStore tracks)
{
    /// <summary>The most candidates one call scores.</summary>
    public const int MaxCandidates = 24;

    public async Task<object> ReadAsync(ProbeStemPitchArgs args, CancellationToken cancellationToken = default)
    {
        var from = args.WindowFromMs ?? 30;
        var to = args.WindowToMs ?? 180;
        if (from is < 0 or > 2000 || to <= from || to > 2000) throw new McpToolException("need 0 <= windowFromMs < windowToMs <= 2000");
        var candidates = Candidates(args.Candidates);
        var (ms, stems, projectPath, audioFile) = await ui.InvokeAsync(() =>
        {
            var project = McpChartScope.RequireProject(chart);
            return (Spot(new McpGrid(project.Beats), args.At, args.Ms), McpStemSource.Declared(project), chart.ProjectPath, chart.AudioFile);
        });

        return await Task.Run(() =>
        {
            var (source, stem) = McpStemSource.Load(tracks, args.Stem, stems, projectPath, audioFile, cancellationToken);
            var heard = StemNoteCheck.Heard(stem.Pitch, ms + from, StemNoteCheckOptions.Default with { DelayMs = 0 });
            var ranked = StemPitchProbe.Rank(stem.Pitch, ms + from, ms + to, candidates.Count > 0 ? candidates : heard is { } h ? [h - 12, h - 1, h, h + 1, h + 12] : []);
            var measured = StemPitchProbe.Measure(stem, ms + from, ms + to);
            return new
            {
                stem = source.Name,
                ms = Math.Round(ms, 1),
                windowFromMs = from,
                windowToMs = to,
                heard = McpAudioSource.NoteName(heard ?? -1),
                candidatesMeaning = "the sum of each note's fundamental, 2nd and 3rd partials, in dB under the best candidate (rank 1)",
                candidates = ranked.Select(c => new { note = McpAudioSource.NoteName(c.Midi), midi = c.Midi, db = Math.Round(c.Db, 1), rank = c.Rank }).ToList(),
                measured = measured is { } m
                    ? new { note = McpAudioSource.NoteName((int)Math.Round(m.Midi)), midi = Math.Round(m.Midi, 2), cents = (int)Math.Round((m.Midi - Math.Round(m.Midi)) * 100), clarity = Math.Round(m.Clarity, 2) }
                    : null,
                slide = args.Slide == true ? Slide(StemPitchProbe.Glide(stem, ms)) : null
            };
        }, cancellationToken);
    }

    private static object Slide(IReadOnlyList<StemGlideStep> steps)
    {
        var voiced = steps.Where(s => s.Midi is not null).Select(s => s.Midi!.Value).ToList();
        var tail = voiced.TakeLast(5).Order().ToList();
        return new
        {
            stepMs = StemPitchProbe.GlideStepMs,
            steps = steps.Select(s => new { offsetMs = s.OffsetMs, midi = s.Midi is { } m ? Math.Round(m, 2) : (double?)null }).ToList(),
            startsOn = voiced.Count == 0 ? null : McpAudioSource.NoteName((int)Math.Round(voiced[0])),
            settlesOn = tail.Count == 0 ? null : McpAudioSource.NoteName((int)Math.Round(tail[tail.Count / 2]))
        };
    }

    private static List<int> Candidates(string[]? texts)
    {
        if (texts is null) return [];
        if (texts.Length > MaxCandidates) throw new McpToolException($"at most {MaxCandidates} candidates");
        return [.. texts.Select(t => StemPitchProbe.ParseNote(t) ?? throw new McpToolException($"\"{t}\" is no MIDI number or note name (such as E2, F#2, Bb1)"))];
    }

    private static double Spot(McpGrid grid, string? at, double? ms)
    {
        if ((at is null) == (ms is null)) throw new McpToolException("give at (a grid position) or ms, one of them");
        if (ms is { } m) return m >= 0 ? m : throw new McpToolException("ms must be 0 or more");
        return grid.TryParse(at, out var position) ? grid.Ms(position) : throw new McpToolException($"\"{at}\" is no position on the beat map");
    }
}
