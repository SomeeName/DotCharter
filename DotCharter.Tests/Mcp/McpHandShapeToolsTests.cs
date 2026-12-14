using DotCharter.Services.Editing.Proposals;
using DotCharter.Tests.Services.Editing.Proposals;

namespace DotCharter.Tests.Mcp;

/// <summary>
///     Over a real MCP client: <c>get_hand_shapes</c> lists the bars of a range with the chord template they hold, and the
///     hand-shape steps are read from <c>propose_steps</c>, held or refused with the planner's reason, and write nothing
///     while they wait.
/// </summary>
public sealed class McpHandShapeToolsTests
{
    private static readonly object Lead = new { arrangement = 0, arrangementName = "Lead" };

    [Fact]
    public async Task Get_hand_shapes_lists_the_bars_of_a_range_with_their_chord_template()
    {
        var fixture = new ChartProposalFixture();
        await using var rig = await McpTestRig.StartAsync(fixture);

        var shapes = await rig.ReadAsync("get_hand_shapes", Lead);

        var row = Assert.Single(shapes.GetProperty("handShapes").EnumerateArray());
        Assert.Equal("C5", row.GetProperty("name").GetString());
        Assert.Equal(ChartProposalFixture.PowerC, row.GetProperty("templateId").GetInt32());
        Assert.Equal(6, row.GetProperty("frets").GetArrayLength());
        Assert.Equal(6, row.GetProperty("fingers").GetArrayLength());
    }

    [Fact]
    public async Task Hand_shape_steps_are_read_held_or_refused_and_write_nothing()
    {
        var fixture = new ChartProposalFixture();
        foreach (var (beat, @string, fret) in new[] { (28, 1, 3), (29, 2, 5), (30, 3, 5), (31, 2, 5) })
            fixture.Level.Notes.Add(new GuitarNote { Position = ChartProposalFixture.At(beat), StringIndex = @string, Fret = fret });
        // The C5 grip these notes make (index on fret 3) needs the hand on fret 3; the fixture's FHP from beat 24 is on
        // fret 1, which no fingering of that grip agrees with (E04 on the new hand shape).
        fixture.Level.Anchors.Add(new FretAnchor(ChartProposalFixture.At(28), 3, 4));
        await using var rig = await McpTestRig.StartAsync(fixture);
        var revision = (await rig.ReadAsync("get_project")).GetProperty("projectRevision").GetInt64();
        var before = Bars(fixture);

        var span = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "setHandShapeSpan", arrangement = Lead, at = "3.1", end = "4.3" }));
        var split = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "splitHandShape", arrangement = Lead, at = "3.1", splitAt = "3.3" }));
        var grip = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "generateGrip", arrangement = Lead, fromMeasure = 8, toMeasure = 8 }));
        var remove = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "removeHandShape", arrangement = Lead, at = "3.1" }));
        var missing = await rig.ReadAsync("propose_steps", Steps(revision, new { op = "mergeHandShapes", arrangement = Lead, at = "3.2" }));
        var (offSong, offSongError) = await rig.CallAsync("propose_steps", Steps(revision, new { op = "setHandShapeSpan", arrangement = Lead, at = "3.1", end = "99.1" }));
        var (mixed, mixedError) = await rig.CallAsync("propose_steps", Steps(revision, new { op = "removeHandShape", arrangement = Lead, at = "3.1", splitAt = "3.3" }));

        Assert.True(span.GetProperty("status").GetString() == "held" || span.GetProperty("rejections")[0].GetProperty("code").GetString() == ChartProposalRejectionCodes.Rules, span.ToString());
        Assert.True(split.GetProperty("status").GetString() == "held", split.ToString());
        Assert.True(grip.GetProperty("status").GetString() == "held", grip.ToString());
        Assert.Equal(ChartProposalRejectionCodes.Rules, remove.GetProperty("rejections")[0].GetProperty("code").GetString());
        Assert.Equal(ChartProposalRejectionCodes.UnknownHandShape, missing.GetProperty("rejections")[0].GetProperty("code").GetString());
        Assert.True(offSongError, offSong);
        Assert.Contains("not a position", offSong, StringComparison.Ordinal);
        Assert.True(mixedError, mixed);
        Assert.Contains("takes only arrangement, level, at", mixed, StringComparison.Ordinal);
        Assert.Equal(before, Bars(fixture));
    }

    private static string Bars(ChartProposalFixture fixture) =>
        string.Join(";", fixture.Level.HandShapes.Select(h => $"{h.Position.BeatId}-{h.EndPosition.BeatId}:{h.TemplateId}"));

    private static object Steps(long revision, object step) => new { projectRevision = revision, steps = new[] { step } };
}
