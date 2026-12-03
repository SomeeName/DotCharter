using System.Text.Json;
using DotCharter.Mcp;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Tests.Services.Editing.Proposals;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     Every MCP tool, called by a real MCP client over an in-memory transport against the proposal
///     fixture chart (4/4, a beat every 500 ms; C5 chords from 3.1, phrases "intro" and "verse").
/// </summary>
public sealed class DotCharterMcpServerTests
{
    private static readonly string[] PinnedTools =
    [
        "get_project", "get_beats", "get_structure", "get_sounds", "get_chord_templates", "get_anchors", "get_hand_shapes",
        "get_findings", "get_tones", "get_tone", "get_gear_catalog", "get_tone_slots", "list_proposals", "propose_anchors",
        "propose_fingering", "propose_chord_names", "propose_structure", "propose_tone", "propose_tone_edit", "propose_tone_rename",
        "propose_tone_delete", "propose_tone_slots", "withdraw_proposal"
    ];

    private static readonly int[] PowerC = [-1, 3, 5, 5, -1, -1];
    private static readonly int[] PowerG = [3, 5, 5, -1, -1, -1];

    [Fact]
    public async Task The_tool_list_is_pinned_by_name_with_read_only_hints_and_strict_schemas()
    {
        await using var rig = await McpTestRig.StartAsync();

        var tools = await rig.Client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(PinnedTools, tools.Select(t => t.Name));
        foreach (var tool in tools.Select(t => t.ProtocolTool))
        {
            Assert.Equal(tool.Name.StartsWith("get_", StringComparison.Ordinal) || tool.Name == "list_proposals",
                tool.Annotations?.ReadOnlyHint);
            Assert.Equal("object", tool.InputSchema.GetProperty("type").GetString());
            Assert.False(tool.InputSchema.GetProperty("additionalProperties").GetBoolean(), tool.Name);
        }

        Assert.Contains("charter", rig.Client.ServerInstructions, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Get_project_lists_the_arrangements_with_their_revision()
    {
        await using var rig = await McpTestRig.StartAsync();

        var project = await rig.ReadAsync("get_project");

        Assert.Equal(rig.Fixture.Project.ProjectId, project.GetProperty("projectId").GetString());
        Assert.Equal(16000, project.GetProperty("lengthMs").GetDouble());
        var lead = Assert.Single(project.GetProperty("arrangements").EnumerateArray());
        Assert.Equal("Lead", lead.GetProperty("name").GetString());
        Assert.Equal(6, lead.GetProperty("strings").GetInt32());
        Assert.Equal(12, lead.GetProperty("notes").GetInt32());
        Assert.Equal(8, lead.GetProperty("chords").GetInt32());
        Assert.Equal(rig.Fixture.Arrangement.GetRevision(), lead.GetProperty("revision").GetInt64());
    }

    [Fact]
    public async Task Get_beats_returns_each_measure_of_the_range()
    {
        await using var rig = await McpTestRig.StartAsync();

        var beats = await rig.ReadAsync("get_beats", new { arrangement = 0, arrangementName = "Lead", fromMeasure = 2, toMeasure = 3 });

        var measures = beats.GetProperty("measures").EnumerateArray().ToList();
        Assert.Equal([2, 3], measures.Select(m => m.GetProperty("measure").GetInt32()));
        Assert.Equal("4/4", measures[0].GetProperty("timeSignature").GetString());
        Assert.Equal([2000.0, 2500, 3000, 3500], measures[0].GetProperty("beatMs").EnumerateArray().Select(b => b.GetDouble()));
        Assert.Equal(rig.Fixture.Arrangement.GetRevision(), beats.GetProperty("revision").GetInt64());
    }

    [Fact]
    public async Task Get_structure_returns_phrases_with_their_span_and_iteration()
    {
        await using var rig = await McpTestRig.StartAsync();

        var structure = await rig.ReadAsync("get_structure", new { arrangement = 0, arrangementName = "Lead" });

        var markers = structure.GetProperty("markers").EnumerateArray().ToList();
        Assert.Equal(["intro", "verse"], markers.Select(m => m.GetProperty("name").GetString()));
        Assert.All(markers, m => Assert.Equal("phrase", m.GetProperty("kind").GetString()));
        Assert.Equal("5.1", markers[0].GetProperty("end").GetProperty("at").GetString());
        Assert.Equal(8000, markers[1].GetProperty("start").GetProperty("ms").GetDouble());
        Assert.Equal(1, markers[1].GetProperty("iteration").GetInt32());
    }

    [Fact]
    public async Task Get_sounds_returns_notes_and_chords_in_order_for_a_measure_range()
    {
        await using var rig = await McpTestRig.StartAsync();

        var all = await rig.ReadAsync("get_sounds", new { arrangement = 0, arrangementName = "Lead" });
        var third = await rig.ReadAsync("get_sounds", new { arrangement = 0, arrangementName = "Lead", fromMeasure = 3, toMeasure = 3 });

        Assert.Equal(20, all.GetProperty("total").GetInt32());
        Assert.Equal("1.1", all.GetProperty("sounds")[0].GetProperty("position").GetProperty("at").GetString());
        var chords = third.GetProperty("sounds").EnumerateArray().ToList();
        Assert.Equal(["3.1", "3.3"], chords.Select(c => c.GetProperty("position").GetProperty("at").GetString()));
        Assert.Equal(PowerC, chords[0].GetProperty("frets").EnumerateArray().Select(f => f.GetInt32()));
        Assert.Equal("C5", chords[0].GetProperty("name").GetString());
        Assert.True(chords[0].GetProperty("handShape").GetBoolean());
        Assert.Equal(JsonValueKind.Null, third.GetProperty("nextCursor").ValueKind);
    }

    [Fact]
    public async Task Get_sounds_pages_past_the_cap_and_refuses_a_cursor_after_an_edit()
    {
        var fixture = new ChartProposalFixture();
        for (var i = 0; i < 1100; i++)
            fixture.Level.Notes.Add(new GuitarNote { Position = new FractionalPosition(28, new Fraction(i, 1100)), StringIndex = 0, Fret = 1 });
        await using var rig = await McpTestRig.StartAsync(fixture);
        var args = new { arrangement = 0, arrangementName = "Lead" };

        var first = await rig.ReadAsync("get_sounds", args);
        var second = await rig.ReadAsync("get_sounds", new { args.arrangement, args.arrangementName, cursor = first.GetProperty("nextCursor").GetString() });

        Assert.Equal(1120, first.GetProperty("total").GetInt32());
        Assert.Equal(500, first.GetProperty("sounds").GetArrayLength());
        Assert.Equal(500, second.GetProperty("sounds").GetArrayLength());
        fixture.Arrangement.MarkEdited();
        var (text, isError) = await rig.CallAsync("get_sounds",
            new { args.arrangement, args.arrangementName, cursor = second.GetProperty("nextCursor").GetString() });
        Assert.True(isError);
        Assert.Contains("changed", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Get_chord_templates_anchors_and_hand_shapes_read_the_fixture()
    {
        await using var rig = await McpTestRig.StartAsync();
        var lead = new { arrangement = 0, arrangementName = "Lead" };

        var templates = await rig.ReadAsync("get_chord_templates", new { lead.arrangement, lead.arrangementName, ids = new[] { 0 } });
        var anchors = await rig.ReadAsync("get_anchors", lead);
        var shapes = await rig.ReadAsync("get_hand_shapes", lead);

        var c5 = Assert.Single(templates.GetProperty("templates").EnumerateArray());
        Assert.Equal("C5", c5.GetProperty("name").GetString());
        Assert.Equal(6, c5.GetProperty("useCount").GetInt32());
        Assert.Equal([5, 3, 3, 1], anchors.GetProperty("anchors").EnumerateArray().Select(a => a.GetProperty("fret").GetInt32()));
        var shape = Assert.Single(shapes.GetProperty("handShapes").EnumerateArray());
        Assert.Equal("3.1", shape.GetProperty("start").GetProperty("at").GetString());
        Assert.Equal("4.2", shape.GetProperty("end").GetProperty("at").GetString());
    }

    [Fact]
    public async Task Get_findings_returns_the_report_filtered_by_code()
    {
        var fixture = new ChartProposalFixture();
        fixture.Level.Anchors.Add(new FretAnchor(new FractionalPosition(30), 0, 4));
        await using var rig = await McpTestRig.StartAsync(fixture);
        var lead = new { arrangement = 0, arrangementName = "Lead" };

        var all = await rig.ReadAsync("get_findings", lead);
        var none = await rig.ReadAsync("get_findings", new { lead.arrangement, lead.arrangementName, codes = new[] { "NO-SUCH-CODE" } });

        var findings = all.GetProperty("findings").EnumerateArray().ToList();
        Assert.NotEmpty(findings);
        Assert.All(findings, f => Assert.False(string.IsNullOrWhiteSpace(f.GetProperty("message").GetString())));
        Assert.Equal(0, none.GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Every_tool_answers_a_tool_error_when_no_chart_is_open()
    {
        await using var rig = await McpTestRig.StartAsync();
        rig.Chart.Project = null;

        foreach (var (tool, args) in MinimalCalls())
        {
            if (tool == "withdraw_proposal") continue;
            var (text, isError) = await rig.CallAsync(tool, args);
            Assert.True(isError, tool);
            Assert.Contains("no chart is open", text, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("""{"arrangement":0,"arrangementName":"Lead","surprise":1}""")]
    [InlineData("""{"arrangement":0}""")]
    [InlineData("""{"arrangement":"zero","arrangementName":"Lead"}""")]
    [InlineData("""{"arrangement":0,"arrangementName":null}""")]
    public async Task Malformed_arguments_answer_a_tool_error_never_an_exception(string arguments)
    {
        await using var rig = await McpTestRig.StartAsync();

        var (text, isError) = await rig.CallAsync("get_anchors", JsonSerializer.Deserialize<JsonElement>(arguments));

        Assert.True(isError);
        Assert.StartsWith("malformed arguments", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_wrong_arrangement_name_and_an_oversized_request_are_refused()
    {
        await using var rig = await McpTestRig.StartAsync();

        var (wrongName, wrongIsError) = await rig.CallAsync("get_anchors", new { arrangement = 0, arrangementName = "Bass" });
        var (big, bigIsError) = await rig.CallAsync("get_chord_templates",
            new { arrangement = 0, arrangementName = "Lead", ids = Enumerable.Range(0, 60_000).ToArray() });

        Assert.True(wrongIsError);
        Assert.Contains("no arrangement 0 named \"Bass\"", wrongName, StringComparison.Ordinal);
        Assert.True(bigIsError);
        Assert.Contains("256 KB", big, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_fingering_proposal_is_held_listed_and_withdrawn_without_touching_the_chart()
    {
        await using var rig = await McpTestRig.StartAsync();
        var before = rig.Fixture.Snapshot();

        var verdict = await rig.ReadAsync("propose_fingering", Propose(rig, new { chords = new[] { new { at = "3.1", frets = PowerC, fingers = new[] { -1, 1, 3, 3, -1, -1 } } } }));

        Assert.Equal("held", verdict.GetProperty("status").GetString());
        var id = verdict.GetProperty("id").GetString();
        Assert.Equal(before, rig.Fixture.Snapshot());
        var held = Assert.Single(rig.Fixture.Host.List(ChartProposalFixture.Client));
        Assert.Equal(ChartProposalKind.Fingering, held.Kind);
        var listed = Assert.Single((await rig.ReadAsync("list_proposals")).GetProperty("proposals").EnumerateArray());
        Assert.Equal(id, listed.GetProperty("id").GetString());
        Assert.Equal("held", listed.GetProperty("status").GetString());

        var withdrawn = await rig.ReadAsync("withdraw_proposal", new { id });

        Assert.True(withdrawn.GetProperty("withdrawn").GetBoolean());
        Assert.Equal(ChartProposalStatus.Withdrawn, rig.Fixture.Host.List(ChartProposalFixture.Client)[0].Status);
    }

    [Fact]
    public async Task Anchor_chord_name_and_structure_proposals_are_held()
    {
        await using var rig = await McpTestRig.StartAsync();
        var span = new[] { "3.1", "3.3", "4.1" }.Select(at => new { at, frets = PowerC }).Append(new { at = "4.3", frets = PowerG }).ToArray();

        var anchors = await rig.ReadAsync("propose_anchors", Propose(rig, new
        {
            start = "3.1",
            end = "5.1",
            anchors = new[] { new { at = "3.1", fret = 3, width = 5 } },
            notes = Array.Empty<object>(),
            chords = span
        }));
        var names = await rig.ReadAsync("propose_chord_names", Propose(rig, new { chords = new[] { new { at = "3.1", frets = PowerC, name = "C5 power" } } }));
        var structure = await rig.ReadAsync("propose_structure", Propose(rig, new
        {
            changes = new[] { new { op = "rename", kind = "phrase", from = "5.1", oldName = "verse", name = "chorus" } }
        }));

        Assert.Equal(["held", "held", "held"], new[] { anchors, names, structure }.Select(v => v.GetProperty("status").GetString()));
        Assert.Equal([ChartProposalKind.Anchors, ChartProposalKind.ChordNames, ChartProposalKind.Structure],
            rig.Fixture.Host.List(ChartProposalFixture.Client).Select(p => p.Kind));
    }

    [Fact]
    public async Task A_proposal_that_misquotes_the_chart_comes_back_rejected_with_codes()
    {
        await using var rig = await McpTestRig.StartAsync();

        var frets = await rig.ReadAsync("propose_fingering", Propose(rig, new { chords = new[] { new { at = "3.1", frets = PowerG, fingers = new[] { 1, 3, 4, -1, -1, -1 } } } }));
        var grid = await rig.ReadAsync("propose_chord_names", Propose(rig, new { chords = new[] { new { at = "3.9", frets = PowerC, name = "C5" } } }));
        var stale = await rig.ReadAsync("propose_chord_names", Propose(rig, new { chords = new[] { new { at = "3.1", frets = PowerC, name = "C5 power" } } }, revision: -1));

        Assert.Equal(ChartProposalRejectionCodes.FretsChanged, Rejection(frets, "3.1"));
        Assert.Equal(ChartProposalRejectionCodes.Malformed, Rejection(grid, null));
        Assert.Equal(ChartProposalRejectionCodes.StaleRevision, Rejection(stale, null));
        Assert.Empty(rig.Fixture.Host.List(ChartProposalFixture.Client));
    }

    [Theory]
    [InlineData("1.1", 0, 0, 1)]
    [InlineData("3.2", 9, 0, 1)]
    [InlineData("4.4+1/3", 15, 1, 3)]
    public void The_grid_spells_and_reads_positions_exactly(string at, int beat, int numerator, int denominator)
    {
        var grid = new McpGrid(new ChartProposalFixture().Project.Beats);
        var position = new FractionalPosition(beat, new Fraction(numerator, denominator));

        Assert.Equal(at, grid.Spell(position));
        Assert.True(grid.TryParse(at, out var read));
        Assert.Equal(position, read);
    }

    [Theory]
    [InlineData("0.1")]
    [InlineData("1.5")]
    [InlineData("9.2")]
    [InlineData("1.1+1/1")]
    [InlineData("1.1+0/2")]
    [InlineData("1,1")]
    [InlineData(" 1.1")]
    public void The_grid_refuses_a_position_off_the_beat_map(string at) =>
        Assert.False(new McpGrid(new ChartProposalFixture().Project.Beats).TryParse(at, out _));

    private static string? Rejection(JsonElement verdict, string? at)
    {
        Assert.Equal("rejected", verdict.GetProperty("status").GetString());
        var first = verdict.GetProperty("rejections")[0];
        if (at is not null) Assert.Equal(at, first.GetProperty("at").GetString());
        return first.GetProperty("code").GetString();
    }

    private static Dictionary<string, object?> Propose(McpTestRig rig, object body, long? revision = null)
    {
        var args = JsonSerializer.Deserialize<Dictionary<string, object?>>(JsonSerializer.Serialize(body))!;
        args["arrangement"] = 0;
        args["arrangementName"] = "Lead";
        args["revision"] = revision ?? rig.Fixture.Arrangement.GetRevision();
        return args;
    }

    private static IEnumerable<(string Tool, object? Args)> MinimalCalls()
    {
        var lead = new { arrangement = 0, arrangementName = "Lead" };
        static object Propose(object extra) => JsonSerializer.Deserialize<Dictionary<string, object?>>(JsonSerializer.Serialize(extra))!
            .Concat(new Dictionary<string, object?> { ["arrangement"] = 0, ["arrangementName"] = "Lead", ["revision"] = 0L })
            .ToDictionary(kv => kv.Key, kv => kv.Value);

        return
        [
            ("get_project", null), ("get_beats", lead), ("get_structure", lead), ("get_sounds", lead), ("get_chord_templates", lead),
            ("get_anchors", lead), ("get_hand_shapes", lead), ("get_findings", lead),
            ("get_tones", null), ("get_tone", new { key = "x" }), ("get_gear_catalog", null), ("get_tone_slots", lead), ("list_proposals", null),
            ("propose_anchors", Propose(new { start = "1.1", anchors = Array.Empty<object>(), notes = Array.Empty<object>(), chords = Array.Empty<object>() })),
            ("propose_fingering", Propose(new { chords = Array.Empty<object>() })),
            ("propose_chord_names", Propose(new { chords = Array.Empty<object>() })),
            ("propose_structure", Propose(new { changes = Array.Empty<object>() })),
            ("propose_tone", new { key = "x", name = "x", volumeDb = -12, descriptors = Array.Empty<string>(), gear = Array.Empty<object>() }),
            ("propose_tone_edit", new { key = "x", revision = 0 }),
            ("propose_tone_rename", new { key = "x", revision = 0, newKey = "y" }),
            ("propose_tone_delete", new { key = "x", revision = 0 }),
            ("propose_tone_slots", Propose(new { a = "x" })),
            ("withdraw_proposal", new { id = "x" })
        ];
    }

    [Fact]
    public async Task The_minimal_calls_cover_every_tool()
    {
        await using var rig = await McpTestRig.StartAsync();

        Assert.Equal(rig.Server.ToolNames, MinimalCalls().Select(c => c.Tool));
        var (text, isError) = await rig.CallAsync("withdraw_proposal", new { id = "nope" });
        Assert.False(isError, text);
        Assert.Contains("\"withdrawn\":false", text, StringComparison.Ordinal);
    }
}
