using DotCharter.Services.Ai.Match;
using DotCharter.Services.Audio.Dsp.Tones;
using DotCharter.Services.Editing.Tones;
using DotCharter.Services.Export.Audio;
using DotCharter.Tone.Audio.Dsp.Tones;
using DotCharter.Tone.Audio.Tonelab;
using DotCharter.Tone.Diagnostics;
using DotCharter.Tone.Infrastructure.Storage;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     <c>measure_game_tone</c>: sends a project tone to the running game the way the in-game preview does,
///     plays the stock riff or the chart's notes of a few bars through it, records what the game makes of it
///     (<see cref="GameToneCheck" /> over <see cref="IGameToneRenderer" />) and answers loudness, the five bands and
///     drive. With <c>compareRig</c> the same clip also goes through DotCharter's rig on the offline engine, whole and
///     with each pedal or rack left out, and the answer says where the two differ and which piece explains it.
///     It attaches to a game that is already running and never starts one (<c>start_game_session</c> does), waits out a game
///     that is starting or restarts itself after a failed tone load, pauses a live in-game preview for the take and puts it
///     back, and refuses a take the game did not confirm it played the tone for; it changes no chart data and puts the
///     game's own tone back.
/// </summary>
internal sealed class McpGameToneTool(IUiDispatcher ui, IMcpOpenChart chart, Func<IGameToneRenderer?>? game, IOfflineRigHost? host)
{
    /// <summary>The clip's length when the call names none.</summary>
    public const double DefaultSeconds = 4;

    /// <summary>The longest clip.</summary>
    public const double MaxSeconds = 10;

    private const double MinSeconds = 0.5;

    public async Task<object> MeasureAsync(MeasureGameToneArgs a)
    {
        var byBars = a.FromMeasure is not null || a.ToMeasure is not null;
        if (byBars && a.Seconds is not null) throw new McpToolException("give the clip in measures (fromMeasure, toMeasure) or by seconds, not both");
        var seconds = a.Seconds ?? DefaultSeconds;
        if (seconds is < MinSeconds or > MaxSeconds) throw new McpToolException($"seconds must be from {MinSeconds} to {MaxSeconds}");

        var job = await ui.InvokeAsync(() => Prepare(a, byBars));
        var renderer = game?.Invoke() ?? throw new McpToolException(Reason(GameRenderRefusals.NoRenderer));
        if (a.CompareRig && host is not { IsAvailable: true })
            throw new McpToolException("compareRig needs the offline tone renderer, which is not available in this build");

        var source = job.Bars is { } bars
            ? ToneClipSource.FromChart(bars, $"the chart's {bars.Notes.Count} notes of measures {a.FromMeasure ?? 1} to {a.ToMeasure ?? a.FromMeasure ?? 1}, played by the plucked-string synth")
            : ToneClipSource.Stock(seconds);
        var check = new GameToneCheck(renderer);
        var take = await check.RecordAsync(job.Tone, source, CancellationToken.None);
        if (take.Refusal is { } refusal)
            throw new McpToolException($"the game cannot play the tone now ({refusal}): {Reason(refusal)}{(take.Detail.Length > 0 ? " (" + take.Detail + ")" : "")}");

        string? clip = null;
        if (a.SaveClip) clip = Save(job, take);
        var comparison = a.CompareRig ? await Task.Run(() => GameToneCheck.CompareWithRig(new ToneClipRenderer(host!), job.Tone, source, take)) : null;
        return new
        {
            projectId = job.ProjectId,
            key = job.Key,
            source = source.Kind == ToneClipSourceKind.Chart ? "chart" : "stock",
            sourceNote = source.Description,
            sampleRate = take.SampleRate,
            seconds = Math.Round(take.Samples!.Length / (double)take.SampleRate, 3),
            measuredFromSeconds = Math.Round(take.MeasuredFrom / (double)take.SampleRate, 3),
            game = take.Measures,
            clip,
            comparison,
            note = comparison is null
                ? "Recorded from the running game through the in-game preview's route; the game's own tone was put back. Drive is 0 clean to 1 heavily driven. " +
                  "The measures start at measuredFromSeconds, where the tone had switched in."
                : "comparison is DotCharter's rig minus the game: eq compares the two EQ curves with the level taken out; pieces says how close DotCharter comes " +
                  "with each pedal or rack left out (explains: the share of the gap that closes); suspect names a piece that closes at least half of it."
        };
    }

    private Job Prepare(MeasureGameToneArgs a, bool byBars)
    {
        var project = McpChartScope.RequireProject(chart);
        var current = project.ToneDefinitions.FirstOrDefault(d => ToneKeyEdits.Same(d.Key, a.Key))
                      ?? throw new McpToolException($"the project has no tone with the key \"{a.Key}\"; see get_tones");
        if (!RsToneJsonParser.TryParse(current.Json, out var tone)) throw new McpToolException($"the body of the tone \"{current.Key}\" cannot be read");
        var bars = byBars
            ? McpToneClipTool.BarRange(chart, new RenderToneClipArgs(Arrangement: a.Arrangement, ArrangementName: a.ArrangementName,
                FromMeasure: a.FromMeasure, ToMeasure: a.ToMeasure, Level: a.Level))
            : null;
        return new Job(project.ProjectId, current.Key, tone!, McpToneClipTool.ClipFolder(chart, project.ProjectId), bars);
    }

    private static string Save(Job job, GameToneTake take)
    {
        Directory.CreateDirectory(job.Folder);
        var path = Path.Combine(job.Folder, SafeFileName.Make($"{job.Key} game") + ".wav");
        var samples = new short[take.Samples!.Length * 2];
        for (var i = 0; i < take.Samples.Length; i++)
        {
            var v = float.IsFinite(take.Samples[i]) ? take.Samples[i] : 0f;
            samples[2 * i] = samples[2 * i + 1] = (short)Math.Round(Math.Clamp(v, -1f, 1f) * short.MaxValue);
        }

        PcmAudioLoader.WriteWav(path, new PcmAudio(samples, 2, take.SampleRate));
        return path;
    }

    /// <summary>What a refusal code means, in words an AI app can pass on.</summary>
    internal static string Reason(string refusal) => refusal switch
    {
        GameRenderRefusals.NoRenderer => "this build cannot reach the game",
        GameRenderRefusals.NotReady => "the game is not running with the in-game preview, or did not become ready in time; start it with start_game_session (this tool never starts it)",
        GameRenderRefusals.LivePreview => "another take is being recorded through the game; try again when it is done",
        GameRenderRefusals.GameOwnDevice => "the game was started with its own audio device, so DotCharter cannot feed it a clip",
        GameRenderRefusals.NoAudioRing => "the game's audio exchange is not there or has not started",
        GameRenderRefusals.ToneRefused => "the game refused the tone",
        GameRenderRefusals.ToneNotLoaded => "the game did not confirm that it plays the tone, so it may be playing its fallback tone; nothing was measured",
        GameRenderRefusals.ToneNotHeard => "the whole take was the game's quiet, unprocessed path, so the tone never switched in; nothing was measured",
        GameRenderRefusals.ToneHeardTooLate => "the tone switched in so late that less than a second of the clip was left; nothing was measured, try a longer clip",
        GameRenderRefusals.Interrupted => "a live in-game preview started while the clip was playing",
        GameRenderRefusals.Stalled => "the game stopped answering while the clip was playing",
        _ => "the game did not play the clip"
    };

    private sealed record Job(string ProjectId, string Key, RsTone Tone, string Folder, ToneClipChartRange? Bars);
}
