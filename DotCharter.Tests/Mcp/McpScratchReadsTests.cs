using System.Text.Json;
using System.Text.RegularExpressions;
using DotCharter.Tests.Services.Editing.Proposals;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     Every chart read takes <c>scratch</c> through the one shared route (#1408): with it the read answers from the
///     scratch copy, even once the live chart is closed, and shows the steps run there; without it the read answers from
///     the live chart, which the scratch never changes. A scratch read's cursors page only that scratch.
/// </summary>
public sealed class McpScratchReadsTests
{
    private static readonly object Lead = new { arrangement = 0, arrangementName = "Lead" };

    // The read-only tools that read no chart (or the live editor and its history only), so they take no scratch.
    private static readonly HashSet<string> NotChartReads =
    [
        "ping", "wait_idle", "wait_proposal", "get_selection", "get_changes", "get_finding_codes", "get_charting_rules", "get_gear_catalog", "search_tones", "get_riffs",
        "get_mixer", "estimate_bpm", "get_recording_alignment", "get_audio_features", "get_tempo_curve", "get_audio_offsets", "check_stem_notes", "probe_stem_pitch", "find_stem_gaps", "suggest_stem_sustains", "find_stem_mutes", "stem_technique_hints", "check_stem_rhythm", "get_stem_sound", "match_tone_to_recording", "list_proposals", "get_proposal_conflicts", "get_proposal_pictures", "list_operations", "describe_op", "get_showlights"
    ];

    // The reads whose answer must show the scratch's steps (a new section, a wider anchor) over the minimal calls' span.
    private static readonly string[] ShowTheSteps =
    [
        "get_structure", "get_events", "get_anchors", "get_range", "get_measure_view", "score_playability", "get_findings", "compare_arrangements"
    ];

    [Fact]
    public async Task Every_chart_read_takes_scratch_and_every_other_read_does_not()
    {
        await using var rig = await McpTestRig.StartAsync();

        var tools = await rig.Client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken);
        var reads = tools.Where(t => t.ProtocolTool.Annotations?.ReadOnlyHint == true).ToList();
        var withScratch = reads.Where(t => t.JsonSchema.GetProperty("properties").TryGetProperty("scratch", out _)).Select(t => t.Name).ToHashSet();

        var missing = reads.Select(t => t.Name).Where(n => !withScratch.Contains(n) && !NotChartReads.Contains(n)).ToList();
        var extra = withScratch.Where(NotChartReads.Contains).ToList();
        Assert.True(missing.Count == 0, "chart reads without scratch: " + string.Join(", ", missing));
        Assert.True(extra.Count == 0, "non-chart reads with scratch: " + string.Join(", ", extra));
    }

    [Fact]
    public async Task Each_chart_read_answers_from_the_scratch_when_asked_and_from_the_live_chart_otherwise()
    {
        var fixture = new ChartProposalFixture();
        CopyEditsStepProposalTests.MakeLeadClean(fixture);
        // A second arrangement, so the comparisons have something to compare.
        var rhythm = new Arrangement { Name = "Rhythm", Tuning = fixture.Arrangement.Tuning };
        rhythm.Levels.Add(new ChartLevel());
        fixture.Project.Arrangements.Add(rhythm);
        var images = new McpRenderMeasuresToolTests.SpyImages();
        await using var rig = await McpTestRig.StartAsync(fixture, images: images);
        var tools = await rig.Client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken);
        var reads = tools.Where(t => t.ProtocolTool.Annotations?.ReadOnlyHint == true && t.JsonSchema.GetProperty("properties").TryGetProperty("scratch", out _))
            .Select(t => t.Name).ToHashSet();
        var calls = DotCharterMcpServerTests.MinimalCalls().Where(c => reads.Contains(c.Tool)).Select(c => (c.Tool, Args: Args(c.Args))).ToList();
        Assert.Equal(reads.Count, calls.Count);

        var live = new Dictionary<string, (string Text, bool IsError)>();
        foreach (var (tool, args) in calls) live[tool] = await rig.CallAsync(tool, args);
        var scratch = (await rig.ReadAsync("open_scratch")).GetProperty("scratch").GetString()!;
        var copy = new Dictionary<string, (string Text, bool IsError)>();
        foreach (var (tool, args) in calls) copy[tool] = await rig.CallAsync(tool, With(args, scratch));

        var applied = await rig.ReadAsync("apply_scratch_steps", new
        {
            scratch,
            steps = new object[]
            {
                new { op = "addPhrase", arrangement = Lead, at = "2.1", name = "solo" },
                new { op = "addSection", arrangement = Lead, at = "2.1", name = "solo" },
                new { op = "setAnchorWidth", arrangement = Lead, at = "1.1", width = 5 }
            }
        });
        Assert.True(applied.GetProperty("status").GetString() == "applied", applied.ToString());
        var liveAfter = new Dictionary<string, (string Text, bool IsError)>();
        foreach (var (tool, args) in calls) liveAfter[tool] = await rig.CallAsync(tool, args);
        // With the live chart closed, a read that still answers can only have read the scratch.
        rig.Chart.Project = null;
        var edited = new Dictionary<string, (string Text, bool IsError)>();
        foreach (var (tool, args) in calls) edited[tool] = await rig.CallAsync(tool, With(args, scratch));
        var closed = await rig.CallAsync("get_structure", Lead);

        Assert.True(closed.IsError, closed.Text);
        foreach (var (tool, _) in calls)
        {
            Assert.True(live[tool] == liveAfter[tool], $"{tool}: the scratch's steps reached the live chart: {liveAfter[tool].Text}");
            // render_measures names a scratch's files apart (its own test below), so its answer differs in the paths.
            // An arrangement's own edit counter starts over on the copy, so the revisions are left out.
            Assert.True(NoRevisions(live[tool]) == NoRevisions(copy[tool]) || tool == "render_measures", $"{tool}: an untouched scratch reads differently from the live chart: {copy[tool].Text} vs {live[tool].Text}");
            Assert.True(live[tool].IsError == edited[tool].IsError, $"{tool} on the scratch with the live chart closed: {edited[tool].Text}");
        }

        foreach (var tool in ShowTheSteps)
            Assert.True(edited[tool].Text != copy[tool].Text, $"{tool} did not show the scratch's steps: {edited[tool].Text}");
        Assert.Contains("solo", edited["get_structure"].Text, StringComparison.Ordinal);
        Assert.DoesNotContain("solo", live["get_structure"].Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Render_measures_draws_the_scratch_project_into_files_of_its_own()
    {
        var images = new McpRenderMeasuresToolTests.SpyImages();
        await using var rig = await McpTestRig.StartAsync(images: images);
        var range = new { arrangement = 0, arrangementName = "Lead", fromMeasure = 1, toMeasure = 1 };
        var scratch = (await rig.ReadAsync("open_scratch")).GetProperty("scratch").GetString()!;

        var live = await rig.ReadAsync("render_measures", range);
        var copy = await rig.ReadAsync("render_measures", new { range.arrangement, range.arrangementName, range.fromMeasure, range.toMeasure, scratch });

        Assert.Same(rig.Fixture.Project, images.Projects[0]);
        Assert.Same(rig.Server.Scratches.Get(ChartProposalFixture.Client, scratch)!.Project, images.Projects[1]);
        Assert.NotEqual(Path(live), Path(copy));
        Assert.StartsWith(scratch + " ", System.IO.Path.GetFileName(Path(copy)), StringComparison.Ordinal);

        static string Path(JsonElement answer) => answer.GetProperty("images")[0].GetProperty("path").GetString()!;
    }

    [Fact]
    public async Task A_scratch_reads_cursors_page_that_scratch_only()
    {
        await using var rig = await McpTestRig.StartAsync(McpPagedReadsTests.LargeChart());
        var scratch = (await rig.ReadAsync("open_scratch")).GetProperty("scratch").GetString()!;
        var other = (await rig.ReadAsync("open_scratch")).GetProperty("scratch").GetString()!;

        foreach (var (tool, list, args) in new[] { ("get_annotations", "annotations", Args(null)), ("get_notes", "notes", Args(Lead)) })
        {
            var liveCursor = (await rig.ReadAsync(tool, args)).GetProperty("nextCursor").GetString()!;
            var scratchCursor = (await rig.ReadAsync(tool, With(args, scratch))).GetProperty("nextCursor").GetString()!;
            var onLive = await rig.CallAsync(tool, With(args, null, scratchCursor));
            var onScratch = await rig.CallAsync(tool, With(args, scratch, liveCursor));
            var onOther = await rig.CallAsync(tool, With(args, other, scratchCursor));
            var all = await rig.ReadListAsync(tool, list, With(args, scratch));

            Assert.StartsWith(scratch + "|", scratchCursor, StringComparison.Ordinal);
            Assert.DoesNotContain('|', liveCursor);
            Assert.True(onLive.IsError && onLive.Text.Contains(scratch, StringComparison.Ordinal), onLive.Text);
            Assert.True(onScratch.IsError && onScratch.Text.Contains("live chart", StringComparison.Ordinal), onScratch.Text);
            Assert.True(onOther.IsError, onOther.Text);
            Assert.Equal((await rig.ReadListAsync(tool, list, args)).Select(i => i.GetRawText()), all.Select(i => i.GetRawText()));
        }
    }

    private static (string, bool) NoRevisions((string Text, bool IsError) answer) =>
        (Regex.Replace(answer.Text, "\"revision\":[0-9]+,?", ""), answer.IsError);

    private static Dictionary<string, object?> Args(object? args) =>
        args is null ? [] : JsonSerializer.Deserialize<Dictionary<string, object?>>(JsonSerializer.Serialize(args))!;

    private static Dictionary<string, object?> With(Dictionary<string, object?> args, string? scratch, string? cursor = null)
    {
        var call = new Dictionary<string, object?>(args);
        if (scratch is not null) call["scratch"] = scratch;
        if (cursor is not null) call["cursor"] = cursor;
        return call;
    }
}
