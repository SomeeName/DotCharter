using System.Text.Json;
using DotCharter.Tests.Services.Editing.Proposals;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     The cross-arrangement analysis tools over a real MCP client. The chart is the proposal fixture's
///     Lead plus a Rhythm copied from it with known differences (a note in measure 1, the FHP from
///     measure 5, the verse phrase, an extra section, the C5 name, a tone change) and a Bass that
///     cannot share measures with either.
/// </summary>
public sealed class McpAnalysisToolsTests
{
    private static readonly object Lead = new { arrangement = 0, arrangementName = "Lead" };
    private static readonly object Rhythm = new { arrangement = 1, arrangementName = "Rhythm" };
    private static readonly object Bass = new { arrangement = 2, arrangementName = "Bass" };

    [Fact]
    public async Task Compare_structure_lists_only_the_markers_that_disagree()
    {
        await using var rig = await McpTestRig.StartAsync(Fixture());

        var result = await rig.ReadAsync("compare_structure", new { arrangements = new[] { Lead, Rhythm } });

        var rows = Rows(result);
        Assert.Equal(2, rows.Count);
        Assert.Equal(("section", "1.1"), (rows[0].GetProperty("kind").GetString(), At(rows[0])));
        Assert.Equal([null, "intro"], Strings(rows[0].GetProperty("names")));
        Assert.Equal(("phrase", "5.1"), (rows[1].GetProperty("kind").GetString(), At(rows[1])));
        Assert.Equal(["verse", "chorus"], Strings(rows[1].GetProperty("names")));
        Assert.Equal(1, result.GetProperty("agreeing").GetInt32());
        Assert.Equal(rig.Fixture.Project.GetRevision(), result.GetProperty("projectRevision").GetInt64());
    }

    [Fact]
    public async Task Compare_tones_lists_the_tone_changes_that_disagree_and_each_base()
    {
        await using var rig = await McpTestRig.StartAsync(Fixture());

        var result = await rig.ReadAsync("compare_tones", new { arrangements = new[] { Lead, Rhythm } });

        var row = Assert.Single(Rows(result));
        Assert.Equal("5.1", At(row));
        Assert.Equal(["clean", "drive"], Strings(row.GetProperty("tones")));
        Assert.Equal(1, result.GetProperty("agreeing").GetInt32());
        Assert.Equal(["base", "base"], result.GetProperty("slots").EnumerateArray().Select(s => s.GetProperty("base").GetString()));
    }

    [Fact]
    public async Task Compare_chord_names_finds_one_shape_under_two_names_and_skips_other_tunings()
    {
        await using var rig = await McpTestRig.StartAsync(Fixture());

        var result = await rig.ReadAsync("compare_chord_names");

        var row = Assert.Single(Rows(result));
        Assert.Equal([-1, 3, 5, 5, -1, -1], row.GetProperty("frets").EnumerateArray().Select(f => f.GetInt32()));
        var names = row.GetProperty("names").EnumerateArray().ToList();
        Assert.Equal(["C5", "C power"], names.Select(n => n.GetProperty("name").GetString()));
        Assert.Equal([0, 1], names.Select(n => n.GetProperty("uses")[0].GetProperty("arrangement").GetInt32()));
        Assert.Equal(7, names[0].GetProperty("uses")[0].GetProperty("count").GetInt32()); // six chords and one hand shape
    }

    [Fact]
    public async Task Compare_fhp_names_the_measures_played_the_same_with_another_hand_position()
    {
        await using var rig = await McpTestRig.StartAsync(Fixture());

        var result = await rig.ReadAsync("compare_fhp");

        var rows = Rows(result);
        Assert.Equal([5, 6], rows.Select(r => r.GetProperty("measure").GetInt32()));
        Assert.All(rows, r => Assert.Equal("fretHandPosition", r.GetProperty("kind").GetString()));
        Assert.All(rows, r => Assert.Equal([0, 1], r.GetProperty("arrangements").EnumerateArray().Select(a => a.GetInt32())));
        Assert.Equal("5.1", At(rows[0]));
        var values = Strings(rows[0].GetProperty("values"));
        Assert.Contains("3", values[0], StringComparison.Ordinal);
        Assert.Contains("7", values[1], StringComparison.Ordinal);
        Assert.Equal(6, result.GetProperty("samePairs").GetInt32()); // measures 2 to 7; measure 1 plays another note
    }

    [Fact]
    public async Task Diff_arrangements_lists_the_changes_on_the_hardest_levels()
    {
        await using var rig = await McpTestRig.StartAsync(Fixture());

        var result = await rig.ReadAsync("diff_arrangements", new { from = Lead, to = Rhythm });
        var bass = await rig.ReadAsync("diff_arrangements", new { from = Lead, to = Bass });
        var (same, isError) = await rig.CallAsync("diff_arrangements", new { from = Lead, to = Lead });

        var rows = Rows(result);
        var note = Assert.Single(rows, r => r.GetProperty("kind").GetString() == "note");
        Assert.Equal(("changed", "1.3", 5, 9), (note.GetProperty("change").GetString(), At(note),
            note.GetProperty("fromFret").GetInt32(), note.GetProperty("toFret").GetInt32()));
        Assert.Contains(rows, r => r.GetProperty("kind").GetString() == "anchor" && At(r) == "5.1");
        Assert.Contains(rows, r => r.GetProperty("kind").GetString() == "toneChange" && At(r) == "5.1");
        Assert.Contains(rows, r => r.GetProperty("kind").GetString() == "marker" && r.GetProperty("label").GetString() == "intro");
        Assert.All(rows.Where(r => r.GetProperty("kind").GetString() == "chord"),
            r => Assert.Equal(r.GetProperty("fromFrets").ToString(), r.GetProperty("toFrets").ToString()));
        Assert.Equal(JsonValueKind.Null, result.GetProperty("headerFields").ValueKind);
        Assert.Contains(result.GetProperty("byMeasure").EnumerateArray(), m => m.GetProperty("measure").GetInt32() == 1);
        Assert.NotEqual(JsonValueKind.Null, bass.GetProperty("headerFields").ValueKind);
        Assert.True(bass.GetProperty("removed").GetInt32() >= 20);
        Assert.True(isError, same);
    }

    [Fact]
    public async Task Arrangement_overview_counts_repeats_shared_and_linked_measures_per_arrangement()
    {
        await using var rig = await McpTestRig.StartAsync(Fixture());

        var result = await rig.ReadAsync("arrangement_overview");

        var rows = result.GetProperty("arrangements").EnumerateArray().ToList();
        Assert.Equal(["Lead", "Rhythm", "Bass"], rows.Select(r => r.GetProperty("name").GetString()));
        var lead = rows[0];
        Assert.Equal(7, lead.GetProperty("playedMeasures").GetInt32());
        Assert.Equal(2, lead.GetProperty("repeatedMeasures").GetInt32());
        Assert.Equal(2, lead.GetProperty("linkedMeasures").GetInt32());
        Assert.Equal(0.286, lead.GetProperty("linkedShare").GetDouble());
        var shared = Assert.Single(lead.GetProperty("sameAs").EnumerateArray());
        Assert.Equal((1, 4), (shared.GetProperty("arrangement").GetInt32(), shared.GetProperty("measures").GetInt32()));
        Assert.Empty(rows[2].GetProperty("sameAs").EnumerateArray());
        Assert.True(lead.GetProperty("difficulty").GetDouble() > 0);
        Assert.True(lead.GetProperty("findings").TryGetProperty("errors", out _));
    }

    [Fact]
    public async Task The_analysis_tools_never_change_the_chart_and_refuse_a_wrong_pick()
    {
        var fixture = Fixture();
        await using var rig = await McpTestRig.StartAsync(fixture);
        var before = fixture.Snapshot();
        var revision = fixture.Project.GetRevision();

        foreach (var tool in new[] { "arrangement_overview", "compare_structure", "compare_tones", "compare_chord_names", "compare_fhp" })
            await rig.ReadAsync(tool);
        await rig.ReadAsync("diff_arrangements", new { from = Lead, to = Rhythm });
        var (wrong, isError) = await rig.CallAsync("compare_structure", new { arrangements = new[] { Lead, new { arrangement = 1, arrangementName = "Lead" } } });
        var (one, oneError) = await rig.CallAsync("compare_fhp", new { arrangements = new[] { Lead } });

        Assert.Equal(before, fixture.Snapshot());
        Assert.Equal(revision, fixture.Project.GetRevision());
        Assert.True(isError, wrong);
        Assert.Contains("no arrangement 1 named", wrong, StringComparison.Ordinal);
        Assert.True(oneError, one);
    }

    private static ChartProposalFixture Fixture()
    {
        var fixture = new ChartProposalFixture();
        var lead = fixture.Arrangement;
        lead.ToneBase = "base";
        lead.ToneChanges.Add(new ToneChange { Position = new FractionalPosition(0), ToneName = "base" });
        lead.ToneChanges.Add(new ToneChange { Position = new FractionalPosition(16), ToneName = "clean" });

        var rhythm = ChartProjectCloner.CloneArrangement(lead);
        rhythm.Name = "Rhythm";
        var level = rhythm.Levels[0];
        level.Notes.First(n => n.Position == new FractionalPosition(2)).Fret = 9;
        var anchor = level.Anchors.First(a => a.Position == new FractionalPosition(16));
        level.Anchors.Remove(anchor);
        level.Anchors.Add(new FretAnchor(anchor.Position, 7, 4));
        rhythm.EventPoints.First(e => e.Phrase == "verse").Phrase = "chorus";
        rhythm.EventPoints.First(e => e.Phrase == "intro").Section = "intro";
        rhythm.ChordTemplates.First(t => t.Id == ChartProposalFixture.PowerC).Name = "C power";
        rhythm.ToneChanges.First(c => c.ToneName == "clean").ToneName = "drive";
        fixture.Project.Arrangements.Add(rhythm);

        var bass = new Arrangement { Name = "Bass", ArrangementType = ArrangementType.Bass, Tuning = ["E", "A", "D", "G"] };
        var bassLevel = new ChartLevel();
        for (var beat = 0; beat < 32; beat++) bassLevel.Notes.Add(new GuitarNote { Position = new FractionalPosition(beat), StringIndex = 0, Fret = 3 });
        bass.Levels.Add(bassLevel);
        fixture.Project.Arrangements.Add(bass);

        fixture.Project.LinkGroups.Add(new LinkGroup
        {
            Letter = "A",
            Placements = [new LinkPlacement { Arrangement = lead, Position = new FractionalPosition(0), EndPosition = new FractionalPosition(8) }]
        });
        fixture.Project.MarkEdited();
        return fixture;
    }

    private static List<JsonElement> Rows(JsonElement result) => [.. result.GetProperty("differences").EnumerateArray()];

    private static string? At(JsonElement row) => row.GetProperty("at").GetProperty("at").GetString();

    private static List<string?> Strings(JsonElement array) => [.. array.EnumerateArray().Select(e => e.ValueKind == JsonValueKind.Null ? null : e.GetString())];
}
