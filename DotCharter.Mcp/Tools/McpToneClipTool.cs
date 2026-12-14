using DotCharter.Services.Ai.Match;
using DotCharter.Services.Audio.Dsp.Tones;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Editing.Tones;
using DotCharter.Tone.Audio.Dsp.RsToneConversion;
using DotCharter.Tone.Audio.Dsp.Tones;
using DotCharter.Tone.Diagnostics;
using DotCharter.Tone.Infrastructure.Storage;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     <c>render_tone_clip</c>: renders a few seconds of a DI recording, or the stock riff when there is none,
///     through a project tone and through a proposed edit of it, to WAV files an AI app can analyse, with a short
///     summary of each (<see cref="ToneClipSummary" />). The tones are read on the UI thread; the render runs off it on
///     the device-less offline engine (<see cref="IOfflineRigHost" />), never the live audio device, so nothing plays
///     aloud. The files go into the project's <c>export/tone-clips/</c> folder, or a temp folder the answer names when
///     the project has no file yet. Changes no chart data.
/// </summary>
internal sealed class McpToneClipTool(IUiDispatcher ui, IMcpOpenChart chart, ChartProposalHost proposals, IOfflineRigHost? host)
{
    /// <summary>The clip's length when the call names none.</summary>
    public const double DefaultSeconds = 4;

    /// <summary>The longest clip.</summary>
    public const double MaxSeconds = 10;

    /// <summary>The folder under <c>export/</c> the clips go into.</summary>
    public const string FolderName = "tone-clips";

    private const double MinSeconds = 0.5;

    public async Task<object> RenderAsync(RenderToneClipArgs a)
    {
        if (a.Proposal is not null && a.Edit is not null) throw new McpToolException("give proposal or edit, not both");
        var byBars = a.FromMeasure is not null || a.ToMeasure is not null;
        if (byBars && (a.Seconds is not null || a.FromMs is not null))
            throw new McpToolException("give the clip in measures (fromMeasure, toMeasure) or by fromMs and seconds, not both");
        var seconds = a.Seconds ?? DefaultSeconds;
        if (seconds is < MinSeconds or > MaxSeconds) throw new McpToolException($"seconds must be from {MinSeconds} to {MaxSeconds}");

        var job = await ui.InvokeAsync(() => Prepare(a, byBars));
        return await Task.Run(() => Render(job, a, job.Bars?.Seconds ?? seconds));
    }

    private Job Prepare(RenderToneClipArgs a, bool byBars)
    {
        var project = McpChartScope.RequireProject(chart);
        if (host is null) throw new McpToolException("the offline tone renderer is not available in this build");
        ToneProposalRequest? request = null;
        var key = a.Key;
        if (a.Proposal is { } id)
        {
            var held = proposals.List().FirstOrDefault(p => p.Id == id)
                       ?? throw new McpToolException($"there is no proposal \"{id}\"; see list_proposals");
            if (held is not { Kind: ChartProposalKind.ToneEdit, Status: ChartProposalStatus.Held, Tone: { } tone })
                throw new McpToolException($"\"{id}\" is not a propose_tone_edit proposal that is still waiting for review");
            if (key is not null && !ToneKeyEdits.Same(key, tone.Request.Key))
                throw new McpToolException($"\"{id}\" is about the tone \"{tone.Request.Key}\", not \"{key}\"");
            request = tone.Request;
            key = tone.Request.Key;
        }

        if (key is null) throw new McpToolException("name the tone with key, or give a proposal");
        var current = project.ToneDefinitions.FirstOrDefault(d => ToneKeyEdits.Same(d.Key, key))
                      ?? throw new McpToolException($"the project has no tone with the key \"{key}\"; see get_tones");
        if (a.Edit is { } edit)
        {
            request = new ToneProposalRequest(current.Key)
            {
                Revision = ToneRevisions.Of(current),
                VolumeDb = edit.VolumeDb,
                Gear = edit.Gear is null
                    ? null
                    : [.. edit.Gear.Select(g => new ToneGearProposal(g.Slot, g.Gear, g.Knobs is null ? null : [.. g.Knobs.Select(k => new ToneKnobProposal(k.Knob, k.Value))], g.Remove))]
            };
        }

        string? proposed = null;
        if (request is not null)
        {
            var copy = ChartProjectCloner.Clone(project, retainIdentities: true);
            var after = ToneEditPreview.After(copy, request, out var rejection);
            proposed = after?.Json ?? throw new McpToolException(a.Proposal is null
                ? $"the edit would be refused ({rejection?.Code}): {rejection?.Reason}"
                : $"the proposal no longer fits the tone ({rejection?.Code}): {rejection?.Reason}");
        }

        var di = a.Di is null ? null : McpFilePaths.ExistingFile(chart.ProjectPath, a.Di);
        return new Job(project.ProjectId, current.Key, current.Json, proposed, di, ClipFolder(chart, project.ProjectId), string.IsNullOrWhiteSpace(chart.ProjectPath),
            byBars ? BarRange(chart, a) : null);
    }

    /// <summary>Where tone clips go: the project's <c>export/tone-clips/</c>, or a temp folder when the project has no file yet.</summary>
    internal static string ClipFolder(IMcpOpenChart chart, string projectId) => string.IsNullOrWhiteSpace(chart.ProjectPath)
        ? Path.Combine(Path.GetTempPath(), "DotCharter tone clips", SafeFileName.Make(projectId))
        : Path.Combine(McpFilePaths.ExportFolder(chart.ProjectPath), FolderName);

    /// <summary>The bars as a stretch of the song's time and the notes in it, read on the UI thread.</summary>
    internal static ToneClipChartRange BarRange(IMcpOpenChart chart, RenderToneClipArgs a)
    {
        if (a.Arrangement is not { } index || a.ArrangementName is not { } name)
            throw new McpToolException("name the arrangement with arrangement (its index) and arrangementName when giving measures; see get_project");
        var scope = McpChartScope.Open(chart, index, name, a.Level);
        if (scope.Grid.MeasureCount == 0) throw new McpToolException("the chart has no beat map, so it has no measures to play");
        var (first, last) = scope.Measures(a.FromMeasure, a.ToMeasure);
        var start = scope.Grid.Ms(new FractionalPosition(scope.Grid.MeasureStartBeat(first)));
        var end = scope.Grid.Ms(new FractionalPosition(scope.Grid.MeasureEndBeat(last)));
        var seconds = (end - start) / 1000;
        if (seconds is < MinSeconds or > MaxSeconds)
            throw new McpToolException($"measures {first} to {last} last {seconds:0.0} s; a clip is from {MinSeconds} to {MaxSeconds} s, so give fewer or more measures");
        return ToneClipChartNotes.Collect(scope.Arrangement, scope.Level, scope.Project.Beats, start, end);
    }

    private object Render(Job job, RenderToneClipArgs a, double seconds)
    {
        ToneClipSource source;
        try
        {
            source = (job.Bars, job.Di) switch
            {
                ({ } bars, null) => ToneClipSource.FromChart(bars,
                    $"the chart's {bars.Notes.Count} notes of measures {a.FromMeasure ?? 1} to {a.ToMeasure ?? a.FromMeasure ?? 1}, played by the plucked-string synth"),
                ({ } bars, { } di) => ToneClipSource.FromDi(di, bars.StartMs, seconds),
                (null, null) => ToneClipSource.Stock(seconds),
                (null, { } di) => ToneClipSource.FromDi(di, a.FromMs ?? 0, seconds)
            };
        }
        catch (Exception e) when (e is InvalidDataException or IOException)
        {
            throw new McpToolException($"the DI recording cannot be read: {e.Message}");
        }

        var versions = new List<ToneClipVersion> { new("current", Rig(job.Key, job.Current)) };
        if (job.Proposed is { } proposed) versions.Add(new ToneClipVersion("proposed", Rig(job.Key, proposed)));
        IReadOnlyList<ToneClip> clips;
        try
        {
            clips = new ToneClipRenderer(host!).Render(source, versions, job.Folder, job.Key);
        }
        catch (InvalidOperationException e)
        {
            throw new McpToolException(e.Message);
        }

        var current = clips.Single(c => c.Label == "current").Summary;
        var after = clips.FirstOrDefault(c => c.Label == "proposed")?.Summary;
        return new
        {
            projectId = job.ProjectId,
            key = job.Key,
            source = source.Kind switch { ToneClipSourceKind.Di => "di", ToneClipSourceKind.Chart => "chart", _ => "stock" },
            sourceNote = source.Description,
            sampleRate = source.SampleRate,
            seconds = Math.Round(source.Mono.Length / (double)source.SampleRate, 3),
            folder = job.Folder,
            temporaryFolder = job.Temporary,
            clips = clips.Select(c => new { label = c.Label, path = c.Path, summary = c.Summary }).ToList(),
            difference = after is null
                ? null
                : new
                {
                    rmsDb = Math.Round(after.RmsDb - current.RmsDb, 2),
                    peakDb = Math.Round(after.PeakDb - current.PeakDb, 2),
                    centroidHz = Math.Round(after.CentroidHz - current.CentroidHz, 1),
                    bands = after.Bands.Zip(current.Bands, (p, c) => new { name = p.Name, levelDb = Math.Round(p.LevelDb - c.LevelDb, 2) }).ToList()
                },
            note = "Rendered offline through the tone as converted for DotCharter's rig, before the app's loudness levelling of a song's tones; " +
                   "nothing played aloud. Files of the same name are replaced on the next call."
        };
    }

    /// <summary>The rig a project tone converts to, as the clips render it.</summary>
    internal static DcRigPreset Rig(string key, string json) => RsToneJsonParser.TryParse(json, out var tone)
        ? new RsToneConverter().ConvertFilled(tone!, out _)
        : throw new McpToolException($"the body of the tone \"{key}\" cannot be read");

    private sealed record Job(string ProjectId, string Key, string Current, string? Proposed, string? Di, string Folder, bool Temporary,
        ToneClipChartRange? Bars);
}
