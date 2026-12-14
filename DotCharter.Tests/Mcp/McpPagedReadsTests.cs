using System.Text;
using System.Text.Json;
using DotCharter.Mcp;
using DotCharter.Mcp.Tools;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Tests.Services.Editing.Proposals;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     Every read tool over a large chart stays under the result cap page by page (#1392), the server's own pager
///     for the reads with no cursor of their own, and a change call resent with the same <c>requestId</c> runs once.
/// </summary>
public sealed class McpPagedReadsTests
{
    private const int Measures = 160;

    // Reads that need what this rig does not have (song audio, the riff library, the app's chart pictures); they still answer under the cap.
    private static readonly HashSet<string> NeedOutside = ["get_tone_summary", "get_tone_levels", "get_song_form", "get_beat_grid_alignment", "estimate_bpm", "get_recording_alignment", "get_audio_features", "get_tempo_curve", "get_audio_offsets", "check_stem_notes", "probe_stem_pitch", "find_stem_gaps", "suggest_stem_sustains", "find_stem_mutes", "stem_technique_hints", "check_stem_rhythm", "get_stem_sound", "match_tone_to_recording", "get_riffs", "render_measures", "get_proposal_pictures"];

    [Fact]
    public async Task Every_read_tool_reads_a_large_chart_in_pages_under_the_cap()
    {
        var fixture = LargeChart();
        await using var rig = await McpTestRig.StartAsync(fixture);
        // The longest list_proposals can get: the host keeps 25 held and 50 finished proposals per client.
        for (var measure = 8; measure < 8 + ChartProposalHost.MaxHeldPerSource + ChartProposalHost.MaxFinished; measure++)
        {
            var verdict = fixture.Host.Propose(fixture.Project, Rename(fixture, measure * 4, $"lead part {measure}"));
            Assert.True(verdict.Proposal is not null, string.Join("; ", verdict.Rejections));
            if (measure < 8 + ChartProposalHost.MaxFinished) Assert.True(fixture.Host.Withdraw(ChartProposalFixture.Client, verdict.Proposal!.Id));
        }

        // A long get_proposal_conflicts: a step on every anchor of the lead, and every one of those anchors changed since.
        Assert.True(fixture.Host.Withdraw(ChartProposalFixture.Client, fixture.Host.List(ChartProposalFixture.Client).Last(p => p.Status == ChartProposalStatus.Held).Id));
        var everyAnchor = fixture.Host.Propose(fixture.Project, new ChartProposalRequest(ChartProposalFixture.Client, ChartProposalKind.Operations, -1, "", fixture.Project.GetRevision())
        {
            Operations = [.. fixture.Level.Anchors.Select(a => (ChartOperationStep)new SetAnchorWidthStep(new(0, "Lead"), null, a.Position, 5))]
        });
        Assert.True(everyAnchor.IsHeld, string.Join("; ", everyAnchor.Rejections));
        foreach (var anchor in fixture.Level.Anchors) anchor.Width = 3;
        fixture.Arrangement.MarkEdited();
        fixture.Project.MarkEdited();

        var tools = await rig.Client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken);
        var reads = tools.Where(t => t.ProtocolTool.Annotations?.ReadOnlyHint == true).Select(t => t.Name).ToList();
        var calls = DotCharterMcpServerTests.MinimalCalls().ToDictionary(c => c.Tool, c => Args(c.Args));
        foreach (var (tool, args) in LargeCalls()) calls[tool] = args;
        // get_project reads first and keeps the chart at this revision.
        calls["get_changes"] = Args(new { sinceRevision = fixture.Project.GetRevision() });
        calls["get_proposal_conflicts"] = Args(new { id = everyAnchor.Proposal!.Id });

        var pages = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var tool in reads) pages[tool] = await PageThroughAsync(rig, tool, calls[tool]);

        // The lists the issue names, and reads the server pages itself, took more than one page.
        foreach (var tool in new[] { "get_hand_shapes", "get_chord_templates", "get_structure", "get_annotations", "get_notes", "list_operations" })
            Assert.True(pages[tool] > 1, $"{tool} fit one page; the chart is not large enough to test it");
    }

    [Fact]
    public async Task A_read_with_no_cursor_of_its_own_gets_every_item_once_across_its_pages()
    {
        var fixture = LargeChart();
        await using var rig = await McpTestRig.StartAsync(fixture);

        var indexes = new List<int>();
        string? cursor = null;
        do
        {
            var page = await rig.ReadAsync("get_annotations", cursor is null ? null : new { cursor });
            Assert.Equal("annotations", page.GetProperty("paged").GetProperty("list").GetString());
            Assert.Equal(fixture.Project.Annotations.Count, page.GetProperty("paged").GetProperty("total").GetInt32());
            indexes.AddRange(page.GetProperty("annotations").EnumerateArray().Select(a => a.GetProperty("index").GetInt32()));
            cursor = page.GetProperty("nextCursor").GetString();
        } while (cursor is not null);

        Assert.Equal(Enumerable.Range(0, fixture.Project.Annotations.Count), indexes);
    }

    [Fact]
    public async Task A_small_answer_goes_out_unchanged_and_a_foreign_cursor_is_refused()
    {
        await using var rig = await McpTestRig.StartAsync();

        var small = await rig.ReadAsync("get_annotations");
        var (refused, isError) = await rig.CallAsync("get_annotations", new { cursor = "p0.1.0.0" });

        Assert.False(small.TryGetProperty("paged", out _));
        Assert.False(small.TryGetProperty("nextCursor", out _));
        Assert.True(isError);
        Assert.Contains("cursor", refused, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_propose_call_resent_with_the_same_request_id_holds_one_proposal()
    {
        await using var rig = await McpTestRig.StartAsync();
        var revision = rig.Fixture.Arrangement.GetRevision();
        object Call(string requestId, string name) => new
        {
            arrangement = 0,
            arrangementName = "Lead",
            revision,
            requestId,
            changes = new[] { new { op = "rename", kind = "phrase", from = "5.1", oldName = "verse", name } }
        };

        var first = await rig.ReadAsync("propose_structure", Call("r-1", "chorus"));
        var resent = await rig.ReadAsync("propose_structure", Call("r-1", "chorus"));
        var (other, otherIsError) = await rig.CallAsync("propose_structure", Call("r-1", "bridge"));
        var second = await rig.ReadAsync("propose_structure", Call("r-2", "chorus"));

        Assert.Equal("held", first.GetProperty("status").GetString());
        Assert.Equal(first.GetProperty("id").GetString(), resent.GetProperty("id").GetString());
        Assert.True(otherIsError);
        Assert.Contains("requestId", other, StringComparison.Ordinal);
        Assert.NotEqual(first.GetProperty("id").GetString(), second.GetProperty("id").GetString());
        Assert.Equal(2, rig.Fixture.Host.List(ChartProposalFixture.Client).Count);
    }

    [Fact]
    public async Task A_withdraw_resent_with_the_same_request_id_answers_as_the_first_time()
    {
        await using var rig = await McpTestRig.StartAsync();
        var id = rig.Fixture.Host.Propose(rig.Fixture.Project, Rename(rig.Fixture, 16, "verse")).Proposal!.Id;

        var first = await rig.ReadAsync("withdraw_proposal", new { id, requestId = "w-1" });
        var resent = await rig.ReadAsync("withdraw_proposal", new { id, requestId = "w-1" });
        var plain = await rig.ReadAsync("withdraw_proposal", new { id });

        Assert.True(first.GetProperty("withdrawn").GetBoolean());
        Assert.True(resent.GetProperty("withdrawn").GetBoolean());
        Assert.False(plain.GetProperty("withdrawn").GetBoolean());
    }

    [Fact]
    public async Task Every_change_tool_lists_request_id_and_every_server_paged_read_lists_cursor()
    {
        await using var rig = await McpTestRig.StartAsync();

        var tools = await rig.Client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken);

        foreach (var tool in tools.Select(t => t.ProtocolTool))
        {
            var fields = tool.InputSchema.GetProperty("properties");
            Assert.Equal(tool.Annotations?.ReadOnlyHint == false, fields.TryGetProperty("requestId", out _));
            // render_measures answers a few file paths for at most 8 measures, with its images beside them: never paged.
            if (tool.Annotations?.ReadOnlyHint == true && tool.Name is not ("ping" or "wait_idle" or "wait_proposal" or "render_measures" or "get_proposal_pictures"))
                Assert.True(fields.TryGetProperty("cursor", out _), $"{tool.Name} has no cursor");
            if (tool.Name is "render_measures" or "get_proposal_pictures") Assert.False(fields.TryGetProperty("cursor", out _), $"{tool.Name} pages");
        }
    }

    // Reads every page of one tool; each answer stays under the cap and the pages end.
    private static async Task<int> PageThroughAsync(McpTestRig rig, string tool, Dictionary<string, object?> args)
    {
        var pages = 0;
        string? cursor = null;
        do
        {
            var call = new Dictionary<string, object?>(args);
            if (cursor is not null) call["cursor"] = cursor;
            var (text, isError) = await rig.CallAsync(tool, call);
            Assert.True(Encoding.UTF8.GetByteCount(text) <= McpPaging.MaxResultBytes, $"{tool} page {pages + 1}: {Encoding.UTF8.GetByteCount(text)} bytes");
            Assert.True(!isError || NeedOutside.Contains(tool), $"{tool}: {text}");
            if (isError) return 1;
            var root = JsonDocument.Parse(text).RootElement;
            cursor = root.TryGetProperty("nextCursor", out var next) && next.ValueKind == JsonValueKind.String ? next.GetString() : null;
        } while (cursor is not null && ++pages < 500);

        Assert.Null(cursor);
        return pages + 1;
    }

    private static IEnumerable<(string Tool, Dictionary<string, object?> Args)> LargeCalls()
    {
        var lead = new { arrangement = 0, arrangementName = "Lead" };
        var rhythm = new { arrangement = 1, arrangementName = "Rhythm" };
        return
        [
            ("get_range", Args(new { lead.arrangement, lead.arrangementName, fromMeasure = 9, toMeasure = 12 })),
            ("find_marker_crossings", Args(new { lead.arrangement, lead.arrangementName, positions = Enumerable.Range(1, McpCrossingsReader.MaxPositions).Select(m => $"{m}.3").ToArray() })),
            ("diff_arrangements", Args(new { from = lead, to = rhythm })),
            ("preview_sync", Args(new { from = lead, to = rhythm }))
        ];
    }

    private static Dictionary<string, object?> Args(object? args) =>
        args is null ? [] : JsonSerializer.Deserialize<Dictionary<string, object?>>(JsonSerializer.Serialize(args))!;

    private static ChartProposalRequest Rename(ChartProposalFixture f, int beat, string phrase) => f.Request(ChartProposalKind.Structure) with
    {
        Structure = [new(ChartStructureOp.Rename, ChartStructureKind.Phrase, ChartProposalFixture.At(beat), phrase, null, phrase + " c")]
    };

    // The fixture's song made long: two chords of their own template under hand shapes, an anchor, two phrases, a section and notes in every
    // measure, a tone change and a long annotation per measure, and a second arrangement that plays it differently.
    internal static ChartProposalFixture LargeChart()
    {
        var fixture = new ChartProposalFixture();
        ToneProposalFixture.AddTone(fixture.Project, "x");
        for (var beat = 33; beat <= Measures * 4; beat++)
            fixture.Project.Beats.Add(new BeatMarker { Time = beat * 500.0, IsMeasure = beat % 4 == 0, BeatsInMeasure = 4 });
        var rhythm = new Arrangement { Name = "Rhythm", Tuning = fixture.Arrangement.Tuning };
        var rhythmLevel = new ChartLevel();
        rhythm.Levels.Add(rhythmLevel);
        fixture.Project.Arrangements.Add(rhythm);
        for (var measure = 8; measure < Measures; measure++)
        {
            Fill(fixture.Arrangement, fixture.Level, measure, 0, $"lead part {measure}");
            Fill(rhythm, rhythmLevel, measure, 2, $"rhythm part {measure}");
            fixture.Arrangement.ToneChanges.Add(new ToneChange { Position = new FractionalPosition(measure * 4 + 2), ToneName = "x" });
            fixture.Project.Annotations.Add(new ChartAnnotation { TimeMs = measure * 2000.0, Text = $"Measure {measure}: " + new string('x', 300) });
        }

        return fixture;
    }

    private static void Fill(Arrangement arrangement, ChartLevel level, int measure, int shift, string phrase)
    {
        var beat = measure * 4;
        var id = 100 + measure;
        var frets = new Dictionary<int, int> { [0] = 1 + (measure + shift) % 12, [1] = 3 + (measure + shift) % 12, [2] = 3 + (measure + shift) % 12 };
        arrangement.ChordTemplates.Add(new ChordTemplate { Id = id, Name = $"Chord {measure} " + new string('n', 100), Frets = frets, Fingers = new() { [0] = 1, [1] = 3, [2] = 4 } });
        foreach (var at in new[] { beat, beat + 2 })
        {
            var chord = new Chord { Position = new FractionalPosition(at), TemplateId = id };
            foreach (var (s, f) in frets) chord.ChordNotes.Add(new ChordNote { StringIndex = s, Fret = f });
            level.Chords.Add(chord);
            level.HandShapes.Add(new HandShape { Position = new FractionalPosition(at), EndPosition = new FractionalPosition(at + 1), TemplateId = id });
        }

        level.Anchors.Add(new FretAnchor(new FractionalPosition(beat), 1 + (measure + shift) % 12, 4));
        foreach (var b in new[] { 1, 3 })
            level.Notes.Add(new GuitarNote { Position = new FractionalPosition(beat + b), StringIndex = (b + shift) % 6, Fret = 2 + (measure + b + shift) % 10 });
        arrangement.EventPoints.Add(new EventPoint { Position = new FractionalPosition(beat), Phrase = phrase, Section = $"section {measure}" });
        arrangement.EventPoints.Add(new EventPoint { Position = new FractionalPosition(beat + 2), Phrase = phrase + " b" });
    }
}
