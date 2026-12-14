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
    /// <summary>Every tool name in list order, from the per-group pin files (<see cref="McpToolPins" />).</summary>
    internal static readonly string[] PinnedTools = [.. McpToolPins.Tools.Select(t => t.Name)];

    private static readonly int[] PowerC = [-1, 3, 5, 5, -1, -1];
    private static readonly int[] PowerG = [3, 5, 5, -1, -1, -1];

    [Fact]
    public async Task The_tool_list_is_pinned_by_name_with_read_only_hints_and_strict_schemas()
    {
        await using var rig = await McpTestRig.StartAsync();

        var tools = await rig.Client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(PinnedTools, tools.Select(t => t.Name));
        foreach (var group in McpToolPins.Groups)
            Assert.Equal(group.Tools.Select(t => t.Name), rig.Server.ToolGroups.Where(g => g.Group == group.Name).Select(g => g.Tool));
        Assert.Equal(McpToolPins.Groups.Select(g => g.Name + ".txt").Order(StringComparer.Ordinal),
            Directory.GetFiles(McpToolPins.Folder).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        var readOnly = McpToolPins.Tools.ToDictionary(t => t.Name, t => t.ReadOnly);
        foreach (var tool in tools.Select(t => t.ProtocolTool))
        {
            Assert.Equal(readOnly[tool.Name], tool.Annotations?.ReadOnlyHint);
            if (tool.Name.Split('_')[0] is "propose" or "export" or "set") Assert.False(readOnly[tool.Name], tool.Name);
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
    public async Task Get_sounds_pages_past_the_cap_and_refuses_a_cursor_after_an_edit_inside_its_page()
    {
        var fixture = new ChartProposalFixture();
        for (var i = 0; i < 1100; i++)
            fixture.Level.Notes.Add(new GuitarNote { Position = new FractionalPosition(28, new Fraction(i, 1100)), StringIndex = 0, Fret = 1 });
        await using var rig = await McpTestRig.StartAsync(fixture);
        var args = new { arrangement = 0, arrangementName = "Lead" };

        var first = await rig.ReadAsync("get_sounds", args);
        var second = await rig.ReadAsync("get_sounds", new { args.arrangement, args.arrangementName, cursor = first.GetProperty("nextCursor").GetString() });

        // The fixture's own 20 sounds come first; the page ends at the item cap or the byte budget, whichever is first.
        var firstCount = first.GetProperty("sounds").GetArrayLength();
        Assert.Equal(1120, first.GetProperty("total").GetInt32());
        Assert.InRange(firstCount, 100, McpPaging.MaxSounds);
        Assert.InRange(second.GetProperty("sounds").GetArrayLength(), 100, McpPaging.MaxSounds);
        fixture.Level.Notes.Single(n => n.Position == new FractionalPosition(28, new Fraction(firstCount - 20 + 1, 1100))).Fret = 2;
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
        Assert.Equal(7, c5.GetProperty("useCount").GetInt32());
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

        // The pins mark the tools that read no chart (ping, the operation list, the finding codes, the riff library...) or
        // work on a scratch, which is its own copy.
        foreach (var (tool, args) in MinimalCalls(needsChart: true))
        {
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
    public async Task Propose_steps_holds_a_copy_of_structure_and_refuses_a_stale_project_or_a_bad_target()
    {
        var fixture = new ChartProposalFixture();
        var bass = new Arrangement { Name = "Bass", Tuning = ["E", "A", "D", "G"] };
        var level = new ChartLevel();
        for (var beat = 16; beat < 32; beat += 2) level.Notes.Add(new GuitarNote { Position = new FractionalPosition(beat), StringIndex = 0, Fret = 3 });
        level.Anchors.Add(new FretAnchor(new FractionalPosition(0), 1, 4));
        level.Anchors.Add(new FretAnchor(new FractionalPosition(16), 1, 4));
        bass.Levels.Add(level);
        fixture.Project.Arrangements.Add(bass);
        fixture.Project.MarkEdited();
        await using var rig = await McpTestRig.StartAsync(fixture);
        var revision = (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();
        static object Steps(long quoted, string toName) => new
        {
            projectRevision = quoted,
            steps = new[] { new { op = "copyStructure", from = new { arrangement = 0, arrangementName = "Lead" }, to = new { arrangement = 1, arrangementName = toName } } }
        };

        var held = await rig.ReadAsync("propose_steps", Steps(revision, "Bass"));
        var stale = await rig.ReadAsync("propose_steps", Steps(revision + 1, "Bass"));
        var wrong = await rig.ReadAsync("propose_steps", Steps(revision, "Rhythm"));
        var (unknown, isError) = await rig.CallAsync("propose_steps", new { projectRevision = revision, steps = new[] { new { op = "deleteEverything", from = new { arrangement = 0, arrangementName = "Lead" }, to = new { arrangement = 1, arrangementName = "Bass" } } } });

        Assert.True(held.GetProperty("status").GetString() == "held", held.ToString());
        var listed = (await rig.ReadAsync("list_proposals")).GetProperty("proposals").EnumerateArray().Single();
        Assert.Equal("steps", held.GetProperty("kind").GetString());
        Assert.Equal(ChartProposalRejectionCodes.StaleRevision, Rejection(stale, null));
        Assert.Equal(ChartProposalRejectionCodes.UnknownArrangement, Rejection(wrong, null));
        Assert.True(isError, unknown);
        Assert.StartsWith("malformed arguments", unknown, StringComparison.Ordinal);
        Assert.Equal("steps", listed.GetProperty("kind").GetString());
        Assert.False(listed.TryGetProperty("arrangement", out _));
        var proposal = Assert.Single(rig.Fixture.Host.List(ChartProposalFixture.Client));
        Assert.Equal(fixture.Project.GetRevision(), proposal.Operations!.ProjectRevision);
        Assert.Empty(bass.EventPoints);
    }

    [Fact]
    public async Task Tempo_map_steps_are_read_and_proposed_and_a_field_of_another_step_is_refused()
    {
        var fixture = new ChartProposalFixture();
        foreach (var beat in fixture.Project.Beats) beat.Time += 2000;
        fixture.Project.Chart.MainAudioOffsetAdded = 1940;
        await using var rig = await McpTestRig.StartAsync(fixture);
        var project = await rig.ReadAsync("get_project");
        var revision = project.GetProperty("projectRevision").GetInt64();

        var held = await rig.ReadAsync("propose_steps", new
        {
            projectRevision = revision,
            steps = new object[]
            {
                new { op = "addMeasures", count = 1, atStart = true },
                new { op = "moveGrid", firstMeasureAtMs = 1000.0 }
            }
        });
        var slow = await rig.ReadAsync("propose_steps", new { projectRevision = revision, steps = new[] { new { op = "setTempo", fromMeasure = 1, toMeasure = 1, bpm = 12.0 } } });
        var early = await rig.ReadAsync("propose_steps", new { projectRevision = revision, steps = new[] { new { op = "moveGrid", offsetMs = -3000.0 } } });
        var (mixed, isError) = await rig.CallAsync("propose_steps", new { projectRevision = revision, steps = new[] { new { op = "moveGrid", offsetMs = 10.0, bpm = 90.0 } } });

        Assert.Equal(1940, project.GetProperty("leadingSilenceMs").GetDouble());
        Assert.Equal(2000, project.GetProperty("firstMeasureMs").GetDouble());
        Assert.Equal(2000, project.GetProperty("firstNoteMs").GetDouble());
        Assert.False(project.GetProperty("beatMapLocked").GetBoolean());
        Assert.True(held.GetProperty("status").GetString() == "held", held.ToString());
        Assert.Equal(ChartProposalRejectionCodes.BeforeZero, Rejection(early, null));
        Assert.Equal(ChartProposalRejectionCodes.TempoRange, Rejection(slow, null));
        Assert.True(isError, mixed);
        Assert.Contains("takes only", mixed, StringComparison.Ordinal);
        Assert.Equal(2000, fixture.Project.Beats[0].Time);
    }

    [Fact]
    public async Task Fix_and_generator_steps_are_proposed_and_a_field_of_another_step_is_refused()
    {
        var fixture = new ChartProposalFixture();
        CopyEditsStepProposalTests.MakeLeadClean(fixture);
        await using var rig = await McpTestRig.StartAsync(fixture);
        var revision = (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();
        var lead = new { arrangement = 0, arrangementName = "Lead" };
        var before = fixture.Snapshot();

        var levels = await rig.ReadAsync("propose_steps", new
        {
            projectRevision = revision,
            steps = new object[] { new { op = "generateHandShapes", arrangement = lead }, new { op = "generateLevels", arrangement = lead, count = 3 } }
        });
        var wrong = await rig.ReadAsync("propose_steps", new
        {
            projectRevision = revision,
            steps = new[] { new { op = "exportFix", arrangement = new { arrangement = 0, arrangementName = "Bass" }, fix = "fillFhp" } }
        });
        var tooFew = await rig.ReadAsync("propose_steps", new { projectRevision = revision, steps = new[] { new { op = "generateLevels", arrangement = lead, count = 1 } } });
        var (mixed, isError) = await rig.CallAsync("propose_steps", new { projectRevision = revision, steps = new[] { new { op = "generateFhp", arrangement = lead, count = 3 } } });
        var (fix, fixError) = await rig.CallAsync("propose_steps", new { projectRevision = revision, steps = new[] { new { op = "fixChart", groups = "errors" } } });

        Assert.True(levels.GetProperty("status").GetString() == "held", levels.ToString());
        Assert.Equal(ChartProposalRejectionCodes.UnknownArrangement, Rejection(wrong, null));
        Assert.Equal(ChartProposalRejectionCodes.Malformed, Rejection(tooFew, null));
        Assert.True(isError, mixed);
        Assert.Contains("takes only arrangement", mixed, StringComparison.Ordinal);
        Assert.False(fixError, fix);
        Assert.Equal(before, fixture.Snapshot());
        Assert.Single(fixture.Arrangement.Levels);
    }

    [Fact]
    public async Task Add_silence_is_proposed_as_a_first_step_only_within_the_menus_range_and_writes_nothing()
    {
        var fixture = new ChartProposalFixture();
        await using var rig = await McpTestRig.StartAsync(fixture);
        var revision = (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();
        var beats = fixture.Project.Beats.Select(b => b.Time).ToList();

        var held = await rig.ReadAsync("propose_steps", new
        {
            projectRevision = revision,
            steps = new object[] { new { op = "addSilence", seconds = 11.0, atStart = true }, new { op = "moveGrid", firstMeasureAtMs = 10000.0 } }
        });
        var tooLong = await rig.ReadAsync("propose_steps", new { projectRevision = revision, steps = new[] { new { op = "addSilence", seconds = 601.0, atStart = true } } });
        var second = await rig.ReadAsync("propose_steps", new
        {
            projectRevision = revision,
            steps = new object[] { new { op = "addMeasures", count = 1, atStart = false }, new { op = "addSilence", seconds = 1.0, atStart = false } }
        });
        var (mixed, isError) = await rig.CallAsync("propose_steps", new { projectRevision = revision, steps = new[] { new { op = "addSilence", seconds = 1.0, atStart = true, count = 2 } } });

        Assert.True(held.GetProperty("status").GetString() == "held", held.ToString());
        Assert.Equal(ChartProposalRejectionCodes.SilenceRange, Rejection(tooLong, null));
        Assert.Equal(ChartProposalRejectionCodes.StepFailed, Rejection(second, null));
        Assert.True(isError, mixed);
        Assert.Contains("takes only seconds, atStart", mixed, StringComparison.Ordinal);
        Assert.Equal(beats, fixture.Project.Beats.Select(b => b.Time));
        var steps = Assert.Single(rig.Fixture.Host.List(ChartProposalFixture.Client)).Operations!.Steps;
        Assert.Equal(new AddSilenceStep(11, AtStart: true), steps[0]);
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

    /// <summary>A minimal call of every tool (of those that need an open chart, with <paramref name="needsChart" />), in list order.</summary>
    internal static IEnumerable<(string Tool, object? Args)> MinimalCalls(bool needsChart = false) =>
        McpToolPins.Tools.Where(t => !needsChart || t.NeedsChart).Select(t => (t.Name, (object?)t.Args));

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
