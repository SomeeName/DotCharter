using System.Globalization;
using System.Text;
using System.Text.Json;
using DotCharter.Tests.Services.Editing.Proposals;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     #1364 over a real MCP client: the compact form of <c>get_notes</c>, paging cursors that survive an edit
///     outside the page they came from, and <c>find_marker_crossings</c>.
/// </summary>
public sealed class McpCompactReadToolsTests
{
    [Fact]
    public async Task The_compact_notes_read_of_a_song_is_several_times_smaller_and_keeps_every_sound()
    {
        var fixture = new ChartProposalFixture();
        AddSong(fixture, 40);
        await using var rig = await McpTestRig.StartAsync(fixture);

        var (full, fullRows) = await ReadAllAsync(rig, compact: false, techniques: null);
        var (bare, bareRows) = await ReadAllAsync(rig, compact: true, techniques: false);
        var (compact, compactRows) = await ReadAllAsync(rig, compact: true, techniques: null);

        var sizes = $"full {full} bytes, compact {compact} bytes, compact without techniques {bare} bytes";
        Assert.Equal(fullRows, bareRows);
        Assert.Equal(fullRows, compactRows);
        Assert.True(bare * 3 <= full, sizes);
        Assert.True(compact * 2 <= full, sizes);
    }

    [Fact]
    public async Task Three_hundred_eighty_notes_with_their_techniques_fit_well_under_a_page()
    {
        var fixture = new ChartProposalFixture();
        AddSong(fixture, 53);
        await using var rig = await McpTestRig.StartAsync(fixture);

        var (compact, rows) = await ReadAllAsync(rig, compact: true, techniques: null);
        var (full, _) = await ReadAllAsync(rig, compact: false, techniques: null);

        Assert.Equal(380, rows);
        Assert.True(compact < 20_000, $"380 sounds: compact {compact} bytes, full {full} bytes");
    }

    [Fact]
    public async Task Paging_through_a_whole_song_returns_every_sound_exactly_once()
    {
        var fixture = new ChartProposalFixture();
        AddSong(fixture, 150);
        await using var rig = await McpTestRig.StartAsync(fixture);
        var expected = fixture.Level.Notes.Select(n => $"{n.Position}:{n.StringIndex}")
            .Concat(fixture.Level.Chords.Select(c => $"{c.Position}:c")).Order(StringComparer.Ordinal).ToList();

        foreach (var compact in new[] { false, true })
        {
            var keys = await KeysAsync(rig, compact, null, null);
            var late = await KeysAsync(rig, compact, 138, 146);

            Assert.Equal(expected.Count, keys.Count);
            Assert.Equal(keys.Count, keys.Distinct().Count());
            Assert.Equal(fixture.Level.Notes.Count(n => n.Position.BeatId is >= 137 * 4 and < 146 * 4)
                + fixture.Level.Chords.Count(c => c.Position.BeatId is >= 137 * 4 and < 146 * 4), late.Count);
            Assert.Equal(late.Count, late.Distinct().Count());
        }
    }

    [Fact]
    public async Task A_compact_row_has_position_string_and_fret_and_techniques_only_on_request()
    {
        var fixture = new ChartProposalFixture();
        var note = fixture.Level.Notes.Single(n => n.Position == ChartProposalFixture.At(6));
        note.Sustain = new FractionalPosition(0, new Fraction(1, 2));
        note.Mute = MuteType.Palm;
        await using var rig = await McpTestRig.StartAsync(fixture);
        var range = new { arrangement = 0, arrangementName = "Lead", fromMeasure = 2, toMeasure = 3, compact = true };

        var rich = await rig.ReadAsync("get_notes", range);
        var plain = await rig.ReadAsync("get_notes", new { range.arrangement, range.arrangementName, range.fromMeasure, range.toMeasure, compact = true, techniques = false });
        var (refused, isError) = await rig.CallAsync("get_notes", new { arrangement = 0, arrangementName = "Lead", techniques = true });

        var row = plain.GetProperty("notes").EnumerateArray().Single(r => r.GetProperty("at").GetString() == "2.3");
        Assert.Equal((2, 5), (row.GetProperty("s").GetInt32(), row.GetProperty("f").GetInt32()));
        Assert.False(row.TryGetProperty("t", out _));
        var chord = plain.GetProperty("notes").EnumerateArray().First(r => r.GetProperty("at").GetString() == "3.1");
        Assert.Equal(ChartProposalFixture.PowerC, chord.GetProperty("c").GetInt32());
        Assert.Equal([[1, 3], [2, 5], [3, 5]], chord.GetProperty("n").EnumerateArray().Select(p => p.EnumerateArray().Select(v => v.GetInt32()).ToArray()));
        Assert.False(rich.GetProperty("notes").EnumerateArray().Single(r => r.GetProperty("at").GetString() == "2.4").TryGetProperty("t", out _));
        var techniques = rich.GetProperty("notes").EnumerateArray().Single(r => r.GetProperty("at").GetString() == "2.3").GetProperty("t");
        Assert.Equal(("2.3+1/2", "palm"), (techniques.GetProperty("endAt").GetString(), techniques.GetProperty("mute").GetString()));
        Assert.True(isError, refused);
        Assert.Contains("compact", refused, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_cursor_still_reads_on_after_edits_on_other_pages_and_is_refused_after_an_edit_inside_its_page()
    {
        var fixture = new ChartProposalFixture();
        for (var i = 0; i < 1100; i++)
            fixture.Level.Notes.Add(new GuitarNote { Position = new FractionalPosition(28, new Fraction(i, 1100)), StringIndex = 0, Fret = 1 });
        await using var rig = await McpTestRig.StartAsync(fixture);
        var lead = new { arrangement = 0, arrangementName = "Lead" };
        var first = await rig.ReadAsync("get_sounds", lead);
        var second = await rig.ReadAsync("get_sounds", new { lead.arrangement, lead.arrangementName, cursor = first.GetProperty("nextCursor").GetString() });
        var cursor = second.GetProperty("nextCursor").GetString();
        var expected = await rig.ReadAsync("get_sounds", new { lead.arrangement, lead.arrangementName, cursor });

        // Edits on the other pages: a new note in measure 1 (page one) and another fret on the last note (page three).
        fixture.Level.Notes.Insert(0, new GuitarNote { Position = new FractionalPosition(0, new Fraction(1, 2)), StringIndex = 4, Fret = 2 });
        fixture.Level.Notes.Last().Fret = 7;
        fixture.Arrangement.MarkEdited();
        var after = await rig.ReadAsync("get_sounds", new { lead.arrangement, lead.arrangementName, cursor });

        Assert.Equal(Positions(expected), Positions(after));
        Assert.Equal(1121, after.GetProperty("total").GetInt32());
        Assert.Equal(7, after.GetProperty("sounds").EnumerateArray().Last().GetProperty("fret").GetInt32());

        // An edit inside the page the cursor came from: the client's copy of it is stale.
        fixture.Level.Notes.Single(n => n.Position == new FractionalPosition(28, new Fraction(700, 1100))).Fret = 9;
        fixture.Arrangement.MarkEdited();
        var (text, isError) = await rig.CallAsync("get_sounds", new { lead.arrangement, lead.arrangementName, cursor });
        var (forged, forgedError) = await rig.CallAsync("get_sounds", new { lead.arrangement, lead.arrangementName, cursor = "r12.500" });

        Assert.True(isError, text);
        Assert.Contains("changed", text, StringComparison.Ordinal);
        Assert.True(forgedError, forged);
        Assert.Contains("not one this server gave out", forged, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Marker_crossings_list_the_hand_shapes_held_chords_and_links_a_position_cuts_and_the_phrases_left_empty()
    {
        var fixture = new ChartProposalFixture();
        foreach (var note in fixture.ChordAt(14).ChordNotes) note.Sustain = new FractionalPosition(1);
        fixture.Project.LinkGroups.Add(new LinkGroup
        {
            Letter = "A",
            Name = "Riff",
            Placements = [new LinkPlacement { Arrangement = fixture.Arrangement, Position = ChartProposalFixture.At(8), EndPosition = ChartProposalFixture.At(16) }]
        });
        await using var rig = await McpTestRig.StartAsync(fixture);

        var result = await rig.ReadAsync("find_marker_crossings",
            new { arrangement = 0, arrangementName = "Lead", positions = new[] { "3.3", "4.3+1/2", "4.4", "1.1" } });
        var (bad, badError) = await rig.CallAsync("find_marker_crossings", new { arrangement = 0, arrangementName = "Lead", positions = new[] { "99.1" } });

        var rows = result.GetProperty("positions").EnumerateArray().ToDictionary(r => r.GetProperty("at").GetString()!);
        var cutShape = Assert.Single(rows["3.3"].GetProperty("handShapes").EnumerateArray());
        Assert.Equal(("3.1", "4.2"), (cutShape.GetProperty("start").GetString(), cutShape.GetProperty("end").GetString()));
        Assert.Equal("A", Assert.Single(rows["3.3"].GetProperty("linkPlacements").EnumerateArray()).GetProperty("group").GetString());
        Assert.Empty(rows["3.3"].GetProperty("heldNotes").EnumerateArray());
        Assert.Empty(rows["3.3"].GetProperty("emptyPhrases").EnumerateArray());
        var anchorless = Assert.Single(rows["3.3"].GetProperty("phrasesWithoutAnchor").EnumerateArray());
        Assert.Equal(("3.3", "4.3+1/2", "3.3"),
            (anchorless.GetProperty("start").GetString(), anchorless.GetProperty("end").GetString(), anchorless.GetProperty("firstSound").GetString()));
        Assert.Empty(rows["1.1"].GetProperty("phrasesWithoutAnchor").EnumerateArray());
        var held = rows["4.3+1/2"].GetProperty("heldNotes").EnumerateArray().ToList();
        Assert.Equal(3, held.Count);
        Assert.All(held, h => Assert.Equal(("4.3", "4.4", true), (h.GetProperty("at").GetString(), h.GetProperty("endAt").GetString(), h.GetProperty("chord").GetBoolean())));
        var empty = Assert.Single(rows["4.4"].GetProperty("emptyPhrases").EnumerateArray(), p => p.GetProperty("start").GetString() == "4.4");
        Assert.Equal("5.1", empty.GetProperty("end").GetString());
        Assert.Empty(rows["1.1"].GetProperty("emptyPhrases").EnumerateArray());
        Assert.True(badError, bad);
    }

    private static List<string> Positions(JsonElement page) =>
        [.. page.GetProperty("sounds").EnumerateArray().Select(s => s.GetProperty("position").GetProperty("at").GetString()!)];

    private static async Task<List<string>> KeysAsync(McpTestRig rig, bool compact, int? fromMeasure, int? toMeasure)
    {
        var keys = new List<string>();
        string? cursor = null;
        var pages = 0;
        do
        {
            var page = await rig.ReadAsync("get_notes", new { arrangement = 0, arrangementName = "Lead", fromMeasure, toMeasure, compact, cursor });
            foreach (var row in page.GetProperty("notes").EnumerateArray())
            {
                keys.Add(compact
                    ? $"{row.GetProperty("at").GetString()}:{(row.TryGetProperty("s", out var s) ? s.GetInt32().ToString(CultureInfo.InvariantCulture) : "c")}"
                    : $"{row.GetProperty("position").GetProperty("at").GetString()}:{(row.TryGetProperty("fields", out var f) ? f.GetProperty("string").GetInt32().ToString(CultureInfo.InvariantCulture) : "c")}");
            }

            cursor = page.TryGetProperty("nextCursor", out var next) && next.ValueKind == JsonValueKind.String ? next.GetString() : null;
        } while (cursor is not null && ++pages < 100);

        return keys;
    }

    private static async Task<(int Bytes, int Rows)> ReadAllAsync(McpTestRig rig, bool compact, bool? techniques)
    {
        string? cursor = null;
        var (bytes, rows, pages) = (0, 0, 0);
        do
        {
            var (text, isError) = await rig.CallAsync("get_notes", (compact, techniques) switch
            {
                (false, _) => new { arrangement = 0, arrangementName = "Lead", cursor },
                (true, null) => new { arrangement = 0, arrangementName = "Lead", compact, cursor },
                _ => new { arrangement = 0, arrangementName = "Lead", compact, techniques, cursor }
            });
            Assert.False(isError, text);
            var page = JsonDocument.Parse(text).RootElement;
            bytes += Encoding.UTF8.GetByteCount(text);
            rows += page.GetProperty("notes").GetArrayLength();
            cursor = page.TryGetProperty("nextCursor", out var next) && next.ValueKind == JsonValueKind.String ? next.GetString() : null;
        } while (cursor is not null && ++pages < 50);

        return (bytes, rows);
    }

    /// <summary>A busy song: measures 9 on carry eighth notes, some sustained and palm-muted, and a C5 on every bar line.</summary>
    private static void AddSong(ChartProposalFixture fixture, int measures)
    {
        for (var beat = 33; beat <= measures * 4; beat++)
            fixture.Project.Beats.Add(new BeatMarker { Time = beat * 500.0, IsMeasure = beat % 4 == 0, BeatsInMeasure = 4 });
        for (var beat = 32; beat < measures * 4; beat++)
        {
            for (var half = 0; half < 2; half++)
            {
                if (beat % 4 == 0 && half == 0)
                {
                    var chord = new Chord { Position = new FractionalPosition(beat), TemplateId = ChartProposalFixture.PowerC };
                    foreach (var (s, f) in fixture.TemplateById(ChartProposalFixture.PowerC).Frets) chord.ChordNotes.Add(new ChordNote { StringIndex = s, Fret = f });
                    fixture.Level.Chords.Add(chord);
                    continue;
                }

                var note = new GuitarNote { Position = new FractionalPosition(beat, new Fraction(half, 2)), StringIndex = (beat + half) % 6, Fret = 3 + (beat * 2 + half) % 9 };
                if (half == 1 && beat % 2 == 0)
                {
                    note.Sustain = new FractionalPosition(0, new Fraction(1, 4));
                    note.Mute = MuteType.Palm;
                }

                fixture.Level.Notes.Add(note);
            }
        }
    }
}
