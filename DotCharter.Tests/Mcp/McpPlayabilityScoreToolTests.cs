using DotCharter.Services.Editing.Proposals;
using DotCharter.Tests.Services.Editing.Proposals;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     <c>score_playability</c> over a real MCP client on the proposal fixture (4/4, a beat every 500 ms; measures 1 and 2
///     play string 2 on frets 5 and 7 under one anchor on fret 5). It scores candidate anchors and fingerings, and the
///     chart as it is, and never changes the chart.
/// </summary>
public sealed class McpPlayabilityScoreToolTests
{
    [Fact]
    public async Task Of_two_candidates_over_the_same_measures_the_one_with_fewer_shifts_and_no_conflicts_scores_better()
    {
        await using var rig = await McpTestRig.StartAsync();
        var revision = rig.Fixture.Arrangement.GetRevision();

        var answer = await rig.ReadAsync("score_playability", new
        {
            arrangement = 0,
            arrangementName = "Lead",
            fromMeasure = 1,
            toMeasure = 2,
            candidates = new object[]
            {
                new { anchors = new[] { new { at = "1.1", fret = 5 } } },
                new
                {
                    anchors = new[]
                    {
                        new { at = "1.1", fret = 5 }, new { at = "1.2", fret = 7 }, new { at = "1.3", fret = 5 }, new { at = "1.4", fret = 7 },
                        new { at = "2.1", fret = 5 }
                    }
                }
            }
        });

        var rows = answer.GetProperty("candidates").EnumerateArray().ToList();
        Assert.Equal(2, rows.Count);
        var (steady, jumpy) = (rows[0], rows[1]);
        Assert.Equal("scored", steady.GetProperty("status").GetString());
        Assert.Equal(0, steady.GetProperty("shifts").GetInt32());
        Assert.Equal(4, jumpy.GetProperty("shifts").GetInt32());
        Assert.Equal(8, jumpy.GetProperty("fretsMoved").GetInt32());
        Assert.Equal(0, steady.GetProperty("conflicts").GetArrayLength());
        Assert.True(steady.GetProperty("score").GetDouble() < jumpy.GetProperty("score").GetDouble(), answer.ToString());
        Assert.Equal(revision, rig.Fixture.Arrangement.GetRevision());
        Assert.Empty(rig.Fixture.Host.List());
    }

    [Fact]
    public async Task The_chart_as_it_is_is_scored_too()
    {
        await using var rig = await McpTestRig.StartAsync();

        var answer = await rig.ReadAsync("score_playability", new
        {
            arrangement = 0,
            arrangementName = "Lead",
            fromMeasure = 1,
            toMeasure = 4,
            candidates = new object[] { new { } }
        });

        // Anchors on 1.1 (fret 5) and 3.1 (fret 3): one shift of two frets.
        var current = answer.GetProperty("current");
        Assert.Equal(1, current.GetProperty("shifts").GetInt32());
        Assert.Equal(2, current.GetProperty("fretsMoved").GetInt32());
        var same = Assert.Single(answer.GetProperty("candidates").EnumerateArray());
        Assert.Equal(current.GetProperty("score").GetDouble(), same.GetProperty("score").GetDouble());
    }

    [Fact]
    public async Task A_candidate_with_a_crossed_finger_grip_reports_D115_and_the_chart_does_not()
    {
        // Measure 8: one grip on frets 5, 7 and 6 under an anchor on fret 5, fingered 1, 4, 3 in the chart.
        var fixture = new ChartProposalFixture();
        var grip = new ChordTemplate { Id = 7, Name = "Odd" };
        grip.Frets[1] = 5;
        grip.Frets[2] = 7;
        grip.Frets[3] = 6;
        grip.Fingers[1] = 1;
        grip.Fingers[2] = 4;
        grip.Fingers[3] = 3;
        fixture.Arrangement.ChordTemplates.Add(grip);
        var chord = new Chord { Position = ChartProposalFixture.At(28), TemplateId = 7 };
        foreach (var (s, f) in grip.Frets) chord.ChordNotes.Add(new ChordNote { StringIndex = s, Fret = f });
        fixture.Level.Chords.Add(chord);
        fixture.Level.Anchors.Add(new FretAnchor(ChartProposalFixture.At(28), 5, 4));
        await using var rig = await McpTestRig.StartAsync(fixture);

        var answer = await rig.ReadAsync("score_playability", new
        {
            arrangement = 0,
            arrangementName = "Lead",
            fromMeasure = 8,
            toMeasure = 8,
            candidates = new object[]
            {
                new { fingerings = new[] { new { templateFrets = new[] { -1, 5, 7, 6, -1, -1 }, fingers = new[] { -1, 1, 3, 4, -1, -1 } } } },
                new { fingerings = new[] { new { templateId = 7, fingers = new[] { -1, 1, 3, 4, -1, -1 } } } }
            }
        });

        Assert.Equal(0, answer.GetProperty("current").GetProperty("conflicts").GetArrayLength());
        foreach (var row in answer.GetProperty("candidates").EnumerateArray())
        {
            Assert.Equal("scored", row.GetProperty("status").GetString());
            var conflict = Assert.Single(row.GetProperty("conflicts").EnumerateArray());
            Assert.Equal("D115", conflict.GetProperty("code").GetString());
            Assert.Equal("8.1", conflict.GetProperty("at").GetString());
            Assert.Contains(row.GetProperty("findings").EnumerateArray(), f => f.GetProperty("code").GetString() == "D115");
            Assert.True(row.GetProperty("score").GetDouble() > answer.GetProperty("current").GetProperty("score").GetDouble());
        }
    }

    [Fact]
    public async Task A_bass_arrangement_is_scored_the_bass_way_unless_the_call_says_guitar()
    {
        var fixture = new ChartProposalFixture();
        fixture.Arrangement.ArrangementType = ArrangementType.Bass;
        await using var rig = await McpTestRig.StartAsync(fixture);

        static object Call(bool? bass) => new
        {
            arrangement = 0,
            arrangementName = "Lead",
            fromMeasure = 1,
            toMeasure = 2,
            candidates = new object[] { new { } },
            bass
        };

        Assert.Equal("bass", (await rig.ReadAsync("score_playability", Call(null))).GetProperty("mode").GetString());
        Assert.Equal("guitar", (await rig.ReadAsync("score_playability", Call(false))).GetProperty("mode").GetString());
    }

    [Fact]
    public async Task A_bad_candidate_is_refused_with_its_rows_and_the_others_are_still_scored()
    {
        await using var rig = await McpTestRig.StartAsync();

        var answer = await rig.ReadAsync("score_playability", new
        {
            arrangement = 0,
            arrangementName = "Lead",
            fromMeasure = 1,
            toMeasure = 2,
            candidates = new object[]
            {
                new { anchors = new[] { new { at = "1.1", fret = 30 } } },
                new { anchors = new[] { new { at = "1.1", fret = 5 } } }
            }
        });

        var rows = answer.GetProperty("candidates").EnumerateArray().ToList();
        Assert.Equal("rejected", rows[0].GetProperty("status").GetString());
        Assert.Equal(ChartProposalRejectionCodes.AnchorRange, rows[0].GetProperty("rejections")[0].GetProperty("code").GetString());
        Assert.Equal("scored", rows[1].GetProperty("status").GetString());
    }

    [Fact]
    public async Task A_candidate_whose_first_anchor_comes_later_keeps_the_anchor_already_in_force_at_the_range_start()
    {
        await using var rig = await McpTestRig.StartAsync();

        var answer = await rig.ReadAsync("score_playability", new
        {
            arrangement = 0,
            arrangementName = "Lead",
            fromMeasure = 1,
            toMeasure = 2,
            candidates = new object[] { new { anchors = new[] { new { at = "1.2", fret = 5 } } } }
        });

        var row = answer.GetProperty("candidates")[0];
        Assert.True(row.GetProperty("status").GetString() == "scored", row.ToString());
    }
}
