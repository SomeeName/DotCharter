using DotCharter.Analysis.Features;
using DotCharter.Services.Ai.Match;
using DotCharter.Services.Audio.Dsp.Tones;
using DotCharter.Services.Audio.Features;
using DotCharter.Services.Editing.Tones;
using DotCharter.Tone.Diagnostics;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     What <c>match_tone_to_recording</c> reads: the tone (key), the arrangement (index AND name) whose notes play through
///     it, the measures (the whole arrangement when left out), the spans to report (<c>by</c>: section or phrase), the
///     stem (guitar when left out) and the level as <c>get_notes</c>.
/// </summary>
internal sealed record MatchToneArgs(string Key, int Arrangement, string ArrangementName, string? Stem = null, string? By = null, int? FromMeasure = null,
    int? ToMeasure = null, int? Level = null);

/// <summary>
///     <c>match_tone_to_recording</c>: plays the chart's own notes of a stretch through a project tone, offline (the
///     plucked-string synth of <c>render_tone_clip</c> on <see cref="IOfflineRigHost" />, never the live device), reads the
///     result's sound only (<see cref="StemSoundAnalysis" />, the same reading <see cref="StemAnalysis.SoundOf" /> gives,
///     without the pitch track nobody reads here), and compares it with the stem over the same time
///     (<see cref="ToneSoundMatch" />): a distance and plain directions for the whole stretch, each section or phrase and
///     each measure. Stems are read through the shared cache (<see cref="StemPitchTrackStore" />), never made. Writes no
///     file and changes nothing.
///     <para>
///         Only the snapshot (the tone, the notes, the measures) is taken on the UI thread; the stem read, the render and
///         the comparison run on the thread pool, so the app stays responsive while a match runs.
///     </para>
/// </summary>
internal sealed class McpToneMatchTool(IUiDispatcher ui, IMcpOpenChart chart, StemPitchTrackStore tracks, IOfflineRigHost? host,
    Func<float[], int, CancellationToken, StemSoundAnalysis>? readRender = null)
{
    // How the rendered tone is read. A seam so a test can see that the render is read for its sound only (the type says
    // so: a StemSoundAnalysis has no pitch track), never with the full StemAnalysis.
    private readonly Func<float[], int, CancellationToken, StemSoundAnalysis> _readRender = readRender ?? ((mono, rate, ct) => StemSoundAnalysis.Analyze(mono, rate, ct));

    /// <summary>The longest stretch one call plays.</summary>
    public const double MaxSeconds = 360;

    public async Task<object> ReadAsync(MatchToneArgs args, CancellationToken cancellationToken = default)
    {
        var phrases = args.By switch
        {
            null or "section" => false,
            "phrase" => true,
            _ => throw new McpToolException("by must be section or phrase")
        };

        var job = await ui.InvokeAsync(() => Prepare(args, phrases));
        return await Task.Run(() => Compare(job, args, phrases, cancellationToken), cancellationToken);
    }

    private Job Prepare(MatchToneArgs args, bool phrases)
    {
        var project = McpChartScope.RequireProject(chart);
        if (host is null) throw new McpToolException("the offline tone renderer is not available in this build");
        var tone = project.ToneDefinitions.FirstOrDefault(d => ToneKeyEdits.Same(d.Key, args.Key))
                   ?? throw new McpToolException($"the project has no tone with the key \"{args.Key}\"; see get_tones");
        var scope = McpChartScope.Open(chart, args.Arrangement, args.ArrangementName, args.Level);
        var (first, last) = scope.Measures(args.FromMeasure, args.ToMeasure);
        var (spans, measures) = McpStemSpans.Read(scope, phrases, first, last);
        var start = measures[0].StartMs;
        var end = measures[^1].EndMs;
        if ((end - start) / 1000 > MaxSeconds)
            throw new McpToolException($"measures {first} to {last} last {(end - start) / 1000:0} s; one call plays at most {MaxSeconds:0} s, so give fewer measures");
        var notes = ToneClipChartNotes.Collect(scope.Arrangement, scope.Level, scope.Project.Beats, start, end);
        if (notes.Notes.Count == 0) throw new McpToolException($"measures {first} to {last} have no notes to play through the tone");
        return new Job(scope, tone.Key, tone.Json, spans, measures, notes, McpStemSource.Declared(project), chart.ProjectPath, chart.AudioFile);
    }

    private object Compare(Job job, MatchToneArgs args, bool phrases, CancellationToken ct)
    {
        var (source, stem) = McpStemSource.Load(tracks, args.Stem ?? "guitar", job.Stems, job.ProjectPath, job.AudioFile, ct);
        var clip = ToneClipSource.FromChart(job.Notes, "the chart's notes");
        float[] wet;
        try
        {
            wet = new ToneClipRenderer(host!).RenderMono(clip, McpToneClipTool.Rig(job.Key, job.Json));
        }
        catch (InvalidOperationException e)
        {
            throw new McpToolException(e.Message);
        }

        var played = _readRender(wet, clip.SampleRate, ct);
        var offset = job.Notes.StartMs;
        Reading Read(double fromMs, double toMs) => new(played.SoundOf(fromMs - offset, toMs - offset), stem.SoundOf(fromMs, toMs));

        var whole = Read(job.Notes.StartMs, job.Notes.EndMs);
        return new
        {
            key = job.Key,
            arrangement = job.Scope.ArrangementIndex,
            arrangementName = job.Scope.Arrangement.Name,
            stem = source.Name,
            by = phrases ? "phrase" : "section",
            fromMeasure = job.Measures[0].Measure,
            toMeasure = job.Measures[^1].Measure,
            match = Verdict(whole),
            tone = Sound(whole.Tone),
            recording = Sound(whole.Recording),
            spans = job.Spans.Select(s => Row(new { name = s.Name, fromMeasure = s.FirstMeasure, toMeasure = s.LastMeasure }, Read(s.StartMs, s.EndMs))).ToList(),
            measures = job.Measures.Select(m => Row(new { measure = m.Measure }, Read(m.StartMs, m.EndMs))).ToList(),
            note = "The chart's notes played by the plucked-string synth through the tone (as converted for DotCharter's rig), read like the stem. " +
                   "distance: 0 the same to 1 far apart. Directions turn the tone towards the recording; gain also brightens, so turn gain first and match again before treble."
        };
    }

    private static object Row(object where, Reading reading) => new { where, match = Verdict(reading) };

    private static object Verdict(Reading reading)
    {
        if (reading.Tone is null || reading.Recording is null)
            return new { silent = reading.Tone is null ? reading.Recording is null ? "both" : "tone" : "recording" };
        var verdict = ToneSoundMatch.Compare(reading.Tone, reading.Recording);
        return new { distance = verdict.Distance, directions = verdict.Directions };
    }

    private static object? Sound(StemSoundSummary? s) => s is null
        ? null
        : new
        {
            drive = Math.Round(s.Drive, 2),
            brightnessHz = Math.Round(s.BrightnessHz),
            modulation = Math.Round(s.Modulation, 2),
            echo = Math.Round(s.Echo, 2),
            spectrumDb = StemSoundProfile.Bands.Select((b, i) => new { band = b.Name, db = Math.Round(s.SpectrumDb[i], 1) }).ToList()
        };

    private sealed record Reading(StemSoundSummary? Tone, StemSoundSummary? Recording);

    private sealed record Job(McpChartScope Scope, string Key, string Json, List<McpStemSpan> Spans, List<McpStemMeasure> Measures, ToneClipChartRange Notes,
        List<Stem> Stems, string ProjectPath, string? AudioFile);
}
