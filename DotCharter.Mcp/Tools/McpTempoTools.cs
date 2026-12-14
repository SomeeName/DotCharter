using DotCharter.Analysis.BeatMap;
using DotCharter.Analysis.Features;
using DotCharter.Services.Audio.Features;
using DotCharter.Services.Editing.Tempo;
using DotCharter.Services.Editing.Tempo.Estimate;
using DotCharter.Services.Editing.Tempo.RecordingAlignment;
using DotCharter.Services.Infrastructure.Configuration;
using DotCharter.Tone.Diagnostics;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     What the tempo map's suggestions need from the app: the services the Estimate BPM and Fit the tab's tempo to the
///     recording dialogs run, the song audio they listen to (the transport's current audio, as the dialogs read it) and the
///     settings the default start silence is kept in.
/// </summary>
public sealed record McpTempoSources(
    ITempoEstimateService Estimator,
    IRecordingAlignmentService Alignment,
    Func<string?> AudioPath,
    IConfigurationService Settings);

/// <summary>
///     The tempo map's read tools, where the editor only suggests: the Align beat grid move, the Estimate BPM tempo and the
///     recording alignment. An alignment is held here under an id for the <c>alignToRecording</c> step to quote; the last
///     <see cref="MaxHeldAlignments" /> are kept. Each runs the dialog's own service on the same audio, and writes nothing.
/// </summary>
internal sealed class McpTempoTools(IUiDispatcher ui, IMcpOpenChart chart, McpTempoSources? sources, AudioFeatureStore? features = null)
{
    /// <summary>How many recording alignments are held for steps to quote.</summary>
    public const int MaxHeldAlignments = 8;

    /// <summary>How far either way the onset check of a recording alignment searches for each section's shift.</summary>
    public const double OnsetCheckSearchMs = 30_000;

    // The chart around a section the onset check also matches, each side.
    private const double OnsetCheckContextMs = 2000;

    private readonly AudioFeatureStore _features = features ?? new AudioFeatureStore();

    private readonly object _gate = new();
    private readonly List<(string Id, RecordingAlignmentProposal Proposal)> _alignments = [];
    private int _next;

    /// <summary>Where the default start silence is kept, null when the server was built without it.</summary>
    public IConfigurationService? Settings => sources?.Settings;

    /// <summary>The move Align beat grid to notes suggests, measured from the notes as the dialog measures them.</summary>
    public Task<object> BeatGridAlignmentAsync() => ui.InvokeAsync<object>(() =>
    {
        var project = McpChartScope.RequireProject(chart);
        if (project.Beats.Count < 2) throw new McpToolException("the chart has no beat grid");
        var estimate = BeatGridOffsetEstimator.Estimate(project);
        return estimate is null
            ? new { suggested = false, minOnsets = BeatGridOffsetEstimator.MinOnsets, locked = project.IsBeatMapLocked }
            : new
            {
                suggested = true,
                offsetMs = Math.Round(estimate.OffsetMs, 1),
                medianOffNowMs = Math.Round(estimate.MedianOffNowMs, 1),
                medianOffAfterMs = Math.Round(estimate.MedianOffAfterMs, 1),
                onsets = estimate.OnsetCount,
                locked = project.IsBeatMapLocked
            };
    });

    /// <summary>Estimate BPM's listen over the song audio (or a part of it): the tempo, its half and double, and the beat it starts on.</summary>
    public async Task<object> EstimateBpmAsync(EstimateBpmArgs args, CancellationToken cancellationToken = default)
    {
        await ui.InvokeAsync(() => McpChartScope.RequireProject(chart));
        var tempo = Require();
        if (args.FromMs.HasValue != args.ToMs.HasValue || args.FromMs >= args.ToMs || args.FromMs < 0)
            throw new McpToolException("give both fromMs and toMs, fromMs before toMs, or neither for the whole song");
        var audio = await ui.InvokeAsync(() =>
        {
            McpChartScope.RequireProject(chart);
            return tempo.AudioPath() ?? "";
        });
        var outcome = await tempo.Estimator.EstimateAsync(audio, args.FromMs, args.ToMs, cancellationToken);
        if (outcome.Estimate is not { } estimate) throw new McpToolException($"no tempo estimate: {Failure(outcome.Failure)}");
        return await ui.InvokeAsync<object>(() =>
        {
            var project = McpChartScope.RequireProject(chart);
            var beat = TempoEstimateApplier.StartBeatIndex([.. project.Beats], estimate.FromMs);
            return new
            {
                bpm = estimate.Bpm,
                half = estimate.Half,
                @double = estimate.Double,
                fromMs = estimate.FromMs,
                startsAt = project.Beats.Count > 0 ? new McpGrid(project.Beats).Spell(new FractionalPosition(beat)) : null,
                beatsHeard = estimate.BeatCount,
                locked = project.IsBeatMapLocked
            };
        });
    }

    /// <summary>
    ///     Fit the tab's tempo to the recording's analysis: per section its bars, confidence, notes, mean shift and whether
    ///     the dialog would tick it, held under an id for the <c>alignToRecording</c> step.
    /// </summary>
    public async Task<object> RecordingAlignmentAsync(RecordingAlignmentArgs args, CancellationToken cancellationToken = default)
    {
        await ui.InvokeAsync(() => McpChartScope.RequireProject(chart));
        var tempo = Require();
        var range = Range(args);
        // The service reads the chart on the calling thread, so the analysis starts on the UI thread like the dialog's.
        var analysis = await ui.InvokeAsync(() => tempo.Alignment.AnalyzeAsync(McpChartScope.RequireProject(chart), range, args.KeepAnchors,
            tempo.AudioPath(), cancellationToken, chart.ProjectPath.Length > 0 ? chart.ProjectPath : null));
        if (analysis.Proposal is not { } proposal) throw new McpToolException($"no alignment: {Failure(analysis.Failure)}");
        string id;
        lock (_gate)
        {
            id = $"align-{++_next}";
            _alignments.Add((id, proposal));
            if (_alignments.Count > MaxHeldAlignments) _alignments.RemoveAt(0);
        }

        var check = await OnsetCheckAsync(proposal, cancellationToken);
        return new
        {
            alignment = id,
            source = proposal.Source.ToString().ToLowerInvariant(),
            matchedAgainst = proposal.Source == RecordingAlignmentSource.Stems
                ? "the instrument stems on disk (guitar, bass, other, piano), summed"
                : "the song's mix",
            noMatchMeaning = $"a section under {RecordingAligner.LowConfidence} confidence did not match: its meanShiftMs is null, never 0",
            onsetCheck = check.Failure is null
                ? $"audioOffsetMs: each section's notes (every arrangement's hardest level) matched by search within ±{OnsetCheckSearchMs / 1000:0} s against the song's onsets; audio minus chart, null when there is no clear match"
                : $"no onset check: {check.Failure}",
            sections = proposal.Sections.Select((s, i) =>
            {
                var noMatch = !double.IsFinite(s.Confidence) || s.Confidence < RecordingAligner.LowConfidence;
                var audio = check.Matches.Count > i ? check.Matches[i] : null;
                return new
                {
                    index = s.Index,
                    name = s.Span.Name,
                    fromMeasure = s.Span.FirstBar,
                    toMeasure = s.Span.LastBar,
                    notes = s.NoteCount,
                    confidence = double.IsFinite(s.Confidence) ? Math.Round(s.Confidence, 3) : (double?)null,
                    noMatch,
                    meanShiftMs = !noMatch && double.IsFinite(s.MeanShiftMs) ? Math.Round(s.MeanShiftMs, 1) : (double?)null,
                    audioOffsetMs = audio?.OffsetMs is { } offset ? Math.Round(offset, 1) : (double?)null,
                    audioMatch = audio is null ? null : audio.OffsetMs is not null ? "matched" : audio.Ambiguous ? "ambiguous" : "noMatch",
                    audioConfidence = audio?.Confidence,
                    freeBeats = s.FreeBeats,
                    suggested = s.SuggestApply
                };
            }).ToList()
        };
    }

    // Each section's notes matched against the song's onsets by a wide search, so a drift of seconds shows even where the
    // alignment found nothing.
    private async Task<(IReadOnlyList<OffsetMatch?> Matches, string? Failure)> OnsetCheckAsync(RecordingAlignmentProposal proposal, CancellationToken ct)
    {
        var spans = await ui.InvokeAsync(() =>
        {
            var project = McpChartScope.RequireProject(chart);
            var beats = project.Beats;
            var grid = new McpGrid(beats);
            var onsets = project.Arrangements.Select(ChartLevels.Hardest).Where(l => l is not null)
                .SelectMany(l => l!.Notes.Select(n => n.Position).Concat(l.Chords.Select(c => c.Position)))
                .Select(grid.Ms).Distinct().Order().ToList();
            double At(int beat) => beats.Count == 0 ? 0 : beats[Math.Clamp(beat, 0, beats.Count - 1)].Time;
            return proposal.Sections.Select(s => onsets.Where(o => o >= At(s.Span.StartBeat) - OnsetCheckContextMs && o < At(s.Span.EndBeat) + OnsetCheckContextMs).ToList()).ToList();
        });
        try
        {
            var (_, song) = await McpAudioSource.LoadAsync(ui, chart, sources, _features, AudioFeatureStore.Song, ct);
            var heard = song.Onsets(AudioFeatureBand.All, 0, song.DurationMs).Select(o => o.TimeMs).ToList();
            return ([.. spans.Select(notes => (OffsetMatch?)ChartAudioOffsets.Match(notes, heard, OnsetCheckSearchMs))], null);
        }
        catch (McpToolException ex)
        {
            return ([], ex.Message);
        }
    }

    /// <summary>The analysis held under <paramref name="id" />.</summary>
    public RecordingAlignmentProposal Alignment(string id)
    {
        lock (_gate)
        {
            foreach (var (held, proposal) in _alignments)
            {
                if (string.Equals(held, id, StringComparison.Ordinal)) return proposal;
            }
        }

        throw new McpToolException($"no alignment \"{id}\" is held; read get_recording_alignment again");
    }

    private McpTempoSources Require() =>
        sources ?? throw new McpToolException("the tempo tools are not available in this DotCharter");

    private static RecordingAlignmentRange Range(RecordingAlignmentArgs args)
    {
        if (args.FromMeasure is { } bar)
        {
            return args.FromMs.HasValue || args.ToMs.HasValue
                ? throw new McpToolException("give fromMeasure, or fromMs and toMs, not both")
                : RecordingAlignmentRange.FromBarNumber(bar);
        }

        if (args.FromMs.HasValue != args.ToMs.HasValue || args.FromMs >= args.ToMs)
            throw new McpToolException("give both fromMs and toMs, fromMs before toMs, or neither for the whole song");
        return args.FromMs is { } from ? RecordingAlignmentRange.Span(from, args.ToMs!.Value) : RecordingAlignmentRange.WholeSong;
    }

    private static string Failure(TempoEstimateFailure failure) => failure switch
    {
        TempoEstimateFailure.NoAudio => "the song has no audio loaded",
        TempoEstimateFailure.DecodeFailed => "the audio could not be read",
        _ => "no steady tempo was heard"
    };

    private static string Failure(RecordingAlignmentFailure failure) => failure switch
    {
        RecordingAlignmentFailure.NoAudio => "the song has no audio loaded",
        RecordingAlignmentFailure.DecodeFailed => "the audio could not be read",
        RecordingAlignmentFailure.TooFewBeats => "the chart has no beat grid",
        RecordingAlignmentFailure.Locked => "the beat map is locked",
        RecordingAlignmentFailure.NothingToAlign => "every beat in that part is an anchor or outside it",
        _ => "the chart has no notes there to match against the recording"
    };
}
