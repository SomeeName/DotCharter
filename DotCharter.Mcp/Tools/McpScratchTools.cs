using System.Text.Json;
using System.Text.Json.Nodes;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Tone.Diagnostics;

namespace DotCharter.Mcp.Tools;

/// <summary>
///     The scratch tools: open_scratch copies the open project into memory, apply_scratch_steps runs propose_steps
///     steps on the copy, scratch_to_proposal turns every step run there into one normal held proposal against the live
///     chart, and close_scratch drops the copy. The read tools take the scratch's id to read the copy instead
///     (<see cref="McpScratchChart" />). A scratch never touches the live project, its undo history or the disk. Everything
///     here runs on the UI thread, like the reads, so a read never meets a scratch half-changed.
/// </summary>
internal sealed class McpScratchTools(ChartScratchStore store, IUiDispatcher ui, IMcpOpenChart chart, McpProposalTools propose,
    ChartOperationRegistry operations)
{
    // The reads that read the chart; each takes an optional scratch id and then reads that copy instead.
    private static readonly HashSet<string> Reads = new(StringComparer.Ordinal)
    {
        "get_project", "get_beats", "get_structure", "get_events", "get_sounds", "get_notes", "get_chord_templates", "get_anchors",
        "get_hand_shapes", "find_marker_crossings", "get_findings", "get_tones", "get_tone", "get_tone_summary", "get_tone_levels", "get_tone_slots", "get_tone_changes", "get_tone_export_preview",
        "get_song_metadata", "get_audio_check_spots", "get_annotations", "get_bookmarks", "get_lyrics", "arrangement_overview",
        "compare_structure", "compare_tones", "compare_chord_names", "compare_fhp", "diff_arrangements", "get_link_groups",
        "find_link_suggestions", "find_near_repeats", "preview_sync", "get_range", "get_measure_view", "score_playability", "suggest_anchors", "get_fingering_summary", "get_level_counts", "get_song_form", "render_measures",
        "get_tab", "diff_tab", "compare_arrangements", "get_beat_grid_alignment", "get_export_preview"
    };

    // Between a scratch's id and the cursor its read gave out; no cursor of the live chart holds it.
    private const char CursorMark = '|';

    /// <summary>True for a chart read that takes the optional scratch argument.</summary>
    public static bool IsScratchRead(string tool) => Reads.Contains(tool);

    /// <summary>A chart read's schema with the optional scratch argument added.</summary>
    public static JsonElement WithScratchArgument(JsonElement schema)
    {
        var node = JsonNode.Parse(schema.GetRawText())!.AsObject();
        // The open_scratch description says what it is; one short field keeps the tool list small.
        node["properties"]!.AsObject()["scratch"] = new JsonObject { ["type"] = "string" };
        return JsonSerializer.SerializeToElement(node, McpJson.Options);
    }

    /// <summary>The scratch id a chart read names, with <paramref name="rest" /> its arguments without it; null when it names none.</summary>
    public static string? TakeScratchId(string arguments, out string rest)
    {
        rest = arguments;
        if (JsonNode.Parse(arguments) is not JsonObject args || !args.TryGetPropertyValue("scratch", out var id)) return null;
        if (id is not JsonValue value || !value.TryGetValue<string>(out var text))
            throw new McpToolException("malformed arguments: scratch must be a scratch id from open_scratch");
        args.Remove("scratch");
        rest = args.ToJsonString(McpJson.Options);
        return text;
    }

    /// <summary>
    ///     The <paramref name="cursor" /> a chart read was given, without the scratch id a scratch read marks its cursors
    ///     with, so a cursor only pages the chart it came from: a scratch's on that scratch, the live chart's on the live chart.
    /// </summary>
    public static string? ChartCursor(string? cursor, string? scratch)
    {
        if (cursor is null) return null;
        var mark = cursor.IndexOf(CursorMark, StringComparison.Ordinal);
        var from = mark < 0 ? null : cursor[..mark];
        if (string.Equals(from, scratch, StringComparison.Ordinal)) return mark < 0 ? cursor : cursor[(mark + 1)..];
        throw new McpToolException(from is null
            ? "the cursor came from the live chart, not this scratch; read again without it"
            : $"the cursor came from scratch \"{from}\"; pass that scratch, or read again without the cursor");
    }

    /// <summary>The read's <paramref name="arguments" /> with their own cursor argument, if any, put through <see cref="ChartCursor" />.</summary>
    public static string WithChartCursor(string arguments, string? scratch)
    {
        if (JsonNode.Parse(arguments) is not JsonObject args || args["cursor"] is not JsonValue value || !value.TryGetValue<string>(out var cursor))
            return arguments;
        args["cursor"] = ChartCursor(cursor, scratch);
        return args.ToJsonString(McpJson.Options);
    }

    /// <summary>A scratch read's answer <paramref name="text" /> with its nextCursor marked with the scratch id.</summary>
    public static string MarkCursor(string text, string? scratch)
    {
        if (scratch is null || !text.Contains("\"nextCursor\":\"", StringComparison.Ordinal)) return text;
        if (JsonNode.Parse(text) is not JsonObject root || root["nextCursor"] is not JsonValue value || !value.TryGetValue<string>(out var next))
            return text;
        root["nextCursor"] = scratch + CursorMark + next;
        return root.ToJsonString(McpJson.Options);
    }

    /// <summary>
    ///     apply_scratch_steps' scratch id, with <paramref name="steps" /> its arguments as propose_steps takes them (revision 0),
    ///     so the steps decode as propose_steps' do and a malformed one comes back with its example.
    /// </summary>
    public static string SplitStepsArguments(string arguments, out string steps)
    {
        if (JsonNode.Parse(arguments) is not JsonObject args || args["scratch"] is not JsonValue id || !id.TryGetValue<string>(out var scratch))
            throw new McpToolException("malformed arguments: scratch must be a scratch id from open_scratch");
        if (args.ContainsKey("projectRevision") || args.ContainsKey("dryRun"))
            throw new McpToolException("malformed arguments: apply_scratch_steps takes only scratch and steps");
        args.Remove("scratch");
        args["projectRevision"] = 0;
        steps = args.ToJsonString(McpJson.Options);
        return scratch;
    }

    public Task<object> OpenAsync(string source) => ui.InvokeAsync<object>(() =>
    {
        var project = McpChartScope.RequireProject(chart);
        var media = new ChartScratchMedia(chart.AudioLengthMs, chart.AudioFile, chart.ProjectPath);
        var scratch = store.Open(source, project, out var refusal, media) ?? throw new McpToolException(refusal!);
        return new
        {
            scratch = scratch.Id,
            projectRevision = scratch.Project.GetRevision(),
            idleMinutes = ChartScratchStore.IdleLimit.TotalMinutes,
            maxOpen = ChartScratchStore.MaxOpen
        };
    });

    public Task<object> ApplyAsync(string source, ApplyScratchStepsArgs a) => ui.InvokeAsync<object>(() =>
    {
        var scratch = Require(source, a.Scratch);
        var grid = new McpGrid(scratch.Project.Beats);
        var rejections = scratch.Apply(propose.BuildSteps(grid, a.Steps, scratch.Project.Bpm, out var spelled), operations);
        if (rejections.Count > 0) return McpProposalTools.Answer(spelled, ChartProposalVerdict.Refused(rejections), a.Steps);
        var ids = scratch.StepIds;
        return new { status = "applied", scratch = scratch.Id, steps = ids.Count, stepIds = ids.Skip(ids.Count - a.Steps.Length), projectRevision = scratch.Project.GetRevision() };
    });

    public Task<object> UndoAsync(string source, UndoScratchStepArgs a) => ui.InvokeAsync<object>(() =>
    {
        var scratch = Require(source, a.Scratch);
        var drops = scratch.Undo(a.Step, operations, out var refusal) ?? throw new McpToolException(refusal!);
        return State("undone", scratch, drops);
    });

    public Task<object> SnapshotAsync(string source, ScratchPointArgs a) => ui.InvokeAsync<object>(() =>
    {
        var scratch = Require(source, a.Scratch);
        if (string.IsNullOrWhiteSpace(a.Name) || a.Name.Length > 64) throw new McpToolException("malformed arguments: name must be 1 to 64 characters");
        if (scratch.Snapshot(a.Name) is { } refusal) throw new McpToolException(refusal);
        return new { scratch = scratch.Id, snapshot = a.Name, steps = scratch.Steps.Count, snapshots = scratch.Snapshots.Order(StringComparer.Ordinal) };
    });

    public Task<object> RestoreAsync(string source, ScratchPointArgs a) => ui.InvokeAsync<object>(() =>
    {
        var scratch = Require(source, a.Scratch);
        if (!scratch.Restore(a.Name))
            throw new McpToolException($"the scratch has no restore point \"{a.Name}\"; it has: {string.Join(", ", scratch.Snapshots.Order(StringComparer.Ordinal))}");
        return State("restored", scratch, []);
    });

    // The scratch after an undo or a restore: its steps by id, and the steps that failed on the rerun, as rejections are.
    private static object State(string status, ChartScratch scratch, IReadOnlyList<ChartScratchDrop> drops) => new
    {
        status,
        scratch = scratch.Id,
        stepIds = scratch.StepIds,
        dropped = drops.Select(d => new { step = d.Step, code = d.Rejection.Code, reason = d.Rejection.Reason }),
        projectRevision = scratch.Project.GetRevision()
    };

    public Task<object> ToProposalAsync(string source, ScratchToProposalArgs a) =>
        propose.ProposeBuiltStepsAsync(source, live =>
        {
            var steps = Require(source, a.Scratch).ProposalSteps(live, operations, out var refusal);
            return (steps, refusal);
        }, a.DryRun == true);

    public object Close(string source, ScratchArgs a) => store.Close(source, a.Scratch)
        ? new { scratch = a.Scratch, closed = true }
        : throw Missing(a.Scratch);

    /// <summary>The scratch for a read: the client's own, open and not expired, or a tool error.</summary>
    public ChartScratch Require(string source, string id) => store.Get(source, id) ?? throw Missing(id);

    private static McpToolException Missing(string id) => new(
        $"there is no open scratch \"{id}\": it was closed, or dropped after {ChartScratchStore.IdleLimit.TotalMinutes:0} idle minutes or a restart; call open_scratch");
}

/// <summary>
///     A scratch seen as the open chart, so every read tool reads it unchanged: its project; the audio, its stems and the
///     project file of the project it was copied from (the live chart's while that project is open, else as they were at
///     open_scratch); and the live chart's state and shown levels (by arrangement index).
/// </summary>
internal sealed class McpScratchChart(ChartScratch scratch, IMcpOpenChart live) : IMcpOpenChart
{
    /// <summary>The scratch's id, so a read that writes files keeps them apart from the live chart's.</summary>
    public string Id => scratch.Id;

    public ChartProject? Project => scratch.Project;

    public string ProjectPath => FromLive ? live.ProjectPath : scratch.Media.ProjectPath;

    public double AudioLengthMs => FromLive ? live.AudioLengthMs : scratch.Media.AudioLengthMs;

    public string AudioFile => FromLive ? live.AudioFile : scratch.Media.AudioFile;

    // The live chart is still the project the scratch was copied from.
    private bool FromLive => string.Equals(live.Project?.ProjectId, scratch.ProjectId, StringComparison.Ordinal);

    public McpAppState State => live.State;

    public int ShownLevel(Arrangement arrangement)
    {
        var index = scratch.Project.Arrangements.IndexOf(arrangement);
        return live.Project is { } project && index >= 0 && index < project.Arrangements.Count ? live.ShownLevel(project.Arrangements[index]) : 0;
    }
}

/// <summary>Steps to run on a scratch, as propose_steps takes them.</summary>
internal sealed record ApplyScratchStepsArgs(string Scratch, ChartStepArg[] Steps);

/// <summary>A scratch to turn into one proposal; dryRun checks it and holds nothing.</summary>
internal sealed record ScratchToProposalArgs(string Scratch, bool? DryRun = null);

/// <summary>A step to take back by id; the last one when none is named.</summary>
internal sealed record UndoScratchStepArgs(string Scratch, string? Step = null);

/// <summary>A named restore point of one scratch.</summary>
internal sealed record ScratchPointArgs(string Scratch, string Name);

/// <summary>One scratch by id.</summary>
internal sealed record ScratchArgs(string Scratch);
