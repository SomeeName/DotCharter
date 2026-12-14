using System.Text.Json;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Tests.Services.Editing.Proposals;
using static DotCharter.Tests.Services.Editing.Proposals.ChartProposalFixture;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     Over a real MCP client on the fixture chart: one read for a measure range (<c>get_range</c>), measure.beat
///     beside milliseconds in the reads and in the finding steps, the chord template range filter, the text view of a
///     measure (<c>get_measure_view</c>) and one list of where two arrangements differ (<c>compare_arrangements</c>).
/// </summary>
public sealed class McpRangeReadToolsTests
{
    private static readonly object Lead = new { arrangement = 0, arrangementName = "Lead" };

    [Fact]
    public async Task The_range_read_equals_the_separate_reads_of_the_same_measures()
    {
        var fixture = new ChartProposalFixture();
        fixture.Level.Notes.Single(n => n.Position == At(6)).Mute = MuteType.Palm;
        await using var rig = await McpTestRig.StartAsync(fixture);
        var range = new { arrangement = 0, arrangementName = "Lead", fromMeasure = 2, toMeasure = 4 };

        var all = await rig.ReadAsync("get_range", range);
        var notes = await rig.ReadAsync("get_notes", new { range.arrangement, range.arrangementName, range.fromMeasure, range.toMeasure, compact = true });
        var shapes = await rig.ReadAsync("get_hand_shapes", range);
        var anchors = await rig.ReadAsync("get_anchors", range);
        var templates = await rig.ReadAsync("get_chord_templates", range);
        var findings = await rig.ReadAsync("get_findings", range);

        Assert.Equal(notes.GetProperty("notes").GetRawText(), all.GetProperty("notes").GetRawText());
        Assert.Equal(shapes.GetProperty("handShapes").GetRawText(), all.GetProperty("handShapes").GetRawText());
        Assert.Equal(anchors.GetProperty("anchors").GetRawText(), all.GetProperty("anchors").GetRawText());
        Assert.Equal(templates.GetProperty("templates").GetRawText(), all.GetProperty("chordTemplates").GetRawText());
        Assert.Equal(findings.GetProperty("findings").GetRawText(), all.GetProperty("findings").GetRawText());
        Assert.Equal(8, all.GetProperty("notes").GetArrayLength());
        Assert.Equal(fixture.Arrangement.GetRevision(), all.GetProperty("revision").GetInt64());
    }

    [Fact]
    public async Task A_range_too_big_for_one_answer_is_refused_with_the_way_on()
    {
        var fixture = new ChartProposalFixture();
        for (var i = 0; i < 1100; i++)
            fixture.Level.Notes.Add(new GuitarNote { Position = new FractionalPosition(28, new Fraction(i, 1100)), StringIndex = 0, Fret = 1 });
        await using var rig = await McpTestRig.StartAsync(fixture);

        var (text, isError) = await rig.CallAsync("get_range", new { arrangement = 0, arrangementName = "Lead", fromMeasure = 1, toMeasure = 8 });

        Assert.True(isError, text);
        Assert.Contains("fewer measures", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Reads_that_give_milliseconds_also_give_measure_beat_and_the_finding_steps_take_either()
    {
        var fixture = new ChartProposalFixture();
        fixture.Project.Annotations.Add(new ChartAnnotation { TimeMs = 1234, Text = "check", Kind = ChartAnnotationKind.Reminder });
        fixture.Project.Bookmarks.Add(new Bookmark { Index = 2, Time = 2000 });
        await using var rig = await McpTestRig.StartAsync(fixture);
        var revision = (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();

        var findings = (await rig.ReadAsync("get_findings", Lead)).GetProperty("findings").EnumerateArray().ToList();
        var annotation = (await rig.ReadAsync("get_annotations")).GetProperty("annotations")[0];
        var bookmark = (await rig.ReadAsync("get_bookmarks")).GetProperty("bookmarks")[0];

        Assert.Equal("1.3+15/32", annotation.GetProperty("at").GetString());
        Assert.Equal("2.1", bookmark.GetProperty("at").GetString());
        var timed = findings.Where(f => f.TryGetProperty("ms", out _)).ToList();
        Assert.NotEmpty(timed);
        foreach (var finding in timed)
        {
            var at = finding.GetProperty("at").GetString()!;
            Assert.Equal(finding.GetProperty("measure").GetInt32().ToString(System.Globalization.CultureInfo.InvariantCulture), at.Split('.')[0]);
        }

        var first = timed[0];
        var code = first.GetProperty("code").GetString();
        var byAt = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "fixFinding", arrangement = Lead, code, at = first.GetProperty("at").GetString() }));
        var byMs = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "fixFinding", arrangement = Lead, code, ms = first.GetProperty("ms").GetDouble() }));
        var ignoreByAt = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "ignoreFinding", arrangement = Lead, code, at = first.GetProperty("at").GetString() }));
        var wrongAt = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "ignoreFinding", arrangement = Lead, code, at = "8.4+1/3" }));
        var (both, bothError) = await rig.CallAsync("propose_steps", Steps(revision, new { op = "fixFinding", arrangement = Lead, code, at = "1.1", ms = 0.0 }));

        Assert.Equal(Outcome(byMs), Outcome(byAt));
        Assert.DoesNotContain("there is no finding", Outcome(byAt), StringComparison.Ordinal);
        Assert.DoesNotContain(ChartProposalRejectionCodes.UnknownFinding, Outcome(ignoreByAt), StringComparison.Ordinal);
        Assert.Contains(ChartProposalRejectionCodes.UnknownFinding, Outcome(wrongAt), StringComparison.Ordinal);
        Assert.True(bothError, both);
        Assert.Contains("not both", both, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_finding_between_grid_points_is_found_again_by_the_measure_beat_get_findings_gave_it()
    {
        var fixture = new ChartProposalFixture();
        fixture.Level.Notes.Add(new GuitarNote { Position = new FractionalPosition(5, new Fraction(1, 7)), StringIndex = 0, Fret = 20 });
        await using var rig = await McpTestRig.StartAsync(fixture);
        var revision = (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();

        var findings = (await rig.ReadAsync("get_findings", Lead)).GetProperty("findings").EnumerateArray()
            .Where(f => f.TryGetProperty("ms", out var ms) && Math.Abs(ms.GetDouble() - 2571.4) < 0.1).ToList();
        Assert.NotEmpty(findings);
        var finding = findings[0];
        var at = finding.GetProperty("at").GetString();
        Assert.Equal("2.2+9/64", at);
        var fix = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "fixFinding", arrangement = Lead, code = finding.GetProperty("code").GetString(), at }));

        Assert.DoesNotContain("there is no finding", Outcome(fix), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Fix_all_takes_its_range_in_measures_as_measure_beat_or_in_milliseconds()
    {
        var fixture = new ChartProposalFixture();
        await using var rig = await McpTestRig.StartAsync(fixture);
        var revision = (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();
        var code = (await rig.ReadAsync("get_findings", Lead)).GetProperty("findings").EnumerateArray()
            .First(f => f.TryGetProperty("ms", out _)).GetProperty("code").GetString();

        var byMeasure = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "fixAll", arrangement = Lead, code, fromMeasure = 1, toMeasure = 8 }));
        var byAt = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "fixAll", arrangement = Lead, code, start = "1.1" }));
        var byMs = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "fixAll", arrangement = Lead, code, fromMs = 0.0, toMs = 16000.0 }));
        var emptyAt = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "fixAll", arrangement = Lead, code, start = "8.4+1/2" }));
        var emptyMs = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "fixAll", arrangement = Lead, code, fromMs = 15900.0 }));
        var (mixed, mixedError) = await rig.CallAsync("propose_steps", Steps(revision, new { op = "fixAll", arrangement = Lead, code, start = "1.1", toMs = 100.0 }));

        Assert.Equal(Outcome(byMeasure), Outcome(byAt));
        Assert.Equal(Outcome(byMeasure), Outcome(byMs));
        Assert.Equal(Outcome(emptyAt), Outcome(emptyMs));
        Assert.NotEqual(Outcome(byMeasure), Outcome(emptyAt));
        Assert.True(mixedError, mixed);
        Assert.Contains("one way", mixed, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Chord_templates_filter_by_range_list_their_hand_shapes_and_count_hand_shapes_as_uses()
    {
        var fixture = new ChartProposalFixture();
        fixture.Arrangement.ChordTemplates.Add(new ChordTemplate { Id = 3, Name = "A5", Frets = new() { [1] = 0, [2] = 2 }, Fingers = new() { [2] = 1 } });
        fixture.Level.HandShapes.Add(new HandShape { Position = At(20), EndPosition = At(22), TemplateId = 3 });
        await using var rig = await McpTestRig.StartAsync(fixture);

        var ranged = await rig.ReadAsync("get_chord_templates", new { arrangement = 0, arrangementName = "Lead", fromMeasure = 3, toMeasure = 4 });
        var all = await rig.ReadAsync("get_chord_templates", Lead);

        Assert.Equal([PowerC, PowerG], ranged.GetProperty("templates").EnumerateArray().Select(t => t.GetProperty("id").GetInt32()));
        var c5 = ranged.GetProperty("templates")[0];
        Assert.Equal(["3.1"], c5.GetProperty("handShapes").EnumerateArray().Select(s => s.GetString()));
        Assert.Equal(7, c5.GetProperty("useCount").GetInt32());
        Assert.False(ranged.GetProperty("templates")[1].TryGetProperty("handShapes", out _));
        var a5 = all.GetProperty("templates").EnumerateArray().Single(t => t.GetProperty("id").GetInt32() == 3);
        Assert.Equal(1, a5.GetProperty("useCount").GetInt32());
        Assert.Equal(["6.1"], a5.GetProperty("handShapes").EnumerateArray().Select(s => s.GetString()));
        Assert.Equal(4, all.GetProperty("templates").GetArrayLength());
    }

    [Fact]
    public async Task The_measure_view_shows_the_anchor_the_hand_shape_with_grip_and_fingers_and_the_notes_in_time_order()
    {
        var fixture = new ChartProposalFixture();
        fixture.Level.Notes.Single(n => n.Position == At(5)).Mute = MuteType.Palm;
        await using var rig = await McpTestRig.StartAsync(fixture);

        var three = await rig.ReadAsync("get_measure_view", new { arrangement = 0, arrangementName = "Lead", fromMeasure = 2, toMeasure = 4 });
        var (tooMany, tooManyError) = await rig.CallAsync("get_measure_view", new { arrangement = 0, arrangementName = "Lead", fromMeasure = 1, toMeasure = 8 });

        var expected = string.Join("\n",
            "measure 2: 4/4, starts 2000.0 ms",
            "anchor 1.1 (from before): fret 5, width 4",
            "2.1 note string 2 fret 5",
            "2.2 note string 2 fret 7 (mute palm)",
            "2.3 note string 2 fret 5",
            "2.4 note string 2 fret 7",
            "",
            "measure 3: 4/4, starts 4000.0 ms",
            "anchor 3.1: fret 3, width 4",
            "hand shape 3.1 to 4.2: C5 (template 0), grip x 3 5 5 x x, fingers - 1 3 4 - -",
            "3.1 chord C5 (template 0): x 3 5 5 x x",
            "3.3 chord C5 (template 0): x 3 5 5 x x",
            "",
            "measure 4: 4/4, starts 6000.0 ms",
            "anchor 3.1 (from before): fret 3, width 4",
            "hand shape 3.1 to 4.2 (from before): C5 (template 0), grip x 3 5 5 x x, fingers - 1 3 4 - -",
            "4.1 chord C5 (template 0): x 3 5 5 x x",
            "4.3 chord G5 (template 1): 3 5 5 x x x");
        Assert.Equal(expected, three.GetProperty("text").GetString());
        Assert.True(tooManyError, tooMany);
    }

    [Fact]
    public async Task Compare_arrangements_lists_structure_anchor_and_tone_differences_in_one_call()
    {
        var fixture = new ChartProposalFixture();
        var lead = fixture.Arrangement;
        lead.ToneChanges.Add(new ToneChange { Position = At(16), ToneName = "clean" });
        var rhythm = ChartProjectCloner.CloneArrangement(lead);
        rhythm.Name = "Rhythm";
        rhythm.EventPoints.First(e => e.Phrase == "verse").Phrase = "chorus";
        var anchor = rhythm.Levels[0].Anchors.First(a => a.Position == At(16));
        rhythm.Levels[0].Anchors.Remove(anchor);
        rhythm.Levels[0].Anchors.Add(new FretAnchor(anchor.Position, 7, 4));
        rhythm.ToneChanges[0].ToneName = "drive";
        fixture.Project.Arrangements.Add(rhythm);
        fixture.Project.MarkEdited();
        await using var rig = await McpTestRig.StartAsync(fixture);
        var pair = new { arrangements = new object[] { Lead, new { arrangement = 1, arrangementName = "Rhythm" } } };

        var result = await rig.ReadAsync("compare_arrangements", pair);
        var structure = await rig.ReadAsync("compare_structure", pair);
        var tones = await rig.ReadAsync("compare_tones", pair);

        var rows = result.GetProperty("differences").EnumerateArray().ToList();
        Assert.Equal(["phrase", "anchor", "tone"], rows.Select(r => r.GetProperty("kind").GetString()));
        Assert.All(rows, r => Assert.Equal("5.1", r.GetProperty("at").GetProperty("at").GetString()));
        Assert.Equal(structure.GetProperty("differences")[0].GetRawText(), rows[0].GetRawText());
        Assert.Equal(tones.GetProperty("differences")[0].GetProperty("tones").GetRawText(), rows[2].GetProperty("tones").GetRawText());
        Assert.Equal([3, 7], rows[1].GetProperty("anchors").EnumerateArray().Select(a => a.GetProperty("fret").GetInt32()));
        Assert.Equal(3, result.GetProperty("agreeing").GetProperty("anchors").GetInt32());
    }

    private static string Outcome(JsonElement proposal) =>
        proposal.TryGetProperty("rejections", out var r) && r.ValueKind == JsonValueKind.Array && r.GetArrayLength() > 0
            ? $"{r[0].GetProperty("code").GetString()}: {r[0].GetProperty("reason").GetString()}"
            : proposal.GetProperty("status").GetString()!;

    private static object Steps(long revision, object step) => new { projectRevision = revision, steps = new[] { step } };
}
